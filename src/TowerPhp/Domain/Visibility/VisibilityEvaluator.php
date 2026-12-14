<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Visibility;

use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;

/**
 * The evaluation of the visibility rules (spec 9.3, domain design 5).
 *
 * The evaluation order is by specificity: an individual ticket beats a label, a label beats a
 * milestone, a milestone beats a domain, and the default of the repository beats nothing. The
 * first matching level wins. When several rules match at the winning level, private wins: that
 * is the safe side. The default of the repository is private.
 *
 * A node without a domain rule inherits the rule of the closest ancestor domain. This is how
 * the publication flag of a domain is realized (domain design 5). The inheritance is the
 * evaluation order itself: the domain is one step of the specificity ladder, so the closest
 * ancestor is the one that matches first.
 */
final class VisibilityEvaluator
{
    /**
     * The evaluation order. The first matching level wins.
     *
     * @var array<int, string>
     */
    public const ORDER = [
        VisibilitySubject::TYPE_TICKET,
        VisibilitySubject::TYPE_LABEL,
        VisibilitySubject::TYPE_MILESTONE,
        VisibilitySubject::TYPE_DOMAIN,
    ];

    /**
     * The subject of an evaluation, with the context the evaluation needs.
     */
    public function __construct(
        public readonly string $subjectType,
        public readonly string $subjectValue,
        public readonly ?string $domainId = null,
        public readonly ?string $label = null,
        public readonly ?string $milestone = null,
    ) {
    }

    /**
     * Evaluates the rules against the subject.
     *
     * @param VisibilityRule[] $rules The rules the evaluation considers.
     * @param DomainTree $tree The domain tree, used for the inheritance from the ancestors.
     *
     * @return array{value: string, visible: bool} The evaluated value and whether the subject is
     *                                             published.
     */
    public function evaluate(array $rules, DomainTree $tree): array
    {
        foreach (self::ORDER as $level) {
            $candidate = $this->candidateOf($level);
            if ($candidate === null) {
                continue;
            }
            $matches = $this->matching($rules, $level, $candidate);
            if ($matches === []) {
                continue;
            }
            return $this->decide($matches);
        }

        // A node without a domain rule falls back to the closest ancestor domain.
        if ($this->domainId !== null) {
            foreach ($tree->ancestorsOf($this->domainId) as $ancestorId) {
                $matches = $this->matching($rules, VisibilitySubject::TYPE_DOMAIN, $ancestorId);
                if ($matches === []) {
                    continue;
                }
                return $this->decide($matches);
            }
        }

        return ['value' => VisibilityRule::VALUE_PRIVATE, 'visible' => false];
    }

    /**
     * The value of the subject at one level of the ladder, or null when the subject has none.
     */
    private function candidateOf(string $level): ?string
    {
        return match ($level) {
            VisibilitySubject::TYPE_TICKET => $this->subjectType === VisibilitySubject::TYPE_TICKET
                ? $this->subjectValue
                : null,
            VisibilitySubject::TYPE_LABEL => $this->label,
            VisibilitySubject::TYPE_MILESTONE => $this->milestone,
            VisibilitySubject::TYPE_DOMAIN => $this->domainId,
            default => null,
        };
    }

    /**
     * The rules that match the candidate at the given level.
     *
     * @param VisibilityRule[] $rules The rules the evaluation considers.
     *
     * @return array<int, VisibilityRule>
     */
    private function matching(array $rules, string $level, string $candidate): array
    {
        $matches = [];
        foreach ($rules as $rule) {
            if ($rule->subject->type === $level && $rule->subject->value === $candidate) {
                $matches[] = $rule;
            }
        }
        return $matches;
    }

    /**
     * Decides the outcome of the matching rules. Private wins on a conflict.
     *
     * @param array<int, VisibilityRule> $matches The matching rules.
     *
     * @return array{value: string, visible: bool}
     */
    private function decide(array $matches): array
    {
        foreach ($matches as $rule) {
            if ($rule->isPrivate()) {
                return ['value' => VisibilityRule::VALUE_PRIVATE, 'visible' => false];
            }
        }
        return ['value' => VisibilityRule::VALUE_PUBLIC, 'visible' => true];
    }
}
