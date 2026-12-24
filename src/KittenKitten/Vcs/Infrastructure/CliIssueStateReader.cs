using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MeOwVERsE.KittenKitten.Vcs.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Infrastructure;

/// <summary>Reads the state of an Issue and of the pull／merge requests tied to it with the host CLI
/// (ISSUE-BRIDGE-3).
///
/// kk holds no token. The access is delegated to the login state of <c>gh</c>／<c>glab</c>, in the
/// same way the publisher and the existing VCS adapter delegate to them. The executables are
/// replaceable through the global <c>--github-cli</c>／<c>--gitlab-cli</c> options, so the bridge
/// can be exercised against a stub without touching a real host. The CLI is never run through a
/// shell: the arguments are passed as a list.</summary>
public sealed class CliIssueStateReader(VcsCliOptions options) : IIssueStateReader
{
    public async Task<IssueStateReport> ReadAsync(IssueStateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Host)) throw new ArgumentException("Unknown issue host.", nameof(request));
        var repository = request.Repository.Trim();
        if (repository.Length == 0 || repository.StartsWith('-')) throw new ArgumentException("Invalid repository.", nameof(request));
        if (request.Number <= 0) throw new ArgumentException("Invalid issue number.", nameof(request));
        var github = request.Host == VcsHost.Github;
        var executable = github ? options.Github : options.Gitlab;
        var issue = await Run(executable, IssueArguments(repository, request.Number, github), request.WorkingDirectory, cancellationToken);
        using (var document = JsonDocument.Parse(issue))
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("The issue CLI did not return an Issue.");
            var state = ParseIssueState(root);
            var url = ReadString(root, "url") ?? ReadString(root, "web_url");
            var reviews = await ReadReviews(executable, repository, request.Number, github, request.WorkingDirectory, cancellationToken);
            return new(state, url, reviews);
        }
    }

    /// <summary>The arguments that read the state of the Issue.</summary>
    internal static string[] IssueArguments(string repository, int number, bool github) => github
        ? ["issue", "view", number.ToString(CultureInfo.InvariantCulture), "--repo", repository, "--json", "state,url"]
        : ["issue", "view", number.ToString(CultureInfo.InvariantCulture), "--repo", repository, "--output", "json"];

    /// <summary>The arguments that list the pull／merge requests of the repository.</summary>
    internal static string[] ReviewArguments(string repository, bool github) => github
        ? ["pr", "list", "--repo", repository, "--state", "all", "--json", "number,url,state,isDraft,title,body"]
        : ["mr", "list", "--repo", repository, "--all", "--output", "json"];

    /// <summary>Reads the state of the Issue from the host's answer.</summary>
    internal static IssueState ParseIssueState(JsonElement root)
    {
        var raw = ReadString(root, "state")?.Trim().ToLowerInvariant()
            ?? throw new InvalidDataException("The issue CLI did not return an Issue state.");
        return raw switch
        {
            "open" or "opened" => IssueState.Open,
            "closed" => IssueState.Closed,
            _ => throw new InvalidDataException($"Unknown Issue state: {raw}")
        };
    }

    /// <summary>Reads the pull／merge requests of the host's answer and keeps the ones tied to the
    /// Issue. A pull／merge request is tied to the Issue when its title or its body names the Issue
    /// number as <c>#&lt;number&gt;</c>.</summary>
    internal static IReadOnlyList<PullRequestSummary> ParseReviews(string output, int issueNumber, bool github)
    {
        using var document = JsonDocument.Parse(output ?? string.Empty);
        var root = document.RootElement;
        // The list comes either as a plain array or wrapped in an object with a nodes／data member.
        JsonElement nodes;
        if (root.ValueKind == JsonValueKind.Array) nodes = root;
        else if (root.ValueKind == JsonValueKind.Object &&
                 (root.TryGetProperty("nodes", out var wrapped) || root.TryGetProperty("data", out wrapped)))
            nodes = wrapped;
        else throw new InvalidDataException("The review CLI did not return a list.");
        if (nodes.ValueKind != JsonValueKind.Array) throw new InvalidDataException("The review CLI did not return a list.");
        List<PullRequestSummary> reviews = [];
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object) continue;
            var number = ReadInt(node, github ? "number" : "iid");
            if (number is null) continue;
            var title = ReadString(node, "title");
            var body = ReadString(node, github ? "body" : "description");
            if (!Tied(title, body, issueNumber)) continue;
            var state = ParseReviewState(ReadString(node, "state"), node, github);
            var url = ReadString(node, github ? "url" : "web_url");
            reviews.Add(new(number.Value, url ?? "", state, title));
        }
        return reviews.AsReadOnly();
    }

    /// <summary>Reads the state of a pull／merge request.</summary>
    internal static PullRequestState ParseReviewState(string? raw, JsonElement node, bool github)
    {
        var draft = node.TryGetProperty(github ? "isDraft" : "draft", out var flag) &&
            flag.ValueKind == JsonValueKind.True;
        var value = raw?.Trim().ToLowerInvariant()
            ?? throw new InvalidDataException("The review CLI did not return a state.");
        return value switch
        {
            "merged" => PullRequestState.Merged,
            "closed" => PullRequestState.Closed,
            "open" or "opened" => draft ? PullRequestState.Draft : PullRequestState.Open,
            _ => throw new InvalidDataException($"Unknown pull request state: {value}")
        };
    }

    /// <summary>Whether a pull／merge request names the Issue number.</summary>
    internal static bool Tied(string? title, string? body, int issueNumber) =>
        Mentions(title, issueNumber) || Mentions(body, issueNumber);

    private static bool Mentions(string? text, int issueNumber)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return Regex.IsMatch(text, $@"(?<![0-9A-Za-z_])#{issueNumber}(?![0-9])", RegexOptions.CultureInvariant);
    }

    private async Task<IReadOnlyList<PullRequestSummary>> ReadReviews(string executable, string repository,
        int issueNumber, bool github, string? workingDirectory, CancellationToken cancellationToken)
    {
        var output = await Run(executable, ReviewArguments(repository, github), workingDirectory, cancellationToken);
        return ParseReviews(output, issueNumber, github);
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? ReadInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number : null;

    private static async Task<string> Run(string executable, IReadOnlyList<string> arguments,
        string? workingDirectory, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
                ? Environment.CurrentDirectory
                : Path.GetFullPath(workingDirectory),
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GH_PROMPT_DISABLED"] = "1";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the issue CLI.");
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
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Issue CLI {Path.GetFileName(executable)} exited {process.ExitCode}: {error.Trim()}");
        return output;
    }
}
