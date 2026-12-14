<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Visibility;

/**
 * One visibility rule: a declaration that a subject is public or private (spec 9.3).
 *
 * The rules are kept as ledger entries. This type is the evaluated form of such an entry.
 */
final class VisibilityRule
{
    public const VALUE_PUBLIC = 'public';
    public const VALUE_PRIVATE = 'private';

    /**
     * @param VisibilitySubject $subject The subject the rule is about.
     * @param string $value The value of the rule.
     */
    public function __construct(
        public readonly VisibilitySubject $subject,
        public readonly string $value,
    ) {
    }

    /** Whether the rule publishes the subject. */
    public function isPublic(): bool
    {
        return $this->value === self::VALUE_PUBLIC;
    }

    /** Whether the rule keeps the subject private. */
    public function isPrivate(): bool
    {
        return $this->value === self::VALUE_PRIVATE;
    }
}
