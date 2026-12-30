namespace MeOwVERsE.Tower.Domain.Entries;

/// <summary>
/// The kinds of entry the tower accepts.
/// The list is the one the base specification fixes (spec 2.2) plus the kinds the domain design
/// adds (domain design 2.1 and 7.1). The kind decides how the domain attribution of an entry is
/// derived, so it is a domain rule rather than a free string.
/// </summary>
public static class EntryKind
{
    public const string Domain = "domain";
    public const string Milestone = "milestone";
    public const string Ticket = "ticket";
    public const string Instruction = "instruction";
    public const string QueueItem = "queue-item";
    public const string Claim = "claim";
    public const string Report = "report";
    public const string ClaimEvidence = "claim-evidence";
    public const string Verdict = "verdict";
    public const string Event = "event";
    public const string Node = "node";
    public const string Boundary = "boundary";
    public const string Mount = "mount";
    public const string TransferRequest = "transfer-request";
    public const string TransferApproval = "transfer-approval";
    public const string VisibilityRule = "visibility-rule";

    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        Domain, Milestone, Ticket, Instruction, QueueItem, Claim, Report, ClaimEvidence, Verdict,
        Event, Node, Boundary, Mount, TransferRequest, TransferApproval, VisibilityRule
    };

    /// <summary>Whether the kind is one the tower knows.</summary>
    public static bool IsKnown(string kind) => Known.Contains(kind);

    /// <summary>
    /// The kinds whose entries belong to a ticket and therefore take the domain of that ticket.
    /// </summary>
    public static IReadOnlySet<string> TicketDependent { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Instruction, QueueItem, Claim, Report, ClaimEvidence, Verdict
    };

    /// <summary>
    /// The kinds that carry a state transition and therefore need an expected version.
    /// </summary>
    public static IReadOnlySet<string> StateTransition { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Verdict
    };

    /// <summary>
    /// Whether the kind carries a state transition.
    /// A state transition changes the state of a ticket, so it is the kind that the optimistic
    /// concurrency of the expected version guards (spec 3.6 and 4.1).
    /// </summary>
    /// <param name="kind">The kind of the entry.</param>
    public static bool IsStateTransition(string kind) => StateTransition.Contains(kind);
}
