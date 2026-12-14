<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Queue;

use MeOwVERsE\TowerPhp\Application\Push\PushResult;

/**
 * The result of a queue request: the results of the queue items and the head watermark.
 */
final class QueueResult
{
    /**
     * @param PushResult[] $results The results, in the order of the request items.
     * @param int $headWatermark The current head watermark of the repository.
     */
    public function __construct(
        public readonly array $results,
        public readonly int $headWatermark,
    ) {
    }
}
