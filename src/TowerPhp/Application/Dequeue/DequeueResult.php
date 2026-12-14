<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Dequeue;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Scope\Lease;

/**
 * The result of a dequeue.
 *
 * When there is no candidate the item, the lease and the claim are null. An empty queue is not
 * an error, so the response is still a success.
 */
final class DequeueResult
{
    /**
     * @param Entry|null $item The claimed queue item.
     * @param Lease|null $lease The lease of the claim.
     * @param Entry|null $claim The claim entry the tower created.
     * @param int $headWatermark The current head watermark of the repository.
     */
    public function __construct(
        public readonly ?Entry $item,
        public readonly ?Lease $lease,
        public readonly ?Entry $claim,
        public readonly int $headWatermark,
    ) {
    }
}
