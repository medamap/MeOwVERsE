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
