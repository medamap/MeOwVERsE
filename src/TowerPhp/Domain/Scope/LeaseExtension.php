<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Scope;

/**
 * The extension of a lease (spec 3.5).
 *
 * The extension moves the deadline of a lease forward. It does not create a new claim and it does
 * not move the claim epoch: the holder of the lease stays the holder, and the reports it files
 * keep the epoch they carried before the extension. The epoch fences the claims, not the moments
 * a holder refreshes its deadline, so an extension is not a new claim.
 *
 * The extension is refused when the lease has expired. An expired lease returns to the queue
 * automatically, so there is nothing left to extend; the item has to be claimed again, and that
 * claim carries a new and higher epoch.
 */
final class LeaseExtension
{
    /**
     * @param string $queueItemId The queue item the lease holds.
     * @param string $claimedBy The actor that holds the lease.
     * @param int $claimEpoch The fencing epoch of the claim. It does not move.
     * @param \DateTimeImmutable $expiresAt The instant the lease expires at, after the extension.
     * @param \DateTimeImmutable $previousExpiresAt The instant the lease expired at, before the
     *                                             extension.
     */
    public function __construct(
        public readonly string $queueItemId,
        public readonly string $claimedBy,
        public readonly int $claimEpoch,
        public readonly \DateTimeImmutable $expiresAt,
        public readonly \DateTimeImmutable $previousExpiresAt,
    ) {
    }

    /** The number of seconds the extension moved the deadline by. */
    public function extendedSeconds(): int
    {
        return $this->expiresAt->getTimestamp() - $this->previousExpiresAt->getTimestamp();
    }
}
