<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Dequeue;

use MeOwVERsE\TowerPhp\Domain\Auth\AuthenticatedCaller;
use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;
use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Scope\Lease;
use MeOwVERsE\TowerPhp\Domain\Scope\Scope;
use MeOwVERsE\TowerPhp\Domain\Time\IClock;

/**
 * The dequeue of a work item (spec 3.5, domain design 4.3).
 *
 * The tower selects the oldest unclaimed queue item that matches the scope of the requester and
 * the requested destination, attaches a lease to it and returns it. The selection and the claim
 * are atomic: two nodes that dequeue at the same time never receive the same item.
 *
 * The lease lasts 15 minutes and the tower clock decides the expiry, so the clock skew between
 * the nodes has no effect. An expired lease returns to the queue automatically. The claim epoch
 * increases with every claim and fences the reports of the older claims.
 */
final class DequeueService
{
    public function __construct(private readonly IClock $clock)
    {
    }

    /**
     * Claims a work item for the caller.
     *
     * @param string|null $targetRole Restrict the candidates to the items of this role.
     * @param string|null $targetActorPool Restrict the candidates to the items of this pool.
     */
    public function dequeue(
        ILedgerRepository $repository,
        AuthenticatedCaller $caller,
        ?string $targetRole,
        ?string $targetActorPool,
    ): DequeueResult {
        $now = $this->clock->now();
        $tree = $repository->domainTree();
        $scope = $caller->scopeDomainIds === []
            ? Scope::full()
            : new Scope(Scope::FULL, $caller->scopeDomainIds);

        $lease = $repository->findActiveLease($caller->actorId, $now);
        if ($lease !== null) {
            // A repeated dequeue by the actor that holds the lease returns the same item and the
            // same lease. The lease is not extended and the claim epoch does not advance.
            $item = $repository->findById($lease->queueItemId);
            if ($item !== null) {
                $claim = $repository->claimOf($lease->queueItemId);
                return new DequeueResult($item, $lease, $claim, $repository->headWatermark());
            }
        }

        $candidate = $this->selectCandidate($repository, $tree, $scope, $targetRole, $targetActorPool);
        if ($candidate === null) {
            // An empty queue is not an error.
            return new DequeueResult(null, null, null, $repository->headWatermark());
        }

        $epoch = $repository->nextClaimEpoch();
        $payload = ['claim_epoch' => $epoch, 'queue_item_id' => $candidate->id];
        $claim = new Entry(
            self::newEntryId(),
            EntryKind::CLAIM,
            $candidate->ticketId,
            $caller->actorId,
            $now->format('Y-m-d\TH:i:s.v\Z'),
            $payload,
            CanonicalJson::sha256($payload),
        );
        $accepted = $repository->append($claim);

        // The claim epoch of the ticket moves with the claim, so that a report that carries an
        // older epoch is fenced out (spec 3.5).
        if ($candidate->ticketId !== null) {
            $repository->recordClaimEpochOfTicket($candidate->ticketId, $epoch);
        }

        $lease = new Lease(
            $candidate->id,
            $caller->actorId,
            $epoch,
            $now->add(new \DateInterval('PT' . Lease::DURATION_SECONDS . 'S')),
        );
        $repository->grantLease($lease);
        $repository->attachClaim($candidate->id, $accepted->id);

        return new DequeueResult($candidate, $lease, $accepted, $repository->headWatermark());
    }

    /**
     * Selects the oldest unclaimed queue item that matches the request.
     */
    private function selectCandidate(
        ILedgerRepository $repository,
        \MeOwVERsE\TowerPhp\Domain\Scope\DomainTree $tree,
        Scope $scope,
        ?string $targetRole,
        ?string $targetActorPool,
    ): ?Entry {
        foreach ($repository->queueItems() as $item) {
            if ($repository->hasActiveLease($item->id, $this->clock->now())) {
                continue;
            }
            $domainId = $repository->domainOfEntry($item);
            if ($domainId !== null) {
                if (!$scope->covers($tree, $domainId)) {
                    continue;
                }
                $node = $tree->find($domainId);
                if ($node !== null && $node->isFrozen()) {
                    // A queue item of a frozen domain is not a candidate (domain design 4.3).
                    continue;
                }
            }
            if ($targetRole !== null && ($item->payload['target_role'] ?? null) !== $targetRole) {
                continue;
            }
            if ($targetActorPool !== null
                && ($item->payload['target_actor_pool'] ?? null) !== $targetActorPool) {
                continue;
            }
            return $item;
        }
        return null;
    }

    /** The id of a claim entry the tower creates. */
    private static function newEntryId(): string
    {
        $bytes = random_bytes(16);
        $bytes[6] = chr((ord($bytes[6]) & 0x0f) | 0x70);
        $bytes[8] = chr((ord($bytes[8]) & 0x3f) | 0x80);
        $hex = bin2hex($bytes);
        return sprintf(
            '%s-%s-%s-%s-%s',
            substr($hex, 0, 8),
            substr($hex, 8, 4),
            substr($hex, 12, 4),
            substr($hex, 16, 4),
            substr($hex, 20, 12)
        );
    }
}
