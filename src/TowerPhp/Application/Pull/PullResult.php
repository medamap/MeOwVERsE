<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Pull;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;

/**
 * The result of a pull: the delivered entries and the head watermark of the repository.
 */
final class PullResult
{
    /**
     * @param Entry[] $entries The entries the caller may see, ordered by watermark.
     * @param int $headWatermark The current head watermark of the repository.
     */
    public function __construct(
        public readonly array $entries,
        public readonly int $headWatermark,
    ) {
    }
}
