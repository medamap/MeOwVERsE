using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Vcs.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Infrastructure;

public sealed record VcsCliOptions(string Git = "git", string Github = "gh", string Gitlab = "glab");

public sealed class CliVcsAdapter(VcsCliOptions options) : IVcsAdapter
{
    public async Task<VcsResult> ExecuteAsync(VcsOperation operation, VcsLink link, string repositoryPath,
        string? title = null, string? body = null, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(operation) || !Enum.IsDefined(link.HostKind)) throw new ArgumentException("Unknown VCS operation/host.");
        string[] refs = [link.BranchName, link.BaseBranch];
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
