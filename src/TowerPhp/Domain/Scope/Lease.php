<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Scope;

/**
 * A lease of a queue item (spec 3.5).
 *
 * The lease lasts 15 minutes. The tower clock is authoritative for the expiry, so the clock skew
 * between the nodes has no effect. The claim epoch fences the reports of the older claims.
 */
final class Lease
{
    /** The duration of a lease in seconds. 15 minutes. */
    public const DURATION_SECONDS = 900;

    /**
     * @param string $queueItemId The queue item the lease holds.
     * @param string $claimedBy The actor that holds the lease.
     * @param int $claimEpoch The fencing epoch of the claim.
     * @param \DateTimeImmutable $expiresAt The instant the lease expires at.
     */
    public function __construct(
        public readonly string $queueItemId,
        public readonly string $claimedBy,
        public readonly int $claimEpoch,
        public readonly \DateTimeImmutable $expiresAt,
    ) {
    }

    /** Whether the lease has expired at the given instant. */
    public function isExpiredAt(\DateTimeImmutable $now): bool
    {
        return $now >= $this->expiresAt;
    }
}
