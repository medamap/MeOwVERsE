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

    /// <summary>The queue items of the ledger, ordered by watermark.</summary>
    IReadOnlyList<Entry> QueueItems();

    /// <summary>
    /// The lease the actor holds at the given instant, or null when it holds none.
    /// A lease that has expired is not held any more: it returns to the queue automatically.
    /// </summary>
    Lease? FindActiveLease(string actorId, DateTimeOffset now);

    /// <summary>Whether the queue item holds a lease that is still valid at the given instant.</summary>
    bool HasActiveLease(string queueItemId, DateTimeOffset now);

    /// <summary>The claim entry that belongs to the lease of the queue item.</summary>
    Entry? ClaimOf(string queueItemId);

    /// <summary>Grants the lease of a queue item.</summary>
    void GrantLease(Lease lease);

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
}
