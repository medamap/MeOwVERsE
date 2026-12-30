using MeOwVERsE.Tower.Domain.Entries;
using MeOwVERsE.Tower.Domain.Scope;
using MeOwVERsE.Tower.Domain.Visibility;

namespace MeOwVERsE.Tower.Domain.Repositories;

/// <summary>
/// The ledger of one repository.
/// The ledger is append only. Every accepted entry receives a watermark, a monotonic number
/// inside the repository. The repository is the unit of the numbering: a watermark of one
/// repository says nothing about another repository (domain design 4.1).
/// </summary>
public interface ILedgerRepository
{
    /// <summary>The name of the repository, without the .mewmew suffix.</summary>
    string Name();

    /// <summary>The descriptor of the repository. The repository is created on the first access.</summary>
    RepositoryDescriptor Descriptor();

    /// <summary>The entries of the ledger after the given watermark, ordered by watermark.</summary>
    IReadOnlyList<Entry> EntriesAfter(int since);

    /// <summary>The entry with the given id, or null when the ledger does not hold it.</summary>
    Entry? FindById(string id);

    /// <summary>Adds an entry to the ledger and assigns it the next watermark.</summary>
    Entry Append(Entry entry);

    /// <summary>The current head watermark of the repository.</summary>
    int HeadWatermark();

    /// <summary>The domain tree of the repository, built from the domain entries of the ledger.</summary>
    DomainTree DomainTree();

    /// <summary>The domain a ticket belongs to, or null when the ticket is not known.</summary>
    string? DomainOfTicket(string ticketId);

    /// <summary>
    /// The domain an entry belongs to, or null when the entry belongs to no domain.
    /// The attribution follows the table of the domain design 2.3. The tower records it at the
    /// moment of the acceptance, so the answer does not depend on the history of the ledger.
    /// </summary>
    string? DomainOfEntry(Entry entry);

    /// <summary>
    /// The current version of a ticket, or null when the ticket is not known.
    /// A ticket that exists has the version 1. Every state transition the tower accepts moves the
    /// ticket to the next version, so the version tells the client whether the state it saw is
    /// still the current one (spec 3.6).
    /// </summary>
    int? VersionOfTicket(string ticketId);

    /// <summary>
    /// Moves a ticket to its next version.
    /// The tower calls this when it accepts a state transition. The version only moves forward.
    /// </summary>
    void AdvanceTicketVersion(string ticketId);

    /// <summary>The current claim epoch of a ticket, or null when the ticket is not known.</summary>
    int? ClaimEpochOfTicket(string ticketId);

    /// <summary>
    /// Records the claim epoch of a ticket.
    /// The claim epoch fences the reports of the older claims (spec 3.5). A report that carries
    /// an epoch older than the one of the ticket is refused.
    /// </summary>
    void RecordClaimEpochOfTicket(string ticketId, int claimEpoch);

    /// <summary>The slugs that are already used under the given parent node by child domains.</summary>
    IReadOnlySet<string> SlugsUnder(string parentDomainId);

    /// <summary>The slugs of the milestones that belong to the given domain.</summary>
    IReadOnlySet<string> MilestoneSlugsOf(string domainId);

    /// <summary>The visibility rules the ledger holds.</summary>
    IReadOnlyList<VisibilityRule> VisibilityRules();

    /// <summary>
    /// The milestone entries of the ledger, ordered by watermark.
    /// The projection of the front needs the milestones of a domain, their display names and the
    /// domain they belong to. The reading operation is a reading one only: the front never writes
    /// into the ledger.
    /// </summary>
    IReadOnlyList<Entry> Milestones();

    /// <summary>
    /// The ticket entries of the ledger, ordered by watermark.
    /// The projection of the front needs the tickets, their display names and the domain they
    /// declare.
    /// </summary>
    IReadOnlyList<Entry> Tickets();

    /// <summary>
    /// The state of a ticket, or an empty string when the ledger holds none.
    /// The latest transition wins, because the front shows the state the work is in now.
    /// </summary>
    /// <param name="ticketId">The ticket.</param>
    string StateOfTicket(string ticketId);

    /// <summary>
    /// The milestone of a ticket, or null when the ticket names none.
    /// The latest entry that names one wins.
    /// </summary>
    /// <param name="ticketId">The ticket.</param>
    string? MilestoneOfTicket(string ticketId);

    /// <summary>
    /// The labels of a ticket.
    /// The labels are collected from every entry of the ticket, in the order they appear.
    /// </summary>
    /// <param name="ticketId">The ticket.</param>
    IReadOnlyList<string> LabelsOfTicket(string ticketId);

    /// <summary>The queue items of the ledger, ordered by watermark.</summary>
    IReadOnlyList<Entry> QueueItems();

    /// <summary>
    /// The lease the actor holds at the given instant, or null when it holds none.
    /// A lease that has expired is not held any more: it returns to the queue automatically.
    /// </summary>
    Lease? FindActiveLease(string actorId, DateTimeOffset now);

    /// <summary>
    /// The leases the actor holds at the given instant.
    /// An actor may hold more than one lease: it may work on several work items at the same time.
    /// The dequeue answers with the lease of the work item that matches the destination of the
    /// request, so the whole set is needed.
    /// </summary>
    IReadOnlyList<Lease> ActiveLeasesOf(string actorId, DateTimeOffset now);

    /// <summary>
    /// The lease of the queue item, or null when the item has no lease at all.
    /// Unlike FindActiveLease this does not judge the expiry: the caller needs the lease of the
    /// item itself, not the lease the actor happens to hold.
    /// </summary>
    Lease? LeaseOf(string queueItemId);

    /// <summary>
    /// The lease of the queue item when it is still valid at the given instant.
    /// The method answers whether the item is claimed at that instant. The two answers are asked
    /// apart because the lease-extend operation must refuse an expired lease, while the dequeue
    /// must let the item return to the queue.
    /// </summary>
    Lease? ActiveLeaseOf(string queueItemId, DateTimeOffset now);

    /// <summary>Whether the queue item holds a lease that is still valid at the given instant.</summary>
    bool HasActiveLease(string queueItemId, DateTimeOffset now);

    /// <summary>The claim entry that belongs to the lease of the queue item.</summary>
    Entry? ClaimOf(string queueItemId);

    /// <summary>Grants the lease of a queue item.</summary>
    void GrantLease(Lease lease);

    /// <summary>
    /// Moves the deadline of a lease forward.
    /// The move keeps the holder and the claim epoch of the lease: an extension is not a new
    /// claim (spec 3.5).
    /// </summary>
    void ExtendLease(Lease lease);

    /// <summary>Records the claim entry that belongs to the lease of a queue item.</summary>
    void AttachClaim(string queueItemId, string claimEntryId);

    /// <summary>
    /// Expires the leases that have expired at the given instant.
    /// An expired lease returns to the queue automatically (spec 3.5). The tower does the work
    /// when it looks for a candidate, so the return does not need a background job.
    /// </summary>
    int ExpireLeases(DateTimeOffset now);

    /// <summary>
    /// The next claim epoch of the repository.
    /// The epoch increases with every claim and fences the reports of the older claims.
    /// </summary>
    int NextClaimEpoch();

    /// <summary>
    /// Runs the select-and-lease of a work item atomically (spec 3.5).
    /// The tower selects the oldest unclaimed queue item that matches the scope of the requester
    /// and the requested destination, and it attaches a lease to it. The selection and the claim
    /// happen in one database transaction, so two nodes that dequeue at the same time never
    /// receive the same item: there is no window between the read of the candidate and the write
    /// of the lease.
    /// The call takes a callback that produces the claim entry from the candidate and the claim
    /// epoch, so that the claim entry keeps the identity rules of the ledger while the epoch is
    /// assigned inside the transaction.
    /// </summary>
    /// <param name="claimFactory">Builds the claim entry from the candidate and the claim epoch.</param>
    /// <param name="isCandidate">Decides whether a queue item is a candidate.</param>
    /// <returns>
    /// The candidate, the lease and the claim entry, or null when there is no candidate.
    /// </returns>
    ClaimResult? ClaimOldestCandidate(
        Func<Entry, int, Entry> claimFactory,
        Func<Entry, bool> isCandidate);
}

/// <summary>
/// The outcome of an atomic select-and-lease.
/// </summary>
public sealed class ClaimResult
{
    /// <summary>
    /// Creates the outcome.
    /// </summary>
    /// <param name="candidate">The queue item that was claimed.</param>
    /// <param name="lease">The lease that was granted.</param>
    /// <param name="claim">The claim entry the tower appended.</param>
    public ClaimResult(Entry candidate, Lease lease, Entry claim)
    {
        Candidate = candidate;
        Lease = lease;
        Claim = claim;
    }

    /// <summary>The queue item that was claimed.</summary>
    public Entry Candidate { get; }

    /// <summary>The lease that was granted.</summary>
    public Lease Lease { get; }

    /// <summary>The claim entry the tower appended.</summary>
    public Entry Claim { get; }
}
