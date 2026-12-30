<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Time;

use MeOwVERsE\TowerPhp\Domain\Time\IClock;

/**
 * The clock of the tower, reading the wall clock of the host (spec 4.3).
 *
 * The tower clock is authoritative for the expiry of a lease, so the clock of the host decides
 * it. The abstraction behind IClock exists so that the tests can move the clock without waiting.
 */
final class SystemClock implements IClock
{
    /** The current instant, in UTC. */
    public function now(): \DateTimeImmutable
    {
        return new \DateTimeImmutable('now', new \DateTimeZone('UTC'));
    }
}
