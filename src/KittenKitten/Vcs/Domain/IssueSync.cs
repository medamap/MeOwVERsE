using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Domain;

/// <summary>The state of the bridge for one ticket (ISSUE-BRIDGE-3).
///
/// The bridge state is a mirror of the host side, never a driver of the kk ticket. It is written
/// to the staging area for a human to read; the ticket's own state stays untouched.</summary>
public enum IssueBridgeState
{
    /// <summary>No Issue was published for the ticket: there is no bridge_issue reference.</summary>
    Unpublished,
    /// <summary>The Issue is open and nothing was pushed against it yet.</summary>
    Published,
    /// <summary>The Issue is open and the pull／merge request against it is still a draft: the work
    /// is under way.</summary>
    Working,
    /// <summary>The Issue is open and the pull／merge request against it is open for review: the
    /// work waits to be looked at.</summary>
    InReview,
    /// <summary>The Issue is open and the pull／merge request against it was merged.</summary>
    Delivered,
    /// <summary>The Issue is open and the pull／merge request against it was closed without merging.</summary>
    Returned,
    /// <summary>The Issue itself was closed: the bridge no longer leads anywhere.</summary>
    Detached
}

/// <summary>The stored token of a bridge state.</summary>
public static class IssueBridgeStateTokens
{
    /// <summary>The token written to the staging area.</summary>
    public static string Token(IssueBridgeState state) => state switch
    {
        IssueBridgeState.Unpublished => "unpublished",
        IssueBridgeState.Published => "published",
        IssueBridgeState.Working => "working",
        IssueBridgeState.InReview => "in-review",
        IssueBridgeState.Delivered => "delivered",
        IssueBridgeState.Returned => "returned",
        IssueBridgeState.Detached => "detached",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    /// <summary>The state read back from the token.</summary>
    public static IssueBridgeState Parse(string token) => token switch
    {
        "unpublished" => IssueBridgeState.Unpublished,
        "published" => IssueBridgeState.Published,
        "working" => IssueBridgeState.Working,
        "in-review" => IssueBridgeState.InReview,
        "delivered" => IssueBridgeState.Delivered,
        "returned" => IssueBridgeState.Returned,
        "detached" => IssueBridgeState.Detached,
        _ => throw new InvalidDataException("Unknown issue bridge state: " + token)
    };
}

/// <summary>The state of the Issue on the host (ISSUE-BRIDGE-3).</summary>
public enum IssueState { Open, Closed }

/// <summary>The state of the pull／merge request on the host (ISSUE-BRIDGE-3).</summary>
public enum PullRequestState { Open, Draft, Merged, Closed }

/// <summary>A pull／merge request the host reported for the Issue (ISSUE-BRIDGE-3).</summary>
/// <param name="Number">The number of the pull／merge request on the host.</param>
/// <param name="Url">The URL of the pull／merge request, as the host reported it.</param>
/// <param name="State">The state of the pull／merge request.</param>
/// <param name="Title">The title of the pull／merge request, when the host reported one.</param>
public sealed record PullRequestSummary(int Number, string Url, PullRequestState State, string? Title = null);

/// <summary>What the host says about the Issue and the pull／merge requests tied to it
/// (ISSUE-BRIDGE-3).
///
/// The values are kept as the host said them: nothing is checked against the bridge reference and
/// nothing is invented when the host stays silent.</summary>
/// <param name="State">The state of the Issue.</param>
/// <param name="Url">The URL of the Issue, as the host reported it.</param>
/// <param name="PullRequests">The pull／merge requests tied to the Issue, in the order the host listed them.</param>
public sealed record IssueStateReport(IssueState State, string? Url = null,
    IReadOnlyList<PullRequestSummary>? PullRequests = null)
{
    /// <summary>The pull／merge requests of the report.</summary>
    public IReadOnlyList<PullRequestSummary> Reviews => PullRequests ?? [];
}

/// <summary>The latest snapshot of one ticket's bridge (ISSUE-BRIDGE-3).
///
/// It is written to the staging area and overwritten on every sync. It holds what the host said:
/// the moment of the read, the state of the Issue, the pull／merge requests and the bridge state.</summary>
/// <param name="TicketId">The ticket the bridge belongs to.</param>
/// <param name="SyncedAt">The moment the snapshot was taken.</param>
/// <param name="BridgeState">The bridge state decided from the host's report.</param>
/// <param name="Service">The host the Issue lives on: <c>github</c>／<c>gitlab</c>.</param>
/// <param name="Repository">The repository as <c>owner/name</c>.</param>
/// <param name="IssueNumber">The Issue number.</param>
/// <param name="IssueUrl">The URL of the Issue, as the host reported it.</param>
/// <param name="IssueState">The state of the Issue on the host.</param>
/// <param name="PullRequests">The pull／merge requests tied to the Issue.</param>
public sealed record IssueSyncSnapshot(TicketId TicketId, DateTimeOffset SyncedAt, IssueBridgeState BridgeState,
    string Service, string Repository, int IssueNumber, string? IssueUrl, IssueState IssueState,
    IReadOnlyList<PullRequestSummary> PullRequests);

/// <summary>One line of the sync log (ISSUE-BRIDGE-3).
///
/// The log is appended, never rewritten: every sync leaves exactly one line behind, successful or
/// not. A failed sync carries its reason, so that one broken ticket does not hide the others.</summary>
/// <param name="SyncedAt">The moment of the sync.</param>
/// <param name="TicketId">The ticket the sync was about.</param>
/// <param name="Ok">Whether the state could be read.</param>
/// <param name="BridgeState">The bridge state, when the state could be read.</param>
/// <param name="Reason">The reason of the failure, when the state could not be read.</param>
/// <param name="IssueState">The state of the Issue, when it could be read.</param>
/// <param name="PullRequests">The pull／merge requests, when they could be read.</param>
public sealed record IssueSyncLogEntry(DateTimeOffset SyncedAt, TicketId TicketId, bool Ok,
    IssueBridgeState? BridgeState = null, string? Reason = null, IssueState? IssueState = null,
    IReadOnlyList<PullRequestSummary>? PullRequests = null);

/// <summary>Reads the state of an Issue and of the pull／merge requests tied to it (ISSUE-BRIDGE-3).
///
/// kk holds no token: the access is delegated to the login state of the host CLI, in the same way
/// the publisher and the existing VCS adapter delegate to <c>gh</c>／<c>glab</c>.</summary>
public interface IIssueStateReader
{
    /// <summary>Reads the state of the Issue and of the pull／merge requests tied to it.</summary>
    Task<IssueStateReport> ReadAsync(IssueStateRequest request, CancellationToken cancellationToken = default);
}

/// <summary>What the bridge asks the host about an Issue (ISSUE-BRIDGE-3).
/// <param name="Host">The host the Issue lives on.</param>
/// <param name="Repository">The repository as <c>owner/name</c>.</param>
/// <param name="Number">The Issue number.</param>
/// <param name="WorkingDirectory">The directory the host CLI runs in.</param>
public sealed record IssueStateRequest(VcsHost Host, string Repository, int Number, string? WorkingDirectory = null);

/// <summary>The rule that turns the host's report into the bridge state (ISSUE-BRIDGE-3).
///
/// The table is the one of the design (§4), reconstructed here in code so that it is testable:
/// a merged pull／merge request delivers before anything else is looked at; a closed Issue detaches
/// the bridge; otherwise the pull／merge request decides, and the strongest pull／merge request of
/// the list wins when several are tied to the Issue.</summary>
public static class IssueBridgeStateRule
{
    /// <summary>The state of the bridge for the given report.</summary>
    public static IssueBridgeState Decide(IssueStateReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var reviews = report.Reviews;
        // A merged pull／merge request is delivered, whatever became of the Issue afterwards: the
        // work reached the host, so the bridge has delivered before the Issue is looked at.
        if (reviews.Any(review => review.State == PullRequestState.Merged)) return IssueBridgeState.Delivered;
        // A closed Issue detaches the bridge: there is nothing left to work on.
        if (report.State == IssueState.Closed) return IssueBridgeState.Detached;
        if (reviews.Count == 0) return IssueBridgeState.Published;
        // The strongest pull／merge request decides: a closed one is returned, a draft one is
        // working, and an open one that is not a draft is in-review.
        if (reviews.Any(review => review.State == PullRequestState.Closed)) return IssueBridgeState.Returned;
        // A draft pull／merge request is still being prepared: the work is under way.
        if (reviews.Any(review => review.State == PullRequestState.Draft)) return IssueBridgeState.Working;
        // An open pull／merge request that is not a draft awaits its review.
        return IssueBridgeState.InReview;
    }
}
