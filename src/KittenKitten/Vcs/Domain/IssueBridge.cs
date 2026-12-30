using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Domain;

/// <summary>What the bridge asks the host to publish (ISSUE-BRIDGE-2).</summary>
/// <param name="Host">The host the Issue is published on.</param>
/// <param name="Repository">The repository as <c>owner/name</c>.</param>
/// <param name="Title">The Issue title: the ticket's title.</param>
/// <param name="Body">The Issue body: the ticket's instruction and the machine-readable marker.</param>
/// <param name="Assignee">The user the Issue is assigned to, when the caller named one.</param>
/// <param name="WorkingDirectory">The directory the host CLI runs in.</param>
public sealed record IssuePublishRequest(VcsHost Host, string Repository, string Title, string Body,
    string? Assignee = null, string? WorkingDirectory = null);

/// <summary>What the host said about the published Issue (ISSUE-BRIDGE-2).
///
/// The bridge records what the host said: the number and the URL are taken from the CLI output
/// and are not checked against each other, exactly like a reference registered by hand.</summary>
public sealed record IssuePublishResult(int Number, string Url);

/// <summary>The outcome of a publish request (ISSUE-BRIDGE-2).
///
/// <see cref="AlreadyPublished"/> tells the two paths apart: the Issue was published by this call
/// (false), or the ticket already carried a bridge_issue reference and nothing was published (true).</summary>
public sealed record IssuePublishOutcome(ExternalRef Reference, bool AlreadyPublished);

/// <summary>Publishes Issues on GitHub／GitLab (ISSUE-BRIDGE-2).
///
/// kk holds no token: the access is delegated to the host CLI's own login state, in the same way
/// the existing VCS adapter delegates to <c>gh</c>／<c>glab</c>.</summary>
public interface IIssuePublisher
{
    /// <summary>Publishes the Issue and reports the number and the URL the host returned.</summary>
    Task<IssuePublishResult> PublishAsync(IssuePublishRequest request, CancellationToken cancellationToken = default);
}

/// <summary>The title and the body the bridge publishes instead of the ticket's title and the
/// instruction (ISSUE-BRIDGE-4).
///
/// The override file sits next to the instruction: the instruction's file name with
/// <c>.issue.md</c> appended (an instruction of <c>FOO_instruction.md</c> is overridden by
/// <c>FOO_instruction.issue.md</c>). Its first non-empty line is the Issue's title — a leading
/// <c># </c> is removed — and the rest of the file is the Issue's body. The instruction itself is
/// left untouched: it stays the house's own work order.</summary>
public sealed record IssueBridgeOverride(string Title, string Body)
{
    /// <summary>The suffix the override file's name carries.</summary>
    public const string Suffix = ".issue.md";

    /// <summary>The override file that belongs to an instruction, when there is one.</summary>
    public static string? Find(string instructionPath)
    {
        foreach (var candidate in Candidates(instructionPath))
            if (File.Exists(candidate)) return candidate;
        return null;
    }

    /// <summary>The places an override file may sit: the instruction's name without its extension
    /// and the instruction's name as it is. The first one that exists wins.</summary>
    public static IEnumerable<string> Candidates(string instructionPath)
    {
        var directory = Path.GetDirectoryName(instructionPath) ?? "";
        var name = Path.GetFileName(instructionPath);
        yield return Path.Combine(directory, Path.GetFileNameWithoutExtension(name) + Suffix);
        yield return Path.Combine(directory, name + Suffix);
    }

    /// <summary>Reads the override: the title is the first non-empty line and the body is the rest.
    ///
    /// A file without a title line is refused: the bridge would otherwise publish an Issue without
    /// a title, and the reason is reported in one line.</summary>
    public static IssueBridgeOverride Parse(string content, string path)
    {
        var lines = content.Replace("\r\n", "\n").Split('\n');
        var index = Array.FindIndex(lines, line => line.Trim().Length > 0);
        if (index < 0)
            throw new InvalidDataException(
                $"Issue override '{path}' has no title line: the first non-empty line is the Issue title.");
        var title = lines[index].Trim();
        if (title.StartsWith("# ", StringComparison.Ordinal)) title = title[2..].Trim();
        else if (title == "#") title = "";
        if (title.Length == 0)
            throw new InvalidDataException(
                $"Issue override '{path}' has an empty title line: the first non-empty line is the Issue title.");
        var rest = lines.Skip(index + 1).ToArray();
        while (rest.Length > 0 && rest[0].Trim().Length == 0) rest = rest.Skip(1).ToArray();
        return new(title, string.Join("\n", rest).TrimEnd());
    }
}

/// <summary>The machine-readable marker the bridge appends to the Issue body (ISSUE-BRIDGE-2).</summary>
public static class IssueBridgeMarker
{
    /// <summary>The marker of a ticket: it names the ticket and the project it belongs to.</summary>
    public static string For(TicketId ticket, string projectId) =>
        $"<!-- kk: ticket={ticket.Value} project={projectId} -->";

    /// <summary>The body of the published Issue: the instruction and the marker at its end.</summary>
    public static string Body(string instruction, TicketId ticket, string projectId) =>
        instruction.TrimEnd() + "\n\n" + For(ticket, projectId) + "\n";
}
