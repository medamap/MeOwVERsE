<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Lease;

use MeOwVERsE\TowerPhp\Domain\Auth\AuthenticatedCaller;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Scope\Lease;
use MeOwVERsE\TowerPhp\Domain\Scope\LeaseExtension;
use MeOwVERsE\TowerPhp\Domain\Time\IClock;

/**
 * The extension of a lease (spec 3.5).
 *
 * The extension is a dedicated operation: it is not a heartbeat style re-dequeue. It moves the
 * deadline of the lease forward and nothing else. In particular it does not create a new claim
 * and it does not move the claim epoch: the holder of the lease stays the holder, and the epoch
 * that fences its reports stays the epoch it was claimed with.
 *
 * The extension is fenced by the claim epoch as well. A request that carries an epoch older than
 * the epoch of the lease is refused, so a holder that lost the item to a later claim cannot extend
 * the lease it no longer holds. The request that carries no epoch at all is refused too, for the
 * same reason: the client cannot prove that it is the holder of the current claim.
 */
final class LeaseExtendService
{
    public function __construct(private readonly IClock $clock)
    {
    }

    /**
     * Extends the lease of a queue item.
     *
     * @param string $queueItemId The queue item whose lease is extended.
     * @param int|null $claimEpoch The claim epoch the client believes to be current.
     *
     * @throws LeaseExtensionRefusedException When the lease cannot be extended.
     */
    public function extend(
        ILedgerRepository $repository,
        AuthenticatedCaller $caller,
        string $queueItemId,
        ?int $claimEpoch,
    ): LeaseExtensionResult {
        $now = $this->clock->now();

        if ($claimEpoch === null) {
            throw new LeaseExtensionRefusedException(
                'lease_epoch_required',
                'A lease extension carries the claim epoch the client believes to be current.',
            );
        }

        // The lease of the item itself, judged by the tower clock (spec 4.3).
        $lease = $repository->activeLeaseOf($queueItemId, $now);
        if ($lease === null) {
            throw new LeaseExtensionRefusedException(
                'lease_not_found',
                'The queue item holds no lease that is still valid.',
            );
        }

        if ($lease->claimedBy !== $caller->actorId) {
            throw new LeaseExtensionRefusedException(
                'lease_not_held',
                'The lease of the queue item is held by another actor.',
            );
        }

        // The fencing. A holder that lost the item to a later claim carries an older epoch, and
        // it may not extend the lease it no longer holds.
        if ($claimEpoch !== $lease->claimEpoch) {
            throw new LeaseExtensionRefusedException(
                'stale_claim_epoch',
                'The claim epoch ' . $claimEpoch . ' is not the epoch ' . $lease->claimEpoch
                    . ' of the lease of the queue item.',
            );
        }

        // The extension moves the deadline forward. The new deadline is the later of the deadline
        // the lease has and the deadline that the tower clock would give a fresh claim, plus the
        // duration of a lease. The deadline therefore moves forward by at least the duration of a
        // lease, and it never moves backward: an extension cannot shorten a lease.
        $from = $lease->expiresAt > $now ? $lease->expiresAt : $now;
        $extended = new Lease(
            $lease->queueItemId,
            $lease->claimedBy,
            $lease->claimEpoch,
            $from->add(new \DateInterval('PT' . Lease::DURATION_SECONDS . 'S')),
        );
        $repository->extendLease($extended);

        return new LeaseExtensionResult(
            new LeaseExtension(
                $extended->queueItemId,
                $extended->claimedBy,
                $extended->claimEpoch,
                $extended->expiresAt,
                $lease->expiresAt,
            ),
            $repository->headWatermark(),
        );
    }
}
