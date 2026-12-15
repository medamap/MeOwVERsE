<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Front\FrontTarget;
use MeOwVERsE\TowerPhp\Domain\Front\Projection;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionHistoryEntry;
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
 *
 * A path that addresses a node the rules do not publish is answered with a 404 and not with a
 * 403: the front must not tell that the node exists (the URI grammar of the boss, 2026-12-15).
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
     *
     * @return Projection|null The projection, or null when the target addresses nothing.
     */
    public function project(
        ILedgerRepository $repository,
        FrontTarget $target,
        bool $complete,
    ): ?Projection {
        $tree = $repository->domainTree();
        $rules = $repository->visibilityRules();

        if ($target->isTicket()) {
            return $this->ticketProjection($repository, $tree, $target, $rules, $complete);
        }

        $nodes = $this->nodes($repository, $tree, $target, $rules, $complete);
        $milestones = $this->milestones($repository, $tree, $target, $rules, $complete);
        $items = $this->items($repository, $tree, $target, $rules, $complete);

        // A target that addresses a node the rules do not publish is a path that addresses
        // nothing in the unauthenticated view. The answer is a 404 and not a 403, so that the
        // front never tells that the node exists.
        //
        // The rule applies to the targets a path addressed with a sigil. The bare routes keep
        // the behaviour the conformance suite locks: the view of a domain that is not published
        // answers with the published part of the subtree below it.
        if (!$complete && $target->addressed && !$this->targetIsPublished($rules, $tree, $target)) {
            return null;
        }

        return new Projection($target, $nodes, $milestones, $items, $complete);
    }

    /**
     * Answers whether the visibility rules cut anything out of a target.
     *
     * The question is asked of the unauthenticated visitor of a fully published repository: the
     * rules publish everything there, so the view is the complete view, and the front may say so
     * without a credential. When the rules cut anything out, the view stays the public one.
     *
     * The question is answered by comparing the two projections of the same target: the one the
     * rules cut and the whole one. When they hold the same items, the same milestones and the
     * same nodes, the rules cut nothing out of the target.
     *
     * The domain of the target itself is not compared. The domain of the target is the place the
     * target lives in, not a member of it: at the top of the repository it is the repository
     * itself, and a repository is not published or hidden by the rules of its own domains.
     *
     * @param ILedgerRepository $repository The repository the target is in.
     * @param FrontTarget $target The target the question is asked of.
     *
     * @return bool Whether the rules cut nothing out of the target.
     */
    public function cutsNothing(ILedgerRepository $repository, FrontTarget $target): bool
    {
        $public = $this->project($repository, $target, false);
        if ($public === null) {
            // The target addresses nothing in the public view at all. It is not a complete view.
            return false;
        }

        $whole = $this->project($repository, $target, true);
        if ($whole === null) {
            return false;
        }

        return $this->sameMembers($public->items, $whole->items)
            && $this->sameMembers($public->milestones, $whole->milestones)
            && $this->sameMembers(
                $this->membersBelowTheTarget($public->nodes, $target),
                $this->membersBelowTheTarget($whole->nodes, $target),
            );
    }

    /**
     * The nodes of a projection that are members of the target.
     *
     * The domain of the target itself is the place the target lives in, and not a member of it.
     * At the top of a repository that domain is the root of the tree, and a repository is not
     * published or hidden by the rules of its own domains.
     *
     * @param array<int, ProjectionNode> $nodes The nodes of the projection.
     * @param FrontTarget $target The target.
     *
     * @return array<int, ProjectionNode>
     */
    private function membersBelowTheTarget(array $nodes, FrontTarget $target): array
    {
        $members = [];
        foreach ($nodes as $node) {
            if ($target->domainId !== null && $node->domainId === $target->domainId) {
                continue;
            }
            if ($target->domainId === null && $node->parentDomainId === null) {
                // The root of the tree is the repository itself at the top of the repository.
                continue;
            }
            $members[] = $node;
        }
        return $members;
    }

    /**
     * Whether two lists of the members of a projection hold the same members.
     *
     * The members are compared by their identity, not by their whole form: the visibility flag of
     * a member is the very thing the comparison is about.
     *
     * @param array<int, mixed> $left The members of the first projection.
     * @param array<int, mixed> $right The members of the second projection.
     */
    private function sameMembers(array $left, array $right): bool
    {
        if (count($left) !== count($right)) {
            return false;
        }

        $identitiesOfRight = [];
        foreach ($right as $member) {
            $identitiesOfRight[$this->identityOf($member)] = true;
        }

        foreach ($left as $member) {
            if (!isset($identitiesOfRight[$this->identityOf($member)])) {
                return false;
            }
        }

        return true;
    }

    /**
     * The identity of a member of a projection.
     *
     * @param mixed $member The member of the projection.
     */
    private function identityOf(mixed $member): string
    {
        if ($member instanceof ProjectionItem) {
            return 'item:' . $member->id;
        }
        if ($member instanceof ProjectionMilestone) {
            return 'milestone:' . $member->path . ':' . $member->slug;
        }
        if ($member instanceof ProjectionNode) {
            return 'node:' . $member->domainId;
        }
        return 'unknown';
    }

    /**
     * The projection of a ticket.
     *
     * The page of a ticket shows the ticket itself, the milestone it belongs to and the domain it
     * belongs to, and the history of the ticket: every ticket entry of the ledger that belongs to
     * it, newest first.
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $complete Whether the projection is the full view.
     */
    private function ticketProjection(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $complete,
    ): ?Projection {
        $ticketId = $target->ticketId;
        if ($ticketId === null) {
            return null;
        }

        // The ticket the path named must exist. The resolver has already made sure that exactly
        // one ticket answers the number, but the ledger is the authority and it may have moved on.
        $entry = $repository->ticketEntryOf($ticketId);
        if ($entry === null) {
            return null;
        }

        $domainId = $entry->declaredDomainId() ?? $repository->domainOfTicket($ticketId);
        $milestoneSlug = $repository->milestoneOfTicket($ticketId);
        $labels = $repository->labelsOfTicket($ticketId);
        $state = $repository->stateOfTicket($ticketId);

        // The combination checks of the URI grammar: the milestone of the ticket must be the one
        // the path addressed, and the domain of the ticket must live under the chain the path
        // addressed. A path that names both and contradicts itself addresses nothing.
        if ($target->milestoneSlug !== null && $milestoneSlug !== $target->milestoneSlug) {
            return null;
        }
        if ($target->domainId !== null && $domainId !== null) {
            if (!$tree->isWithinSubtree($domainId, $target->domainId)) {
                return null;
            }
        }

        // The ticket is published or it is not. A ticket that the rules do not publish is a path
        // that addresses nothing in the unauthenticated view.
        if (!$complete && !$this->isPublished($rules, $tree, $domainId, $labels, $milestoneSlug, $ticketId)) {
            return null;
        }

        $node = $domainId === null ? null : $tree->find($domainId);
        $items = [
            new ProjectionItem(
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
            ),
        ];

        $milestones = [];
        if ($milestoneSlug !== null && $node !== null) {
            $milestone = $repository->milestoneOf($domainId ?? '', $milestoneSlug);
            if ($milestone !== null) {
                $milestones[] = new ProjectionMilestone(
                    $milestoneSlug,
                    $this->displayNameOf($milestone, $milestoneSlug),
                    $domainId ?? '',
                    $this->pathOf($tree, $node) . '/' . $milestoneSlug,
                    $this->titleOf($milestone),
                    $complete,
                );
            }
        }

        $nodes = [];
        if ($node !== null) {
            // The context of the domain of the ticket: the domain itself and the chain above it.
            foreach ($tree->all() as $candidate) {
                if (!$this->isOnTheChainOf($tree, $candidate, $node)) {
                    continue;
                }
                $nodes[] = new ProjectionNode(
                    $candidate->domainId,
                    $candidate->slug,
                    $candidate->displayName,
                    $candidate->parentDomainId,
                    $this->pathOf($tree, $candidate),
                    $candidate->state,
                    $this->mountRepositoryOf($candidate),
                    $complete,
                );
            }
        }

        return new Projection(
            $target,
            $nodes,
            $milestones,
            $items,
            $complete,
            $this->history($repository, $ticketId),
        );
    }

    /**
     * The history of a ticket: every ticket entry of the ledger that belongs to it, newest first.
     *
     * Only the entries of the kind ticket take part. The other kinds of the trail (the reports,
     * the claims and the verdicts) are the raw material of the audit and the front does not show
     * them here.
     *
     * @param ILedgerRepository $repository The repository.
     * @param string $ticketId The identity of the ticket.
     *
     * @return ProjectionHistoryEntry[]
     */
    private function history(ILedgerRepository $repository, string $ticketId): array
    {
        $entries = [];
        foreach ($repository->entriesOfTicket($ticketId) as $entry) {
            if ($entry->kind !== EntryKind::TICKET) {
                continue;
            }
            $entries[] = new ProjectionHistoryEntry(
                $entry->id,
                $this->statusOf($entry),
                $entry->actorId,
                $entry->createdAt,
                (int) $entry->watermark,
            );
        }
        // The newest entry comes first.
        usort(
            $entries,
            static fn (ProjectionHistoryEntry $left, ProjectionHistoryEntry $right): int
                => $right->watermark <=> $left->watermark,
        );
        return $entries;
    }

    /**
     * Whether the domain is on the chain that leads to the node, the node included.
     */
    private function isOnTheChainOf(DomainTree $tree, DomainNode $candidate, DomainNode $node): bool
    {
        if ($candidate->domainId === $node->domainId) {
            return true;
        }
        return $tree->isAncestorOf($candidate->domainId, $node->domainId);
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
     * Whether the node the target addresses is published by the rules.
     *
     * A repository addresses the whole tree, so it is published whenever the tree holds something
     * at all. A domain and a milestone are published when the rules publish them.
     *
     * @param VisibilityRule[] $rules The visibility rules.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     */
    private function targetIsPublished(array $rules, DomainTree $tree, FrontTarget $target): bool
    {
        if ($target->isRepository()) {
            return true;
        }
        if ($target->domainId === null) {
            return false;
        }
        if ($target->isMilestone()) {
            return $this->isPublished($rules, $tree, $target->domainId, null, $target->milestoneSlug);
        }
        return $this->isPublished($rules, $tree, $target->domainId, null, null);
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

    /**
     * The status an entry carries, or an empty string when it carries none.
     */
    private function statusOf(Entry $entry): string
    {
        $value = $entry->payload['status'] ?? $entry->payload['state'] ?? null;
        return is_string($value) ? $value : '';
    }
}
