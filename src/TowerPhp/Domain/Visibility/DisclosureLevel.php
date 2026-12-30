<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Visibility;

/**
 * The disclosure level of a node (spec 9.3, the boss ruling of 2026-12-15).
 *
 * Publication is not binary. Every node (domain / milestone / ticket) has a level, and the front
 * shows each viewer only what the level and the viewer's authentication allow.
 *
 * | Level           | What a viewer sees                                                              |
 * |-----------------|---------------------------------------------------------------------------------|
 * | `full_closed`   | Aggregates only: the total ticket count, the completed count, the cancelled count. No rates, no lists, no text. |
 * | `progress_open` | The above plus the milestone progress rates (percent and bar). No ticket lists.  |
 * | `summary_open`  | The above plus the ticket lists with the current state and the milestone and domain pages as today. |
 * | `full_open`     | The above plus the instruction of the ticket and the progress note (所感) of the milestone. |
 *
 * The level `private` is not a level of the ladder of the table above: it is the closed side of
 * it. A node whose level is private does not appear at all, not even in the aggregates.
 *
 * The two legacy values keep working. `public` means `summary_open`, and `private` means the node
 * does not appear at all. The production rules and the conformance seeds rely on this.
 */
final class DisclosureLevel
{
    /** The node does not appear at all, not even in the aggregates. */
    public const PRIVATE = 'private';

    /** The aggregates only: the total, the completed and the cancelled counts. */
    public const FULL_CLOSED = 'full_closed';

    /** The aggregates and the progress rates. */
    public const PROGRESS_OPEN = 'progress_open';

    /** The aggregates, the rates and the lists. */
    public const SUMMARY_OPEN = 'summary_open';

    /** Everything, including the instruction and the progress note. */
    public const FULL_OPEN = 'full_open';

    /** The legacy value of the rules: the same as `summary_open`. */
    public const LEGACY_PUBLIC = 'public';

    /**
     * The ladder of the levels, from the most closed to the most open.
     *
     * The order is the order of what a viewer may see: a bigger rank shows more. It also decides
     * the authentication cap: the anonymous viewer never sees more than `summary_open`.
     *
     * @var array<int, string>
     */
    public const LADDER = [
        self::PRIVATE,
        self::FULL_CLOSED,
        self::PROGRESS_OPEN,
        self::SUMMARY_OPEN,
        self::FULL_OPEN,
    ];

    /**
     * @param string $name The name of the level.
     */
    private function __construct(
        public readonly string $name,
    ) {
    }

    /**
     * The level of a name, or null when the name is not a level of the ladder.
     */
    public static function named(string $name): ?self
    {
        return in_array($name, self::LADDER, true) ? new self($name) : null;
    }

    /**
     * The level a rule value stands for.
     *
     * The legacy values keep working: `public` is `summary_open` and `private` is `private`. A
     * value the tower does not know is the closed side (`private`), because the safe side of an
     * unknown rule is the one that shows nothing.
     */
    public static function ofValue(string $value): self
    {
        $value = trim($value);
        if ($value === self::LEGACY_PUBLIC) {
            return new self(self::SUMMARY_OPEN);
        }
        $named = self::named($value);
        if ($named !== null) {
            return $named;
        }
        return new self(self::PRIVATE);
    }

    /** The level of a name, or the closed side when the name is not a level. */
    public static function of(string $name): self
    {
        return self::named($name) ?? new self(self::PRIVATE);
    }

    /** The level of a node that no rule publishes: the node does not appear at all. */
    public static function hidden(): self
    {
        return new self(self::PRIVATE);
    }

    /**
     * The level of the anonymous viewer: never more open than `full_closed`.
     *
     * The cap is the vitals (TOWER-11-DISCLOSURE-STAGES design 5.1): the anonymous viewer sees
     * the vitals only, whatever the rule of a node says. A rule of `full_open` does not lift the
     * cap of the viewer (design 5.2).
     */
    public static function anonymousCap(): self
    {
        return new self(self::FULL_CLOSED);
    }

    /**
     * The position of the level in the ladder. A bigger number is a more open level.
     */
    public function rank(): int
    {
        return (int) array_search($this->name, self::LADDER, true);
    }

    /** Whether the node does not appear at all. */
    public function isHidden(): bool
    {
        return $this->name === self::PRIVATE;
    }

    /** Whether the viewer may see the aggregates of the node. */
    public function showsVitals(): bool
    {
        return $this->rank() >= self::rankOf(self::FULL_CLOSED);
    }

    /** Whether the viewer may see the progress rates of the node. */
    public function showsRates(): bool
    {
        return $this->rank() >= self::rankOf(self::PROGRESS_OPEN);
    }

    /** Whether the viewer may see the lists of the node. */
    public function showsLists(): bool
    {
        return $this->rank() >= self::rankOf(self::SUMMARY_OPEN);
    }

    /**
     * Whether the viewer may see the names of the nodes.
     *
     * The name of a node is what the card of a milestone and the tree of the domains carry. The
     * vitals name no node, and the stage 2 sees the rates only, so it sees no name either. The
     * names come with the lists, so the level that shows the lists shows the names
     * (TOWER-11-DISCLOSURE-STAGES design 4.6).
     */
    public function showsNames(): bool
    {
        return $this->rank() >= self::rankOf(self::SUMMARY_OPEN);
    }

    /** Whether the viewer may see the full text of the node: the instruction and the note. */
    public function showsFullText(): bool
    {
        return $this->rank() >= self::rankOf(self::FULL_OPEN);
    }

    /**
     * The more closed of the two levels.
     *
     * This is the rule of the cap: the anonymous viewer never sees more than `full_closed`, and
     * the cap of the stage of an account is composed with the level of the rule the same way: the
     * more closed side of the two wins (TOWER-11-DISCLOSURE-STAGES design 3.3).
     */
    public function cappedBy(self $cap): self
    {
        return $this->rank() <= $cap->rank() ? $this : $cap;
    }

    /** Whether this level is more closed than the other one. */
    public function isMoreClosedThan(self $other): bool
    {
        return $this->rank() < $other->rank();
    }

    /**
     * The legacy name of the level.
     *
     * The legacy values are the two the tower knew before the levels existed. A level that is
     * not one of them has no legacy name.
     */
    public function legacyValue(): ?string
    {
        return match ($this->name) {
            self::PRIVATE => VisibilityRule::VALUE_PRIVATE,
            self::SUMMARY_OPEN => VisibilityRule::VALUE_PUBLIC,
            default => null,
        };
    }

    /** The rank of a level of the ladder. */
    private static function rankOf(string $name): int
    {
        return (int) array_search($name, self::LADDER, true);
    }
}
