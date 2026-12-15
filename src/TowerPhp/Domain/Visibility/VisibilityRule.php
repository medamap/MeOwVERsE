<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Visibility;

/**
 * One visibility rule: a declaration that a subject is published at a level (spec 9.3).
 *
 * The rules are kept as ledger entries. This type is the evaluated form of such an entry.
 *
 * The value of a rule is a disclosure level. The two legacy values keep working: `public` means
 * `summary_open` and `private` means that the node does not appear at all.
 */
final class VisibilityRule
{
    public const VALUE_PUBLIC = 'public';
    public const VALUE_PRIVATE = 'private';

    /**
     * @param VisibilitySubject $subject The subject the rule is about.
     * @param string $value The value of the rule: a disclosure level or one of the legacy values.
     */
    public function __construct(
        public readonly VisibilitySubject $subject,
        public readonly string $value,
    ) {
    }

    /** The disclosure level the rule declares. */
    public function level(): DisclosureLevel
    {
        return DisclosureLevel::ofValue($this->value);
    }

    /** Whether the rule publishes the subject. */
    public function isPublic(): bool
    {
        return !$this->isPrivate();
    }

    /** Whether the rule keeps the subject private. */
    public function isPrivate(): bool
    {
        return $this->level()->isHidden();
    }
}
