<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Front\FrontTarget;
use MeOwVERsE\TowerPhp\Domain\Front\Projection;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionItem;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionMilestone;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionNode;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainNode;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;
use MeOwVERsE\TowerPhp\Domain\Visibility\VisibilityEvaluator;
use MeOwVERsE\TowerPhp\Domain\Visibility\VisibilityRule;
use MeOwVERsE\TowerPhp\Domain\Visibility\VisibilitySubject;

/**
 * The building of the projection of a target (spec 9.1, spec 9.3, domain design 5).
 *
 * The projection is a read only view cut out of the ledger. It is built on the same reading face
 * of the tower as the full view, so that there is no path from the raw entries to the
 * unauthenticated front (spec 9.1).
 *
 * The unauthenticated projection is cut by the visibility rules:
 *
 * - the default is private, so nothing is published until a rule says so,
 * - the rules are evaluated by specificity: an individual ticket beats a label, a label beats a
 *   milestone, a milestone beats a domain, and the default of the repository beats nothing,
 * - on a conflict for the same target, private wins.
 *
 * The authenticated projection holds everything. The difference between the two projections is
 * the visibility cut and nothing else: they are built by the same code, so a private item cannot
 * leak into the unauthenticated view by a mistake in one of the two paths.
 */
final class ProjectionService
{
    /**
     * Builds the projection of a target.
     *
     * @param ILedgerRepository $repository The repository the target is in.
     * @param FrontTarget $target The target the projection is built for.
     * @param bool $complete Whether the projection is the full view. It is false for the
     *                        unauthenticated projection, which is cut by the visibility rules.
     */
    public function project(ILedgerRepository $repository, FrontTarget $target, bool $complete): Projection
    {
        $tree = $repository->domainTree();
        $rules = $repository->visibilityRules();

        $nodes = $this->nodes($repository, $tree, $target, $rules, $complete);
        $milestones = $this->milestones($repository, $tree, $target, $rules, $complete);
        $items = $this->items($repository, $tree, $target, $rules, $complete);

        return new Projection($target, $nodes, $milestones, $items, $complete);
    }

    /**
     * The nodes of the domain tree below the target.
     *
     * A node that was delegated to another repository keeps a mount reference. The front shows the
     * reference and nothing else: following the mount into an integrated view is the work of
     * TOWER-M2 (the scope item 4 of the instruction).
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $complete Whether the projection is the full view.
     *
     * @return ProjectionNode[]
     */
    private function nodes(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $complete,
    ): array {
        $nodes = [];
        foreach ($tree->all() as $node) {
            if (!$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $visible = $complete || $this->isPublished($rules, $tree, $node->domainId, null, null);
            if (!$complete && !$visible) {
                // A node that the rules do not publish is not part of the unauthenticated view.
                continue;
            }
            $nodes[] = new ProjectionNode(
                $node->domainId,
                $node->slug,
                $node->displayName,
                $node->parentDomainId,
                $this->pathOf($tree, $node),
                $node->state,
                $this->mountRepositoryOf($node),
                $visible,
            );
        }
        return $nodes;
    }

    /**
     * The milestones below the target.
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $complete Whether the projection is the full view.
     *
     * @return ProjectionMilestone[]
     */
    private function milestones(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $complete,
    ): array {
        $milestones = [];
        foreach ($repository->milestones() as $entry) {
            $domainId = $entry->declaredDomainId();
            if ($domainId === null) {
                continue;
            }
            $node = $tree->find($domainId);
            if ($node === null || !$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $slug = $entry->declaredSlug() ?? '';
            if ($slug === '') {
                continue;
            }
            // The target may be a milestone: only that milestone itself is part of the view.
            if ($target->isMilestone()) {
                if ($slug !== $target->milestoneSlug || $domainId !== $target->domainId) {
                    continue;
                }
            }
            $visible = $complete || $this->isPublished($rules, $tree, $domainId, null, $slug);
            if (!$complete && !$visible) {
                continue;
            }
            $milestones[] = new ProjectionMilestone(
                $slug,
                $this->displayNameOf($entry, $slug),
                $domainId,
                $this->pathOf($tree, $node) . '/' . $slug,
                $this->titleOf($entry),
                $visible,
            );
        }
        return $milestones;
    }

    /**
     * The items of the work below the target.
     *
     * Only the kinds the front shows are cut into items. The kinds that carry the process of the
     * work are not shown, because they are the raw material of the audit trail and the front
     * shows the state of the work, not the trail.
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $complete Whether the projection is the full view.
     *
     * @return ProjectionItem[]
     */
    private function items(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $complete,
    ): array {
        $items = [];
        foreach ($repository->tickets() as $entry) {
            $domainId = $entry->declaredDomainId() ?? $repository->domainOfTicket((string) $entry->ticketId);
            $node = $domainId === null ? null : $tree->find($domainId);
            if ($node !== null && !$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $ticketId = $entry->ticketId;
            $milestoneSlug = $ticketId === null ? null : $repository->milestoneOfTicket($ticketId);
            $labels = $ticketId === null ? [] : $repository->labelsOfTicket($ticketId);
            $state = $ticketId === null ? '' : $repository->stateOfTicket($ticketId);

            if (!$complete && !$this->isPublished($rules, $tree, $domainId, $labels, $milestoneSlug, $ticketId)) {
                continue;
            }
            // The target may be a milestone: only the tickets of that milestone are part of it.
            if ($target->isMilestone() && $milestoneSlug !== $target->milestoneSlug) {
                continue;
            }

            $items[] = new ProjectionItem(
                $entry->id,
                $entry->kind,
                $this->titleOf($entry),
                $ticketId,
                $domainId,
                $node === null ? null : $this->pathOf($tree, $node),
                $milestoneSlug,
                $entry->createdAt,
                (int) $entry->watermark,
                $state,
                $labels,
            );
        }
        return $items;
    }

    /**
     * Whether the node is at or below the target.
     *
     * The repository top holds every node. A domain holds itself and its subtree. A milestone
     * holds the node of its domain, and the items of the milestone are cut by the item loop.
     */
    private function isBelowTarget(DomainTree $tree, DomainNode $node, FrontTarget $target): bool
    {
        if ($target->isRepository()) {
            return true;
        }
        if ($target->domainId === null) {
            return false;
        }
        if ($node->domainId === $target->domainId) {
            return true;
        }
        return $tree->isAncestorOf($target->domainId, $node->domainId);
    }

    /**
     * Whether the subject is published by the rules.
     *
     * The evaluation order is by specificity, and the first level that matches wins. On a
     * conflict inside the winning level, private wins (spec 9.3).
     *
     * @param VisibilityRule[] $rules The visibility rules.
     * @param DomainTree $tree The domain tree.
     * @param string|null $domainId The domain of the subject.
     * @param array<int, string>|null $labels The labels of the subject.
     * @param string|null $milestone The milestone of the subject.
     * @param string|null $ticketId The ticket of the subject.
     */
    private function isPublished(
        array $rules,
        DomainTree $tree,
        ?string $domainId,
        ?array $labels = null,
        ?string $milestone = null,
        ?string $ticketId = null,
    ): bool {
        // The subject of the evaluation is the ticket when the item belongs to one, and the
        // domain otherwise. The context carries the domain, the label and the milestone of the
        // item, so that the evaluator can walk the specificity ladder (spec 9.3).
        $evaluator = new VisibilityEvaluator(
            $ticketId === null ? VisibilitySubject::TYPE_DOMAIN : VisibilitySubject::TYPE_TICKET,
            $ticketId ?? ($domainId ?? ''),
            $domainId,
            $labels === null || $labels === [] ? null : $labels[0],
            $milestone,
        );
        $outcome = $evaluator->evaluate($rules, $tree);
        return $outcome['visible'];
    }

    /**
     * The slug path of a node, from the root down.
     */
    private function pathOf(DomainTree $tree, DomainNode $node): string
    {
        $segments = [];
        $current = $node;
        while ($current !== null && $current->slug !== '') {
            array_unshift($segments, $current->slug);
            $parentId = $current->parentDomainId;
            $current = $parentId === null ? null : $tree->find($parentId);
        }
        return implode('/', $segments);
    }

    /**
     * The repository a domain was delegated to, or null when it was not delegated.
     */
    private function mountRepositoryOf(DomainNode $node): ?string
    {
        if (!$node->isMounted()) {
            return null;
        }
        // The authority of a delegated domain is the repository that holds it now. The reference
        // to the destination of the transfer is the authority, because the authority moves
        // together with the delegation (domain design 5 and 7.1).
        return $node->authorityRepository;
    }

    /**
     * The name the front shows for an entry.
     */
    private function displayNameOf(Entry $entry, string $fallback): string
    {
        $value = $entry->payload['display_name'] ?? null;
        return is_string($value) && $value !== '' ? $value : $fallback;
    }

    /**
     * The title of an entry, or an empty string when it carries none.
     */
    private function titleOf(Entry $entry): string
    {
        $value = $entry->payload['title'] ?? null;
        return is_string($value) ? $value : '';
    }
}
