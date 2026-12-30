<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Entries;

/**
 * The version of the state of a ticket, and the optimistic concurrency that guards it.
 *
 * A ticket that exists has the version 1. Every state transition the tower accepts moves the
 * ticket to the next version. A state transition entry carries the version its client believes to
 * be current, and the tower refuses the entry when that belief does not hold (spec 3.6).
 *
 * The tower never retries and never overwrites on its own (spec 3.6). The comparison is therefore
 * a plain equality against the version the tower holds, and the tower advances the version itself
 * when it accepts the transition.
 */
final class TicketVersion
{
    /** The version a ticket holds when it is created. */
    public const INITIAL = 1;

    /**
     * @param int $current The version the tower holds.
     */
    public function __construct(public readonly int $current)
    {
        if ($current < self::INITIAL) {
            throw new \InvalidArgumentException(
                'The version of a ticket is ' . self::INITIAL . ' or more, not ' . $current . '.'
            );
        }
    }

    /** The version of a ticket the tower does not know yet. */
    public static function unknown(): self
    {
        return new self(self::INITIAL);
    }

    /**
     * Whether the entry that expects the given version may proceed.
     *
     * The equality is the whole rule of the optimistic concurrency (spec 3.6).
     *
     * @param int|null $expected The version the client believes to be current.
     */
    public function accepts(?int $expected): bool
    {
        return $expected === $this->current;
    }

    /** The version the ticket holds after the transition the tower has just accepted. */
    public function advanced(): self
    {
        return new self($this->current + 1);
    }
}
