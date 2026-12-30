<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Queue;

use MeOwVERsE\TowerPhp\Domain\Auth\AuthenticatedCaller;
use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;
use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Entries\RejectionReason;
use MeOwVERsE\TowerPhp\Application\Push\PushResult;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;
use MeOwVERsE\TowerPhp\Domain\Scope\Scope;
use MeOwVERsE\TowerPhp\Domain\Time\IClock;

/**
 * The queue of the work items (spec 3.4).
 *
 * The queue has no storage of its own. Queueing a work item is the push of a queue-item entry,
 * and the endpoint is a convenience form of the same operation: it produces the same entry, the
 * same watermark and the same per entry result (the fixture queue.golden.json, semantics).
 */
final class QueueService
{
    public function __construct(private readonly IClock $clock)
    {
    }

    /**
     * Queues a work item.
     *
     * @param string|null $entryId The client supplied id of the queue item. Supplying it makes
     *                            the request idempotent.
     * @param string|null $ticketId The ticket the work item belongs to.
     * @param string|null $targetRole The destination role.
     * @param string|null $targetActorPool The destination actor pool.
     * @param string|null $body The work description.
     *
     * @throws InvalidQueueRequestException When the destination is missing or ambiguous.
     */
    public function queue(
        ILedgerRepository $repository,
        AuthenticatedCaller $caller,
        ?string $entryId,
        ?string $ticketId,
        ?string $targetRole,
        ?string $targetActorPool,
        ?string $body,
    ): QueueResult {
        if (($targetRole === null) === ($targetActorPool === null)) {
            throw new InvalidQueueRequestException(
                'Exactly one of target_role or target_actor_pool is required.'
            );
        }

        $id = $entryId ?? self::newEntryId();
        $payload = [];
        if ($targetRole !== null) {
            $payload['target_role'] = $targetRole;
        } else {
            $payload['target_actor_pool'] = $targetActorPool;
        }
        if ($body !== null && $body !== '') {
            $payload['body'] = $body;
        }

        $entry = new Entry(
            $id,
            EntryKind::QUEUE_ITEM,
            $ticketId,
            $caller->actorId,
            $this->clock->now()->format('Y-m-d\TH:i:s.v\Z'),
            $payload,
            CanonicalJson::sha256($payload),
        );

        $existing = $repository->findById($entry->id);
        if ($existing !== null) {
            if ($existing->sha256 !== $entry->sha256) {
                return new QueueResult([
                    PushResult::rejected(
                        $entry,
                        RejectionReason::ID_CONFLICT,
                        'An entry with the same id already exists with a different sha256.',
                    ),
                ], $repository->headWatermark());
            }
            return new QueueResult([
                PushResult::duplicate($entry, (int) $existing->watermark),
            ], $repository->headWatermark());
        }

        $tree = $repository->domainTree();
        $scope = $caller->scopeDomainIds === []
            ? Scope::full()
            : new Scope(Scope::FULL, $caller->scopeDomainIds);

        $domainId = $repository->domainOfEntry($entry);
        if ($domainId !== null && !$scope->covers($tree, $domainId)) {
            return new QueueResult([
                PushResult::rejected(
                    $entry,
                    RejectionReason::OUT_OF_SCOPE,
                    'The domain of the entry is outside the writing scope of the issuing node.',
                ),
            ], $repository->headWatermark());
        }
        if ($domainId !== null) {
            $node = $tree->find($domainId);
            if ($node !== null && $node->isFrozen()) {
                return new QueueResult([
                    PushResult::rejected(
                        $entry,
                        RejectionReason::DOMAIN_FROZEN,
                        'The domain is frozen for a transfer.',
                    ),
                ], $repository->headWatermark());
            }
        }

        $accepted = $repository->append($entry);
        return new QueueResult([
            PushResult::accepted($entry, (int) $accepted->watermark),
        ], $repository->headWatermark());
    }

    /** The id of a queue item the client did not name. */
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

/** The queue request itself is not usable. */
final class InvalidQueueRequestException extends \RuntimeException
{
}
