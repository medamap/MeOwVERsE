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
        $scope = self::scopeOf($caller);

        // The lease the actor holds is only a candidate for the answer when it is a lease the
        // request asks for. A dequeue that asks for a different destination must not hand back
        // the item of another destination: the destination is part of the request, so the answer
        // has to answer the request.
        //
        // The actor may hold several leases, one per work item it works on. The answer is the
        // lease of the work item that carries the requested destination.
        foreach ($repository->activeLeasesOf($caller->actorId, $now) as $held) {
            if (!$this->matchesDestination($held->queueItemId, $repository, $targetRole, $targetActorPool)) {
                continue;
            }
            // A repeated dequeue by the actor that holds the lease returns the same item and the
            // same lease. The lease is not extended and the claim epoch does not advance.
            $item = $repository->findById($held->queueItemId);
            if ($item !== null) {
                $claim = $repository->claimOf($held->queueItemId);
                return new DequeueResult($item, $held, $claim, $repository->headWatermark());
            }
        }

        // The selection and the claim happen in one transaction of the repository, so that there
        // is no window in which two towers read the same candidate and both claim it.
        $claimed = $repository->claimOldestCandidate(
            function (Entry $candidate, int $epoch) use ($caller, $now): Entry {
                $payload = ['claim_epoch' => $epoch, 'queue_item_id' => $candidate->id];
                return new Entry(
                    self::newEntryId(),
                    EntryKind::CLAIM,
                    $candidate->ticketId,
                    $caller->actorId,
                    $now->format('Y-m-d\TH:i:s.v\Z'),
                    $payload,
                    CanonicalJson::sha256($payload),
                );
            },
            function (Entry $candidate) use ($repository, $tree, $scope, $targetRole, $targetActorPool): bool {
                return $this->isCandidate($repository, $tree, $scope, $candidate, $targetRole, $targetActorPool);
            },
        );

        if ($claimed === null) {
            // An empty queue is not an error.
            return new DequeueResult(null, null, null, $repository->headWatermark());
        }

        [$candidate, $lease, $claim] = $claimed;

        return new DequeueResult($candidate, $lease, $claim, $repository->headWatermark());
    }

    /**
     * Whether the queue item is a candidate for the request.
     *
     * A candidate is an unclaimed queue item whose domain is inside the scope of the requester,
     * whose domain is not frozen, and whose destination matches the requested one.
     *
     * @param ILedgerRepository $repository The ledger of the repository.
     * @param \MeOwVERsE\TowerPhp\Domain\Scope\DomainTree $tree The domain tree.
     * @param Scope $scope The scope of the requester.
     * @param Entry $item The queue item.
     * @param string|null $targetRole The requested destination role.
     * @param string|null $targetActorPool The requested destination actor pool.
     */
    private function isCandidate(
        ILedgerRepository $repository,
        \MeOwVERsE\TowerPhp\Domain\Scope\DomainTree $tree,
        Scope $scope,
        Entry $item,
        ?string $targetRole,
        ?string $targetActorPool,
    ): bool {
        // The domain membership filters the candidates: an item whose domain is outside the
        // scope of the requester is never a candidate (domain design 4.3).
        $domainId = $repository->domainOfEntry($item);
        if ($domainId !== null) {
            if (!$scope->covers($tree, $domainId)) {
                return false;
            }
            $node = $tree->find($domainId);
            if ($node !== null && $node->isFrozen()) {
                // A queue item of a frozen domain is not a candidate (domain design 4.3).
                return false;
            }
        }

        // The destination filters the candidates as well: an item that is addressed to another
        // role or to another actor pool is not a candidate of this request (spec 3.4 and 3.5).
        if ($targetRole !== null) {
            return ($item->payload['target_role'] ?? null) === $targetRole;
        }
        if ($targetActorPool !== null) {
            return ($item->payload['target_actor_pool'] ?? null) === $targetActorPool;
        }
        return true;
    }

    /**
     * Whether the queue item carries the requested destination.
     *
     * The destination of a queue item is its address: a role or an actor pool (spec 3.4). The
     * request may name one of them, and the item must carry the same one.
     *
     * @param string $queueItemId The identity of the queue item.
     * @param ILedgerRepository $repository The ledger of the repository.
     * @param string|null $targetRole The requested destination role.
     * @param string|null $targetActorPool The requested destination actor pool.
     */
    private function matchesDestination(
        string $queueItemId,
        ILedgerRepository $repository,
        ?string $targetRole,
        ?string $targetActorPool,
    ): bool {
        $item = $repository->findById($queueItemId);
        if ($item === null) {
            return false;
        }
        if ($targetRole !== null) {
            return ($item->payload['target_role'] ?? null) === $targetRole;
        }
        if ($targetActorPool !== null) {
            return ($item->payload['target_actor_pool'] ?? null) === $targetActorPool;
        }
        return true;
    }

    /**
     * The scope of the requester.
     */
    private static function scopeOf(AuthenticatedCaller $caller): Scope
    {
        if ($caller->scopeDomainIds === []) {
            return Scope::full();
        }
        return new Scope(Scope::FULL, $caller->scopeDomainIds);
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
