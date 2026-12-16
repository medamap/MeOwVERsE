<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Repositories;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;
use MeOwVERsE\TowerPhp\Domain\Scope\Lease;

/**
 * The ledger of one repository.
 *
 * The ledger is append only. Every accepted entry receives a watermark, a monotonic number
 * inside the repository. The repository is the unit of the numbering: a watermark of one
 * repository says nothing about another repository (domain design 4.1).
 */
interface ILedgerRepository
{
    /**
     * The descriptor of the repository. The repository is created on the first access.
     */
    public function descriptor(): RepositoryDescriptor;

    /**
     * The entries of the ledger after the given watermark, ordered by watermark.
     *
     * @return Entry[]
     */
    public function entriesAfter(int $since): array;

    /** The entry with the given id, or null when the ledger does not hold it. */
    public function findById(string $id): ?Entry;

    /**
     * The entry that carries the given kind, the given identity key and the given content hash.
     *
     * The three of them are the identity of the content (spec 2.3): the kind tells the object the
     * entry speaks of, the identity key tells which object it is, and the content hash tells
     * whether the content is the same. The search covers the whole history of the ledger, because
     * an old identity may be published again at any time (TOWER-9-REPUBLISH design 10, D-8).
     *
     * The oldest entry that matches is the answer: it is the one that carried the content when
     * it came in, and its watermark is the one the tower reports for a duplicate of the content.
     *
     * @param string $kind The kind of the entry.
     * @param string $identityKey The identity key of the entry.
     * @param string $sha256 The content hash of the entry.
     */
    public function findByIdentityKey(string $kind, string $identityKey, string $sha256): ?Entry;

    /**
     * Adds an entry to the ledger and assigns it the next watermark.
     *
     * The call is atomic with respect to the other writers of the same repository.
     */
    public function append(Entry $entry): Entry;

    /** The current head watermark of the repository. */
    public function headWatermark(): int;

    /**
     * The domain tree of the repository, built from the domain entries of the ledger.
     */
    public function domainTree(): DomainTree;

    /**
     * The domain a ticket belongs to, or null when the ticket is not known.
     */
    public function domainOfTicket(string $ticketId): ?string;

    /**
     * The domain an entry belongs to, or null when the entry belongs to no domain.
     *
     * The attribution follows the table of the domain design 2.3. The tower records it at the
     * moment of the acceptance, so the answer does not depend on the history of the ledger.
     */
    public function domainOfEntry(Entry $entry): ?string;

    /**
     * The current version of a ticket, or null when the ticket is not known.
     *
     * A ticket that exists has the version 1. Every state transition the tower accepts moves the
     * ticket to the next version, so the version tells the client whether the state it saw is
     * still the current one (spec 3.6).
     */
    public function versionOfTicket(string $ticketId): ?int;

    /**
     * Moves a ticket to its next version.
     *
     * The tower calls this when it accepts a state transition. The version only moves forward.
     */
    public function advanceTicketVersion(string $ticketId): void;

    /**
     * The current claim epoch of a ticket, or null when the ticket is not known.
     */
    public function claimEpochOfTicket(string $ticketId): ?int;

    /**
     * Records the claim epoch of a ticket.
     *
     * The claim epoch fences the reports of the older claims (spec 3.5). A report that carries
     * an epoch older than the one of the ticket is refused.
     */
    public function recordClaimEpochOfTicket(string $ticketId, int $claimEpoch): void;

    /** The slugs that are already used under the given parent node. */
    public function slugsUnder(string $parentDomainId): array;

    /** The slugs of the milestones that belong to the given domain. */
    public function milestoneSlugsOf(string $domainId): array;

    /**
     * The milestones of the ledger, ordered by watermark.
     *
     * The front shows the milestones below a target, so it needs to know which milestone belongs
     * to which domain and what its display name is.
     *
     * The list holds every milestone entry. A milestone that was published again holds two
     * entries, and the front shows it once: the identities of the milestones are the pairs of
     * their domain id and their slug, and the front reads them through `milestoneIdentities()`.
     *
     * @return Entry[]
     */
    public function milestones(): array;

    /**
     * The milestones of the ledger, collapsed into one identity per milestone.
     *
     * The identity of a milestone is the pair of its domain id and its slug. The ledger is append
     * only, so a milestone that was published again holds several entries; the front shows it once
     * and takes each of its fields from the newest entry that carries it (TOWER-7-DISCLOSURE-4).
     *
     * @return LedgerIdentity[]
     */
    public function milestoneIdentities(): array;

    /**
     * The milestone of a domain that carries the given slug, or null when there is none.
     *
     * Two milestones of one node may carry the same slug (domain design 3.3), so the first one
     * the ledger holds is the one the front shows. The identity of the milestone is read through
     * `milestoneIdentity()`, which collapses the entries of the milestone into one.
     */
    public function milestoneOf(string $domainId, string $slug): ?Entry;

    /**
     * The merged view of the milestone of a domain that carries the given slug.
     *
     * The merged view is the milestone itself, not one of its entries: every field is taken from
     * the newest entry that carries it (TOWER-7-DISCLOSURE-4).
     */
    public function milestoneIdentity(string $domainId, string $slug): ?LedgerIdentity;

    /**
     * The domain a milestone belongs to, or null when the milestone is not known.
     */
    public function domainOfMilestone(string $milestoneEntryId): ?string;

    /**
     * The ticket entries of the ledger, ordered by watermark.
     *
     * The front shows the tickets below a target, so it needs the state and the title of each
     * ticket. The state of a ticket is the state of its newest entry, because the tower is the
     * authority of the state transitions (spec 4.1).
     *
     * The list holds every ticket entry. A ticket that was published again holds two entries, and
     * the front shows it once: the identity of a ticket is its ticket id, and the front reads the
     * tickets through `ticketIdentities()`.
     *
     * @return Entry[]
     */
    public function tickets(): array;

    /**
     * The tickets of the ledger, collapsed into one identity per ticket.
     *
     * The identity of a ticket is its ticket id. The ledger is append only, so a ticket that was
     * published again holds several entries; the front shows it once and takes each of its fields
     * from the newest entry that carries it (TOWER-7-DISCLOSURE-4).
     *
     * @return LedgerIdentity[]
     */
    public function ticketIdentities(): array;

    /**
     * The entry that registered a ticket, or null when the ledger holds no ticket under that
     * identity.
     *
     * The front shows the page of a ticket, and the page starts from the entry that registered
     * it.
     */
    public function ticketEntryOf(string $ticketId): ?Entry;

    /**
     * The merged view of a ticket, or null when the ledger holds no ticket under that identity.
     *
     * The merged view is the ticket itself, not one of its entries: every field is taken from the
     * newest entry that carries it (TOWER-7-DISCLOSURE-4).
     */
    public function ticketIdentity(string $ticketId): ?LedgerIdentity;

    /**
     * The entries of the ledger that belong to a ticket, ordered by watermark.
     *
     * The trail of a ticket is made of the entries that carry its identity: the entry that
     * registered it and the transitions that moved it.
     *
     * @return Entry[]
     */
    public function entriesOfTicket(string $ticketId): array;

    /**
     * The identities of the tickets whose trailing digits parse as the given number.
     *
     * The number of a ticket is the number the trailing digits of its identity name, read as an
     * integer. The method answers every candidate, because the caller needs to know that exactly
     * one of them answers: none and more than one both address nothing.
     *
     * @return array<int, string>
     */
    public function ticketsWithNumber(int $number): array;

    /**
     * The identities of the UNASSIGNED tickets whose trailing digits parse as the given number.
     *
     * An unassigned ticket is a ticket whose current milestone binding is null: the milestone of
     * a ticket is the value of the newest entry of the ticket that CARRIES a milestone, and an
     * entry without the key does not clear an earlier binding (MCT-0035). The root address of a
     * ticket (`/{repository}.mewmew/!{number}`) is resolved with this method, so that a ticket
     * that carries a milestone is addressed by the milestone form alone (TOWER-8-UNASSIGNED).
     *
     * @return array<int, string>
     */
    public function unassignedTicketsWithNumber(int $number): array;

    /**
     * The state a ticket holds, or an empty string when the ticket carries none.
     *
     * The state is read from the payload of the ticket entry and of the transitions of the
     * ticket. The transition that the tower accepted last wins, because it is the newest one.
     */
    public function stateOfTicket(string $ticketId): string;

    /**
     * The instruction a ticket holds, or null when the ticket carries none.
     *
     * The instruction is read from the payload of the ticket entry and of the entries that came
     * after it. The newest entry that carries an instruction wins, the same way the newest
     * transition wins for the state: the instruction of a ticket that was published again is the
     * one that came last.
     */
    public function instructionOfTicket(string $ticketId): ?string;

    /**
     * The milestone a ticket belongs to, or null when it belongs to none.
     *
     * The milestone of a ticket is named by the slug in the payload of the ticket entry or of
     * its transitions.
     */
    public function milestoneOfTicket(string $ticketId): ?string;

    /**
     * The labels of a ticket, or an empty list when it carries none.
     *
     * The labels are named in the payload of the ticket entry and of its transitions.
     *
     * @return array<int, string>
     */
    public function labelsOfTicket(string $ticketId): array;

    /**
     * The visibility rules the ledger holds, oldest first.
     *
     * Every rule carries its ledger order (watermark): several rules for the same subject are a
     * setting change, and the newest rule wins (spec 9.3).
     */
    public function visibilityRules(): array;

    /**
     * The queue items of the ledger, ordered by watermark.
     *
     * @return Entry[]
     */
    public function queueItems(): array;

    /**
     * The lease the actor holds at the given instant, or null when it holds none.
     *
     * A lease that has expired is not held any more: it returns to the queue automatically.
     */
    public function findActiveLease(string $actorId, \DateTimeImmutable $now): ?Lease;

    /**
     * The leases the actor holds at the given instant.
     *
     * An actor may hold more than one lease: it may work on several work items at the same time.
     * The dequeue answers with the lease of the work item that matches the destination of the
     * request, so the whole set is needed.
     *
     * @return Lease[]
     */
    public function activeLeasesOf(string $actorId, \DateTimeImmutable $now): array;

    /**
     * The lease of the queue item, or null when the item has no lease at all.
     *
     * Unlike findActiveLease() this does not judge the expiry: the caller needs the lease of the
     * item itself, not the lease the actor happens to hold.
     */
    public function leaseOf(string $queueItemId): ?Lease;

    /**
     * The lease of the queue item when it is still valid at the given instant.
     *
     * The method answers whether the item is claimed at that instant. The two answers are asked
     * apart because the lease-extend operation must refuse an expired lease, while the dequeue
     * must let the item return to the queue.
     */
    public function activeLeaseOf(string $queueItemId, \DateTimeImmutable $now): ?Lease;

    /** Whether the queue item holds a lease that is still valid at the given instant. */
    public function hasActiveLease(string $queueItemId, \DateTimeImmutable $now): bool;

    /** The claim entry that belongs to the lease of the queue item. */
    public function claimOf(string $queueItemId): ?Entry;

    /** Grants the lease of a queue item. */
    public function grantLease(Lease $lease): void;

    /**
     * Moves the deadline of a lease forward.
     *
     * The move keeps the holder and the claim epoch of the lease: an extension is not a new
     * claim (spec 3.5).
     */
    public function extendLease(Lease $lease): void;

    /** Records the claim entry that belongs to the lease of a queue item. */
    public function attachClaim(string $queueItemId, string $claimEntryId): void;

    /**
     * Expires the leases that have expired at the given instant.
     *
     * An expired lease returns to the queue automatically (spec 3.5). The tower does the work
     * when it looks for a candidate, so the return does not need a background job.
     */
    public function expireLeases(\DateTimeImmutable $now): int;

    /**
     * The next claim epoch of the repository.
     *
     * The epoch increases with every claim and fences the reports of the older claims.
     */
    public function nextClaimEpoch(): int;

    /**
     * Runs the select-and-lease of a work item atomically (spec 3.5).
     *
     * The tower selects the oldest unclaimed queue item that matches the scope of the requester
     * and the requested destination, and it attaches a lease to it. The selection and the claim
     * happen in one database transaction, so two nodes that dequeue at the same time never
     * receive the same item: there is no window between the read of the candidate and the write
     * of the lease.
     *
     * The call takes a callback that produces the claim entry from the candidate and the claim
     * epoch, so that the claim entry keeps the identity rules of the ledger while the epoch is
     * assigned inside the transaction.
     *
     * @param callable(Entry, int): Entry $claimFactory Builds the claim entry from the candidate
     *                                                    and the claim epoch.
     * @param callable(Entry): bool $isCandidate Decides whether a queue item is a candidate.
     *
     * @return array{0: Entry, 1: Lease, 2: Entry}|null The candidate, the lease and the claim
     *                                                    entry, or null when there is no candidate.
     */
    public function claimOldestCandidate(
        callable $claimFactory,
        callable $isCandidate,
    ): ?array;
}
