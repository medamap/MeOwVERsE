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
                    if (plan.ExistingCheckout && !Directory.Exists(plan.RemoteUrl))
                        throw new InvalidOperationException("Existing checkout remote must already exist as a bare repository.");
                    if (!Directory.Exists(plan.RemoteUrl))
                        await Git(parent, "init", "--bare", "--initial-branch=" + plan.Strategy.Main, "--", plan.RemoteUrl);
                    await Git(plan.RemoteUrl, "rev-parse", "--git-dir");
                    if (plan.ExistingCheckout && await Git(plan.RemoteUrl, "rev-parse", "--is-bare-repository") != "true")
                        throw new InvalidOperationException("Existing checkout remote must be a bare repository.");
                }
                else
                {
                    if (!Uri.TryCreate(plan.RemoteUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https")
                        throw new ArgumentException("remote_url must be an HTTPS URL with a repository path or an absolute local repository path.");
                    var repository = uri.AbsolutePath.Trim('/');
                    if (repository.EndsWith(".git", StringComparison.Ordinal)) repository = repository[..^4];
                    if (string.IsNullOrWhiteSpace(repository)) throw new ArgumentException("remote_url must be an HTTPS URL with a repository path or an absolute local repository path.");
                    var executable = plan.HostKind == "github" ? options.Github : options.Gitlab;
                    // Viewing first makes a retry after remote creation safe.
                    try { await Run(executable, parent, ["repo", "view", plan.RemoteUrl], cancellationToken); }
                    catch (InvalidOperationException) when (!plan.ExistingCheckout)
                    {
                        await Run(executable, parent, plan.HostKind == "github"
                            ? ["repo", "create", uri.Host + "/" + repository, "--private"]
                            : ["repo", "create", uri.Host + "/" + repository, "--private", "--skipGitInit"], cancellationToken);
                    }
                }
                break;
            case ProjectInitStep.Clone:
                var gitPath = Path.Combine(plan.LocalPath, ".git");
                if (plan.ExistingCheckout && !Directory.Exists(gitPath) && !File.Exists(gitPath))
                    throw new InvalidOperationException("Existing checkout requires .git; clone will not be performed.");
                if (!plan.ExistingCheckout && !Directory.Exists(gitPath))
                    await Git(parent, "clone", "--", plan.RemoteUrl, plan.LocalPath);
                if (NormalizeRepositoryUrl(await Git(plan.LocalPath, "remote", "get-url", "origin")) != NormalizeRepositoryUrl(plan.RemoteUrl))
                    throw new InvalidOperationException("Clone origin does not match the project plan.");
                break;
            case ProjectInitStep.Submodule:
                if (plan.ExistingCheckout && NormalizeRepositoryUrl(await Git(plan.LocalPath, "remote", "get-url", "origin")) == NormalizeRepositoryUrl(plan.FrameworkUrl))
                    throw new InvalidOperationException("自己ホスティングは INIT-EXISTING の対象外です。");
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
                // Avoid even an optional index refresh when rejecting a dirty checkout.
                if (plan.ExistingCheckout)
                {
                    var status = await Run(options.Git, plan.LocalPath,
                        ["--no-optional-locks", "status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken, trimOutput: false);
                    if (!HasOnlyProjectInitializationChanges(status, plan))
                        throw new InvalidOperationException("Existing checkout Branches stage requires a clean working tree and index except for wizard-generated changes.");
                }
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

    public static string NormalizeRepositoryUrl(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        string repository;
        if (Path.IsPathFullyQualified(value)) repository = value;
        else if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
            repository = uri.Host.ToLowerInvariant() + uri.AbsolutePath;
        else
        {
            // Git's scp-style SSH form: [user@]host:path.
            var colon = value.IndexOf(':');
            if (colon < 0) repository = value;
            else
            {
                var host = value[..colon];
                host = host[(host.LastIndexOf('@') + 1)..];
                repository = host.ToLowerInvariant() + "/" + value[(colon + 1)..].TrimStart('/');
            }
        }
        repository = repository.TrimEnd('/');
        if (repository.EndsWith(".git", StringComparison.Ordinal)) repository = repository[..^4];
        return repository.TrimEnd('/');
    }

    private static bool HasOnlyProjectInitializationChanges(string status, ProjectPlan plan)
    {
        // NUL-delimited paths avoid quoting and preserve whitespace and non-ASCII filenames.
        var entries = status.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry.Length < 4 || entry[2] != ' ') return false;
            var path = entry[3..];
            if (entry.StartsWith("?? ", StringComparison.Ordinal))
            {
                if (!Within(path, plan.Datastore) && !Within(path, "MewMew") &&
                    !Within(path, "ContextFiles") && !Within(path, ".context-generations")) return false;
            }
            else
            {
                // A staged wizard path is allowed only if its working tree is unchanged.
                if (entry[0] == ' ' || entry[1] != ' ' || !WizardPath(path)) return false;
                // In porcelain -z a rename/copy has a second field containing its source.
                if (entry[0] is 'R' or 'C')
                    if (++i >= entries.Length || !WizardPath(entries[i])) return false;
            }
        }
        return true;

        static bool Within(string path, string directory) => path == directory || path.StartsWith(directory + "/", StringComparison.Ordinal);
        static bool WizardPath(string path) => path == ".gitmodules" || Within(path, "MeOwVERsE");
    }

    private static async Task<string> Run(string executable, string directory, string[] arguments, CancellationToken cancellationToken, bool trimOutput = true)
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
        return trimOutput ? output.Trim() : output;
    }
}
