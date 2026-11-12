using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Infrastructure;

public sealed record VcsCliOptions(string Git = "git", string Github = "gh", string Gitlab = "glab");

public sealed class CliVcsAdapter(VcsCliOptions options) : IVcsAdapter, IProjectVcsAdapter
{
    public async Task<VcsResult> ExecuteAsync(VcsOperation operation, VcsLink link, string repositoryPath,
        string? title = null, string? body = null, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(operation) || !Enum.IsDefined(link.HostKind)) throw new ArgumentException("Unknown VCS operation/host.");
        string[] refs = operation == VcsOperation.Rollback ? [link.BranchName] : [link.BranchName, link.BaseBranch];
        foreach (var reference in refs)
        {
            if (string.IsNullOrWhiteSpace(reference) || reference.StartsWith('-')) throw new ArgumentException("Invalid branch name.");
            await Run(options.Git, repositoryPath, ["check-ref-format", "--branch", reference], cancellationToken);
        }
        await Run(options.Git, repositoryPath, ["rev-parse", "--git-dir"], cancellationToken);
        var github = link.HostKind == VcsHost.Github;
        var executable = github ? options.Github : options.Gitlab;
        var term = github ? "pr" : "mr";
        switch (operation)
        {
            case VcsOperation.Branch:
                await Run(options.Git, repositoryPath, ["branch", "--", link.BranchName, link.BaseBranch], cancellationToken);
                return new(CommitRef: await Head());
            case VcsOperation.Rollback:
                if (await Run(options.Git, repositoryPath, ["branch", "--show-current"], cancellationToken) != link.BranchName)
                    throw new InvalidOperationException("Check out the development milestone branch before rollback.");
                if (!string.IsNullOrWhiteSpace(await Run(options.Git, repositoryPath, ["status", "--porcelain"], cancellationToken)))
                    throw new InvalidOperationException("Rollback requires a clean working tree.");
                var targetCommit = await Run(options.Git, repositoryPath, ["rev-parse", "--verify", "--end-of-options", link.BaseBranch + "^{commit}"], cancellationToken);
                await Run(options.Git, repositoryPath, ["merge-base", "--is-ancestor", targetCommit, "HEAD"], cancellationToken);
                // A new commit restores the milestone tree and preserves merged history.
                await Run(options.Git, repositoryPath, ["restore", "--source=" + targetCommit, "--staged", "--worktree", "--", ":/"], cancellationToken);
                await Run(options.Git, repositoryPath, ["commit", "--allow-empty", "-m", "Rollback milestone to " + targetCommit], cancellationToken);
                return new(CommitRef: await Head());
            case VcsOperation.Push:
                await Run(options.Git, repositoryPath, ["push", "--", "origin", $"refs/heads/{link.BranchName}:refs/heads/{link.BranchName}"], cancellationToken);
                return new(CommitRef: await Head());
            case VcsOperation.Create:
                ArgumentException.ThrowIfNullOrWhiteSpace(title);
                var args = github
                    ? new[] { term, "create", "--head", link.BranchName, "--base", link.BaseBranch, "--title", title, "--body", body ?? "" }
                    : new[] { term, "create", "--source-branch", link.BranchName, "--target-branch", link.BaseBranch, "--title", title, "--description", body ?? "", "--push=false", "--yes" };
                var created = await Run(executable, repositoryPath, args, cancellationToken);
                var url = created.Split(['\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
                    .LastOrDefault(value => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
                    ?? throw new InvalidDataException($"{term.ToUpperInvariant()} creation did not return a URL.");
                return await View(url);
            case VcsOperation.Status:
                return await View(ReviewUrl());
            case VcsOperation.Merge:
                var target = ReviewUrl();
                await Run(executable, repositoryPath, github ? [term, "merge", target, "--merge"] : [term, "merge", target, "--yes"], cancellationToken);
                // Hosts may queue a merge. Persist the observed state; never invent merged_at.
                return await View(target);
            default: throw new ArgumentOutOfRangeException(nameof(operation));
        }
        string ReviewUrl()
        {
            if (!Uri.TryCreate(link.PrUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
                throw new ArgumentException("A valid PR/MR URL is required.");
            return link.PrUrl!;
        }
        async Task<string> Head() => await Run(options.Git, repositoryPath, ["rev-parse", "--verify", $"refs/heads/{link.BranchName}^{{commit}}"], cancellationToken);
        async Task<VcsResult> View(string url)
        {
            var raw = await Run(executable, repositoryPath, github ? [term, "view", url, "--json", "url,state,mergedAt,headRefOid"] : [term, "view", url, "--output", "json"], cancellationToken);
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;
            string? Field(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            var state = Field("state")?.ToLowerInvariant() ?? throw new InvalidDataException("Missing PR/MR state.");
            if (state == "opened") state = "open";
            var merged = Field(github ? "mergedAt" : "merged_at");
            return new(Field(github ? "url" : "web_url") ?? url, state,
                merged is null ? null : DateTimeOffset.Parse(merged, CultureInfo.InvariantCulture), Field(github ? "headRefOid" : "sha"));
        }
    }
    public async Task ExecuteProjectStepAsync(ProjectInitStep step, ProjectPlan plan, CancellationToken cancellationToken = default)
    {
        var parent = Path.GetDirectoryName(plan.LocalPath)!;
        Directory.CreateDirectory(parent);
        Task<string> Git(string directory, params string[] args) => Run(options.Git, directory, args, cancellationToken);
        foreach (var branch in new[] { plan.Strategy.Main, plan.Strategy.Develop })
        {
            if (branch.StartsWith('-')) throw new ArgumentException("Invalid initial branch.");
            await Git(parent, "check-ref-format", "--branch", branch);
        }
        switch (step)
        {
            case ProjectInitStep.Remote:
                if (Path.IsPathFullyQualified(plan.RemoteUrl))
                {
                    if (!Directory.Exists(plan.RemoteUrl))
                        await Git(parent, "init", "--bare", "--initial-branch=" + plan.Strategy.Main, "--", plan.RemoteUrl);
                    await Git(plan.RemoteUrl, "rev-parse", "--git-dir");
                }
                else
                {
                    var uri = new Uri(plan.RemoteUrl, UriKind.Absolute);
                    if (uri.Scheme != "https") throw new ArgumentException("Remote URL must be HTTPS or an absolute local repository path.");
                    var repository = uri.AbsolutePath.Trim('/');
                    if (repository.EndsWith(".git", StringComparison.Ordinal)) repository = repository[..^4];
                    if (string.IsNullOrWhiteSpace(repository)) throw new ArgumentException("Remote URL requires a repository path.");
                    var executable = plan.HostKind == "github" ? options.Github : options.Gitlab;
                    // Viewing first makes a retry after remote creation safe.
                    try { await Run(executable, parent, ["repo", "view", plan.RemoteUrl], cancellationToken); }
                    catch (InvalidOperationException)
                    {
                        await Run(executable, parent, plan.HostKind == "github"
                            ? ["repo", "create", uri.Host + "/" + repository, "--private"]
                            : ["repo", "create", uri.Host + "/" + repository, "--private", "--skipGitInit"], cancellationToken);
                    }
                }
                break;
            case ProjectInitStep.Clone:
                if (!Directory.Exists(Path.Combine(plan.LocalPath, ".git")))
                    await Git(parent, "clone", "--", plan.RemoteUrl, plan.LocalPath);
                if (await Git(plan.LocalPath, "remote", "get-url", "origin") != plan.RemoteUrl)
                    throw new InvalidOperationException("Clone origin does not match the project plan.");
                break;
            case ProjectInitStep.Submodule:
                if (string.IsNullOrWhiteSpace(plan.FrameworkRef) || plan.FrameworkRef.StartsWith('-'))
                    throw new ArgumentException("A pinned submodule reference is required.");
                if (!File.Exists(Path.Combine(plan.LocalPath, "MeOwVERsE", ".git")))
                    await Git(plan.LocalPath, "-c", "protocol.file.allow=always", "submodule", "add", "--", plan.FrameworkUrl, "MeOwVERsE");
                var module = Path.Combine(plan.LocalPath, "MeOwVERsE");
                if (await Git(module, "remote", "get-url", "origin") != plan.FrameworkUrl)
                    throw new InvalidOperationException("Submodule origin does not match the project plan.");
                var commit = await Git(module, "rev-parse", "--verify", "--end-of-options", plan.FrameworkRef + "^{commit}");
                await Git(module, "checkout", "--detach", commit);
                await Git(plan.LocalPath, "add", "--", ".gitmodules", "MeOwVERsE");
                break;
            case ProjectInitStep.Branches:
                var ignorePath = Path.Combine(plan.LocalPath, ".gitignore");
                var ignore = File.Exists(ignorePath) ? await File.ReadAllTextAsync(ignorePath, cancellationToken) : "";
                var block = $"# kk project data\n/{plan.Datastore}/\n/MewMew/\n/ContextFiles/\n";
                if (!ignore.Contains(block, StringComparison.Ordinal)) await File.AppendAllTextAsync(ignorePath, "\n" + block, cancellationToken);
                await Git(plan.LocalPath, "add", "--", ".gitignore", ".gitmodules", "MeOwVERsE");
                if (!string.IsNullOrWhiteSpace(await Git(plan.LocalPath, "diff", "--cached", "--name-only")))
                    await Git(plan.LocalPath, "-c", "user.name=MeOwVERsE", "-c", "user.email=meowverse@localhost", "commit", "-m", "Initialize MeOwVERsE project");
                if (string.IsNullOrWhiteSpace(await Git(plan.LocalPath, "branch", "--list", plan.Strategy.Main)))
                    await Git(plan.LocalPath, "branch", "--", plan.Strategy.Main, "HEAD");
                if (string.IsNullOrWhiteSpace(await Git(plan.LocalPath, "branch", "--list", plan.Strategy.Develop)))
                    await Git(plan.LocalPath, "branch", "--", plan.Strategy.Develop, plan.Strategy.Main);
                await Git(plan.LocalPath, "switch", "--", plan.Strategy.Develop);
                break;
            default: throw new ArgumentException("This project stage is not a VCS operation.");
        }
    }

    private static async Task<string> Run(string executable, string directory, string[] arguments, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var start = new ProcessStartInfo(executable) { WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GH_PROMPT_DISABLED"] = "1";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start VCS CLI.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(timeout.Token); }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdout, stderr);
            throw;
        }
        var output = await stdout;
        var error = await stderr;
        if (process.ExitCode != 0) throw new InvalidOperationException($"VCS CLI {Path.GetFileName(executable)} exited {process.ExitCode}: {error.Trim()}");
        return output.Trim();
    }
}
