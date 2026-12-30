<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Visibility;

use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;

/**
 * The evaluation of the visibility rules (spec 9.3, domain design 5).
 *
 * The evaluation order is by specificity: an individual ticket beats a label, a label beats a
 * milestone, a milestone beats a domain, and the default of the repository beats nothing. The
 * first matching level wins. When several rules match at the winning level they match the same
 * subject, and that is a setting change, not a conflict: the newest rule wins — the one with the
 * highest watermark, latest in ledger order (the boss ruling of 2026-12-16). The default of the
 * repository is private.
 *
 * A node without a domain rule inherits the rule of the closest ancestor domain. This is how
 * the publication flag of a domain is realized (domain design 5). The inheritance is the
 * evaluation order itself: the domain is one step of the specificity ladder, so the closest
 * ancestor is the one that matches first.
 *
 * The value of a rule is a disclosure level (the boss ruling of 2026-12-15). The evaluation
 * answers with the level of the subject, and with the legacy value of that level, so that the
 * visibility probe keeps answering `public` and `private` as it did before the levels existed.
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
     * @return array{value: string, visible: bool, level: DisclosureLevel} The evaluated value,
     *                                                                       whether the subject is
     *                                                                       published, and the
     *                                                                       disclosure level of
     *                                                                       the subject.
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

        return $this->outcome(DisclosureLevel::hidden());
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
     * Decides the outcome of the matching rules. The matches share one subject, so this is a
     * setting change: the newest rule wins — the one with the highest watermark. A rule whose
     * order is unknown loses against any rule whose order is known. On a tie the later rule in
     * the array wins; the loaders keep the array oldest-first.
     *
     * @param array<int, VisibilityRule> $matches The matching rules.
     *
     * @return array{value: string, visible: bool, level: DisclosureLevel}
     */
    private function decide(array $matches): array
    {
        $winner = null;
        $winnerOrder = null;
        foreach ($matches as $rule) {
            $order = $rule->watermark ?? 0;
            if ($winner === null || $order >= $winnerOrder) {
                $winner = $rule;
                $winnerOrder = $order;
            }
        }
        return $this->outcome($winner === null ? DisclosureLevel::hidden() : $winner->level());
    }

    /**
     * The outcome of an evaluation.
     *
     * The legacy value of the level is the value the probe answered before the levels existed:
     * `public` for a published subject and `private` for a hidden one. The level itself is
     * answered beside it, so that a caller may know how much of the subject it may show.
     *
     * @param DisclosureLevel $level The level of the subject.
     *
     * @return array{value: string, visible: bool, level: DisclosureLevel}
     */
    private function outcome(DisclosureLevel $level): array
    {
        return [
            'value' => $level->isHidden() ? VisibilityRule::VALUE_PRIVATE : VisibilityRule::VALUE_PUBLIC,
            'visible' => !$level->isHidden(),
            'level' => $level,
        ];
    }
}
