using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using MeOwVERsE.KittenKitten.Vcs.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Infrastructure;

/// <summary>Publishes Issues with the host CLI (ISSUE-BRIDGE-2).
///
/// kk holds no token. The access is delegated to the login state of <c>gh</c>／<c>glab</c>, in the
/// same way the existing VCS adapter delegates to them. The executables are replaceable through the
/// global <c>--github-cli</c>／<c>--gitlab-cli</c> options, so the bridge can be exercised against a
/// stub without touching a real host.</summary>
public sealed class CliIssuePublisher(VcsCliOptions options) : IIssuePublisher
{
    public async Task<IssuePublishResult> PublishAsync(IssuePublishRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Host)) throw new ArgumentException("Unknown issue host.", nameof(request));
        var repository = request.Repository.Trim();
        if (repository.Length == 0 || repository.StartsWith('-')) throw new ArgumentException("Invalid repository.", nameof(request));
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        var body = request.Body ?? string.Empty;
        var github = request.Host == VcsHost.Github;
        var executable = github ? options.Github : options.Gitlab;
        var arguments = new List<string> { "issue", "create", "--repo", repository, "--title", request.Title,
            github ? "--body" : "--description", body };
        if (!string.IsNullOrWhiteSpace(request.Assignee))
        {
            var assignee = request.Assignee.Trim();
            if (assignee.StartsWith('-')) throw new ArgumentException("Invalid assignee.", nameof(request));
            arguments.Add("--assignee");
            arguments.Add(assignee);
        }
        if (!github) arguments.Add("--yes");
        var output = await Run(executable, arguments, request.WorkingDirectory, cancellationToken);
        return Parse(output, repository, github);
    }

    /// <summary>Reads the number and the URL the host reported.</summary>
    internal static IssuePublishResult Parse(string output, string repository, bool github)
    {
        var urls = Regex.Matches(output ?? string.Empty, @"https?://[^\s""'<>\\]+")
            .Select(match => match.Value.TrimEnd('.', ',', ')', ']', '"', '\''))
            .Where(value => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
            .ToArray();
        var url = urls.LastOrDefault() ?? throw new InvalidDataException("The issue CLI did not return an Issue URL.");
        // The number is the last numeric segment of the Issue URL: /issues/17 or /-/issues/17.
        var segments = new Uri(url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var numberText = segments.LastOrDefault(segment => segment.All(char.IsAsciiDigit));
        if (numberText is null || !int.TryParse(numberText, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0)
            throw new InvalidDataException("The issue CLI did not return an Issue number.");
        return new(number, url);
    }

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
