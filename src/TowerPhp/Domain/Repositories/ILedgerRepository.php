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

    /** The visibility rules the ledger holds. */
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

    /** Whether the queue item holds a lease that is still valid at the given instant. */
    public function hasActiveLease(string $queueItemId, \DateTimeImmutable $now): bool;

    /** The claim entry that belongs to the lease of the queue item. */
    public function claimOf(string $queueItemId): ?Entry;

    /** Grants the lease of a queue item. */
    public function grantLease(Lease $lease): void;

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
}
