<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Time;

/**
 * The clock of the tower.
 *
 * The tower clock is authoritative for the lease expiry (spec 4.3). The abstraction exists so
 * that the tests can move the clock without waiting.
 */
interface IClock
{
    /** The current instant. */
    public function now(): \DateTimeImmutable;
}
