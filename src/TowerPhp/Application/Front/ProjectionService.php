<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Front\FrontTarget;
use MeOwVERsE\TowerPhp\Domain\Front\Projection;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionBadge;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionHistoryEntry;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionItem;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionMilestone;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionNode;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Repositories\LedgerIdentity;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainNode;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;
use MeOwVERsE\TowerPhp\Domain\Visibility\DisclosureLevel;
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
 * The projection is cut by the visibility rules and by the disclosure levels (the boss ruling of
 * 2026-12-15):
 *
 * - the default is private, so nothing is published until a rule says so,
 * - the rules are evaluated by specificity: an individual ticket beats a label, a label beats a
 *   milestone, a milestone beats a domain, and the default of the repository beats nothing,
 * - several rules for the same subject are a setting change, not a conflict: the newest
 *   rule wins — the one with the highest watermark, latest in ledger order (spec 9.3, the boss
 *   ruling of 2026-12-16),
 * - the level of a node decides what the front may show of it: the vitals only at `full_closed`,
 *   the rates at `progress_open`, the lists at `summary_open`, and the instruction and the note
 *   at `full_open`,
 * - an anonymous viewer never sees more than `summary_open`, whatever the level says.
 *
 * The projection counts identities, not entries (TOWER-7-DISCLOSURE-4). The ledger is append
 * only: publishing a ticket or a milestone again adds another entry, and the publish contract is
 * "the newest entry is the current state; re-publishing updates in place". So a ticket appears
 * exactly once, by its ticket id, and a milestone appears exactly once, by its domain id and its
 * slug. Every field of a collapsed identity is taken from the newest entry that carries it: the
 * semantics of `stateOfTicket()`, applied uniformly. An entry that omits a field does not erase
 * it.
 *
 * The private level is the cut of the visibility, and it is applied to the viewers who may not
 * see the node: the anonymous viewer. The authenticated viewer is the full view (spec 9.1), and it
 * holds every node of the repository. A node the rules keep private is held by the full view at
 * the summary level, exactly as the full view held it before the levels existed.
 *
 * A path that addresses a node the rules do not publish is answered with a 404 and not with a
 * 403: the front must not tell that the node exists (the URI grammar of the boss, 2026-12-15).
 *
 * The badges of a ticket are carried only for an authenticated viewer (TOWER-M2 design 6.3). The
 * projection service asks the badge service for them, and it leaves the key out of the wire form
 * entirely for the anonymous viewer: the key is never an empty array.
 */
final class ProjectionService
{
    /**
     * @param TicketBadgeService $badges The service of the badges of the tickets.
     */
    public function __construct(private readonly TicketBadgeService $badges)
    {
    }

    /**
     * Builds the projection of a target.
     *
     * @param ILedgerRepository $repository The repository the target is in.
     * @param FrontTarget $target The target the projection is built for.
     * @param bool $authenticated Whether the viewer is authenticated. An authenticated viewer sees
     *                           every node at its own level, up to the cap of its stage; an
     *                           anonymous viewer never sees more than `full_closed`.
     * @param string|null $stage The stage of the account of the viewer
     *                           (TOWER-11-DISCLOSURE-STAGES). It is `'1'`, `'2'` or `'3'`, and
     *                           null is the stage 1. The stage is the cap of the viewer: the more
     *                           closed side of the rule and of the stage wins.
     *
     * @return Projection|null The projection, or null when the target addresses nothing.
     */
    public function project(
        ILedgerRepository $repository,
        FrontTarget $target,
        bool $authenticated,
        ?string $stage = null,
    ): ?Projection {
        $tree = $repository->domainTree();
        $rules = $repository->visibilityRules();

        if ($target->isTicket()) {
            return $this->ticketProjection($repository, $tree, $target, $rules, $authenticated, $stage);
        }

        // A milestone that is deleted is hidden from the front: its page answers a 404, exactly
        // as the page of a node the rules do not publish answers one (TOWER-9-REPUBLISH design
        // 9.3, D-9). The deletion is a system of its own, so the rule holds for the
        // authenticated viewer too: the deletion hides the existence of the milestone, and not
        // only the reading of it.
        if ($target->isMilestone() && $this->isMilestoneDeleted($repository, $target->domainId, $target->milestoneSlug)) {
            return null;
        }

        // A milestone below `summary_open` has no page: the page of a milestone carries the list
        // of its tickets and its note, and the viewers whose cap is below the lists reach neither.
        // The front must not tell that the milestone exists (TOWER-11-DISCLOSURE-STAGES design
        // 4.1).
        if ($target->isMilestone() && $target->domainId !== null && $target->milestoneSlug !== null) {
            $milestoneRaw = $this->levelOfMilestone($rules, $tree, $target->domainId, $target->milestoneSlug);
            $milestoneLevel = $this->effectiveLevel($milestoneRaw, $authenticated, $stage);
            if (!$milestoneLevel->showsLists()) {
                return null;
            }
            if ($milestoneRaw->isHidden() && $this->capOfStage($stage) !== null) {
                // `private` is the cut of the visibility, and no stage exceeds it: the node does
                // not appear at all (design 4.4). The administrators are outside the stages and
                // see the whole repository, so the private node answers them the full view.
                return null;
            }
        }

        $nodes = $this->nodes($repository, $tree, $target, $rules, $authenticated, $stage);
        $milestones = $this->milestones($repository, $tree, $target, $rules, $authenticated, $stage);
        $items = $this->items($repository, $tree, $target, $rules, $authenticated, $stage);

        // A target that addresses a node the rules do not publish is a path that addresses
        // nothing in the unauthenticated view. The answer is a 404 and not a 403, so that the
        // front never tells that the node exists.
        //
        // The rule applies to the targets a path addressed with a sigil. The bare routes keep
        // the behaviour the conformance suite locks: the view of a domain that is not published
        // answers with the published part of the subtree below it.
        if (!$authenticated && $target->addressed && !$this->targetIsPublished($rules, $tree, $target)) {
            return null;
        }

        $level = $this->levelOfTarget($tree, $rules, $target, $authenticated, $stage);

        // The items whose current milestone binding is null are carried beside the lists of the
        // root of the repository and of the root domain only: they belong to no milestone, so
        // there is no milestone list that could hold them (TOWER-8-UNASSIGNED).
        $unassigned = $this->unassigned($repository, $tree, $target, $rules, $authenticated, $level, $stage);

        return new Projection(
            $target,
            $nodes,
            $milestones,
            $items,
            $this->isComplete($repository, $tree, $target, $rules, $authenticated, $stage),
            [],
            $level,
            $this->totals($repository, $tree, $target, $rules, $authenticated, $level),
            $unassigned,
        );
    }

    /**
     * Answers whether the rules cut anything out of a target for the viewer.
     *
     * The question is asked of the unauthenticated visitor of a fully published repository: the
     * rules publish everything there, so the view is the complete view, and the front may say so
     * without a credential. When the rules cut anything out, the view stays the public one.
     *
     * The cutting is of two kinds: the nodes the rules keep private are cut away, and the levels
     * cut the fields of the nodes they cover (the boss ruling of 2026-12-15).
     *
     * @param ILedgerRepository $repository The repository the target is in.
     * @param FrontTarget $target The target the question is asked of.
     * @param bool $authenticated Whether the viewer is authenticated.
     *
     * @return bool Whether the rules cut nothing out of the target.
     */
    public function cutsNothing(
        ILedgerRepository $repository,
        FrontTarget $target,
        bool $authenticated = false,
    ): bool {
        return $this->isComplete($repository, $repository->domainTree(), $target, $repository->visibilityRules(), $authenticated);
    }

    /**
     * Whether the view of the viewer holds everything the repository holds.
     *
     * A view is complete when nothing is withheld from the viewer:
     *
     * - a node the rules keep private is withheld from the viewers who may not see it,
     * - a node whose level is below `summary_open` is withheld as a node: it contributes its
     *   counts to the aggregates of its subtree and nothing else,
     * - a node whose level is `full_open` is withheld of its full text from the anonymous
     *   viewer.
     *
     * The private nodes are not withheld from the authenticated viewer: the full view holds every
     * node of the repository (spec 9.1).
     *
     * The question is asked of the whole subtree of the target, and not only of the members the
     * projection holds: a node that was cut away altogether is withheld too.
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param string|null $stage The stage of the account of the viewer.
     */
    private function isComplete(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $authenticated,
        ?string $stage = null,
    ): bool {
        foreach ($tree->all() as $node) {
            if (!$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            if ($this->isTheRootOfTheTarget($node, $target)) {
                // The domain of the target itself is the place the target lives in, and not a
                // member of it. At the top of the repository that domain is the root of the tree,
                // and a repository is not published or hidden by the rules of its own domains.
                continue;
            }
            $raw = $this->levelOfDomain($rules, $tree, $node->domainId);
            if ($this->isWithheld($raw, $this->effectiveLevel($raw, $authenticated, $stage), $authenticated)) {
                return false;
            }
        }

        foreach ($repository->milestoneIdentities() as $milestone) {
            $domainId = $milestone->domainId;
            if ($domainId === null) {
                continue;
            }
            $node = $tree->find($domainId);
            if ($node === null || !$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $slug = $milestone->slug ?? '';
            if ($slug === '') {
                continue;
            }
            if ($target->isMilestone() && $slug !== $target->milestoneSlug) {
                continue;
            }
            $raw = $this->levelOfMilestone($rules, $tree, $domainId, $slug);
            if ($this->isWithheld($raw, $this->effectiveLevel($raw, $authenticated, $stage), $authenticated)) {
                return false;
            }
        }

        foreach ($repository->ticketIdentities() as $ticket) {
            $ticketId = $ticket->ticketId;
            $domainId = $ticket->domainId ?? ($ticketId === null ? null : $repository->domainOfTicket($ticketId));
            $node = $domainId === null ? null : $tree->find($domainId);
            if ($node !== null && !$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $milestoneSlug = $ticketId === null ? null : $repository->milestoneOfTicket($ticketId);
            if ($target->isMilestone() && $milestoneSlug !== $target->milestoneSlug) {
                continue;
            }
            $labels = $ticketId === null ? [] : $repository->labelsOfTicket($ticketId);
            $raw = $this->levelOfTicket($rules, $tree, $domainId, $labels, $milestoneSlug, $ticketId);
            if ($this->isWithheld($raw, $this->effectiveLevel($raw, $authenticated, $stage), $authenticated)) {
                return false;
            }
        }

        return true;
    }

    /**
     * Whether a node is withheld from the viewer in part or in whole.
     *
     * @param DisclosureLevel $raw The level the rules declare for the node.
     * @param DisclosureLevel $effective The level of the node, as the viewer sees it.
     * @param bool $authenticated Whether the viewer is authenticated.
     */
    private function isWithheld(
        DisclosureLevel $raw,
        DisclosureLevel $effective,
        bool $authenticated,
    ): bool {
        if ($effective->isHidden()) {
            // The private nodes are withheld from the viewers who may not see them. The full
            // view of the authenticated viewer holds them.
            return !$authenticated;
        }
        if (!$effective->showsLists()) {
            // The node is counted in the aggregates and not listed.
            return true;
        }
        if (!$authenticated && $raw->showsFullText()) {
            // The full text is withheld from the anonymous viewer. The level the rules declare
            // is the one that matters here: the cap of the anonymous viewer hides the full text
            // of a node whose level is `full_open`.
            return true;
        }
        return false;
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
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param string|null $stage The stage of the account of the viewer.
     */
    private function ticketProjection(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $authenticated,
        ?string $stage = null,
    ): ?Projection {
        $ticketId = $target->ticketId;
        if ($ticketId === null) {
            return null;
        }

        // The ticket the path named must exist. The resolver has already made sure that exactly
        // one ticket answers the number, but the ledger is the authority and it may have moved on.
        //
        // The page is built from the merged view of the ticket, not from one of its entries: the
        // ledger is append only, so a ticket that was published again holds several entries, and
        // the page shows the ticket once, with the fields of the newest entry that carries them
        // (TOWER-7-DISCLOSURE-4).
        $identity = $repository->ticketIdentity($ticketId);
        if ($identity === null) {
            return null;
        }

        $domainId = $identity->domainId ?? $repository->domainOfTicket($ticketId);
        $milestoneSlug = $repository->milestoneOfTicket($ticketId);
        $labels = $repository->labelsOfTicket($ticketId);
        $state = $repository->stateOfTicket($ticketId);
        // The instruction is a carried field: the ledger resolves it with the semantics of the
        // state, the newest entry that carries one wins. The entry that registered the ticket
        // carries the identity of the page, not the instruction of a ticket that was published
        // again.
        $instruction = $repository->instructionOfTicket($ticketId);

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

        // The ROOT address of a ticket (`/{repository}.mewmew/!{number}`) names a ticket whose
        // current milestone binding is null. A ticket that carries a milestone is addressed by the
        // milestone form, so the root address of it answers a 404 (TOWER-8-UNASSIGNED).
        //
        // The resolver has already made sure that only such a ticket answers the path, but the
        // ledger is the authority and it may have moved on: the binding is read again here.
        if ($target->rootTicket && $milestoneSlug !== null) {
            return null;
        }

        // A milestone that is deleted hides the tickets below it, and the page of such a ticket
        // answers a 404: the tower does not tell that the ticket exists (TOWER-9-REPUBLISH
        // design 9.3, D-9). The deletion is a system of its own, so the rule holds for the
        // authenticated viewer too.
        if ($this->isBoundToDeletedMilestone(
            $repository,
            $this->deletedMilestones($repository),
            $domainId,
            $milestoneSlug,
        )) {
            return null;
        }

        $raw = $this->levelOfTicket($rules, $tree, $domainId, $labels, $milestoneSlug, $ticketId);
        $level = $this->effectiveLevel($raw, $authenticated, $stage);

        // A ticket below `summary_open` has no page: it contributes its counts to the aggregates
        // of its subtree and nothing else. A path that addresses it directly answers a 404, so
        // that the front does not show a ticket the viewer may not read.
        if (!$level->showsLists()) {
            return null;
        }
        if ($raw->isHidden() && $this->capOfStage($stage) !== null) {
            // `private` is the cut of the visibility, and no stage exceeds it: the node does not
            // appear at all (TOWER-11-DISCLOSURE-STAGES design 4.4). The administrators are
            // outside the stages and see the whole repository, so the private node answers them
            // the full view.
            return null;
        }

        $node = $domainId === null ? null : $tree->find($domainId);

        // The badges of the ticket (TOWER-M2 design 6.3). They are carried only for an
        // authenticated viewer: a badge is a face, and the existence of a report or of a verdict
        // is evidence of the state transition of the ticket. The anonymous viewer gets no key at
        // all, and not an empty array.
        $badges = $authenticated
            ? $this->badges->badgesOfIdentity($repository, $identity, $target->repository)
            : [];

        $items = [
            new ProjectionItem(
                $identity->id(),
                $identity->kind(),
                $identity->textOf('title') ?? '',
                $ticketId,
                $domainId,
                $node === null ? null : $this->pathOf($tree, $node),
                $milestoneSlug,
                $identity->createdAt(),
                $identity->watermark(),
                $state,
                $labels,
                $level,
                $this->instructionOf($instruction, $level, $authenticated),
                $badges === [] ? null : $badges,
            ),
        ];

        $milestones = [];
        if ($milestoneSlug !== null && $node !== null) {
            $milestone = $repository->milestoneIdentity($domainId ?? '', $milestoneSlug);
            if ($milestone !== null) {
                $milestoneLevel = $this->effectiveLevel(
                    $this->levelOfMilestone($rules, $tree, $domainId ?? '', $milestoneSlug),
                    $authenticated,
                    $stage,
                );
                $milestones[] = new ProjectionMilestone(
                    $milestoneSlug,
                    $milestone->textOf('display_name') ?? $milestoneSlug,
                    $domainId ?? '',
                    $this->pathOf($tree, $node) . '/' . $milestoneSlug,
                    $milestone->textOf('title'),
                    !$milestoneLevel->isHidden(),
                    $milestoneLevel,
                    // The note belongs to the page of the milestone itself. The milestone of the
                    // context of a ticket carries no note.
                    null,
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
                $candidateLevel = $this->effectiveLevel(
                    $this->levelOfDomain($rules, $tree, $candidate->domainId),
                    $authenticated,
                    $stage,
                );
                $nodes[] = new ProjectionNode(
                    $candidate->domainId,
                    $candidate->slug,
                    $candidate->displayName,
                    $candidate->parentDomainId,
                    $this->pathOf($tree, $candidate),
                    $candidate->state,
                    $this->mountRepositoryOf($candidate),
                    !$candidateLevel->isHidden(),
                    $candidateLevel,
                );
            }
        }

        return new Projection(
            $target,
            $nodes,
            $milestones,
            $items,
            $this->isTicketComplete($repository, $tree, $target, $rules, $authenticated, $level, $stage),
            $this->history($repository, $ticketId),
            $level,
            $this->totalsOfTicket($state),
            [],
            $badges,
        );
    }

    /**
     * Whether the page of a ticket holds everything the repository holds of that ticket.
     *
     * The page of a ticket is about the one ticket, and not about the subtree it lives in: the
     * completeness of the page is the completeness of the ticket itself. The milestone and the
     * domain of the ticket are the context of the page, and they are cut by their own levels.
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param DisclosureLevel $level The level of the ticket, as the viewer sees it.
     * @param string|null $stage The stage of the account of the viewer.
     */
    private function isTicketComplete(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $authenticated,
        DisclosureLevel $level,
        ?string $stage = null,
    ): bool {
        if ($this->isWithheld($level, $level, $authenticated)) {
            return false;
        }
        $ticketId = $target->ticketId;
        if ($ticketId === null) {
            return false;
        }
        $domainId = $repository->domainOfTicket($ticketId);
        $milestoneSlug = $repository->milestoneOfTicket($ticketId);
        if ($milestoneSlug !== null && $domainId !== null) {
            $raw = $this->levelOfMilestone($rules, $tree, $domainId, $milestoneSlug);
            if ($this->isWithheld($raw, $this->effectiveLevel($raw, $authenticated, $stage), $authenticated)) {
                return false;
            }
        }
        if ($domainId !== null) {
            $raw = $this->levelOfDomain($rules, $tree, $domainId);
            if ($this->isWithheld($raw, $this->effectiveLevel($raw, $authenticated, $stage), $authenticated)) {
                return false;
            }
        }
        return true;
    }

    /**
     * The aggregates of a ticket: the vitals of the one ticket.
     *
     * @param string $state The state of the ticket.
     *
     * @return array<string, mixed>
     */
    private function totalsOfTicket(string $state): array
    {
        $completed = $state === 'accepted' ? 1 : 0;
        $cancelled = $state === 'cancelled' ? 1 : 0;
        return [
            'total' => 1,
            'completed' => $completed,
            'cancelled' => $cancelled,
            // The clear rate is part of the vitals (TOWER-11-DISCLOSURE-STAGES design 4.2).
            'clear_rate' => self::clearRate(1, $completed, $cancelled),
            'by_status' => $state === '' ? [] : [$state => 1],
            'by_milestone' => [],
            'by_domain' => [],
        ];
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
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param string|null $stage The stage of the account of the viewer.
     *
     * @return ProjectionNode[]
     */
    private function nodes(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $authenticated,
        ?string $stage = null,
    ): array {
        $nodes = [];
        foreach ($tree->all() as $node) {
            if (!$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $level = $this->effectiveLevel(
                $this->levelOfDomain($rules, $tree, $node->domainId),
                $authenticated,
                $stage,
            );
            if ($level->isHidden()) {
                // A node that the rules do not publish is not part of the view of the viewers who
                // may not see it.
                continue;
            }
            if (!$level->showsNames()) {
                // The tree of the domains carries the names of the domains. The vitals name no node,
                // and the stage 2 sees the rates only, so the tree is empty for them
                // (TOWER-11-DISCLOSURE-STAGES design 4.6).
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
                true,
                $level,
            );
        }
        return $nodes;
    }

    /**
     * The milestones below the target.
     *
     * A milestone is shown once, by the pair of its domain id and its slug. The ledger is append
     * only, so a milestone that was published again holds several entries: they are collapsed
     * into one identity, and every field of the milestone is taken from the newest entry that
     * carries it (TOWER-7-DISCLOSURE-4).
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param string|null $stage The stage of the account of the viewer.
     *
     * @return ProjectionMilestone[]
     */
    private function milestones(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $authenticated,
        ?string $stage = null,
    ): array {
        $milestones = [];
        foreach ($repository->milestoneIdentities() as $identity) {
            $domainId = $identity->domainId;
            if ($domainId === null) {
                continue;
            }
            $node = $tree->find($domainId);
            if ($node === null || !$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $slug = $identity->slug ?? '';
            if ($slug === '') {
                continue;
            }
            // A milestone that is deleted has no card: it is not part of the view of anyone, the
            // authenticated viewer included (TOWER-9-REPUBLISH design 9.3).
            if ($identity->boolOf('deleted')) {
                continue;
            }
            // The target may be a milestone: only that milestone itself is part of the view.
            if ($target->isMilestone()) {
                if ($slug !== $target->milestoneSlug || $domainId !== $target->domainId) {
                    continue;
                }
            }
            $level = $this->effectiveLevel(
                $this->levelOfMilestone($rules, $tree, $domainId, $slug),
                $authenticated,
                $stage,
            );
            if ($level->isHidden()) {
                continue;
            }
            if (!$level->showsNames()) {
                // The card of a milestone carries the name of the milestone. The vitals name no node,
                // and the stage 2 sees the rates only, so the card is empty for them. The rate of
                // the milestone is carried by the aggregates instead (the `by_milestone` group)
                // (TOWER-11-DISCLOSURE-STAGES design 4.6).
                continue;
            }
            $milestones[] = new ProjectionMilestone(
                $slug,
                $identity->textOf('display_name') ?? $slug,
                $domainId,
                $this->pathOf($tree, $node) . '/' . $slug,
                $identity->textOf('title'),
                true,
                $level,
                // The note belongs to the page of the milestone itself. A list of milestones
                // carries no note, on no level. The note itself is the one of the newest entry of
                // the milestone that carries one.
                $target->isMilestone() && $slug === $target->milestoneSlug
                    ? $this->noteOf($identity, $level, $authenticated)
                    : null,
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
     * An item whose level is below `summary_open` is not listed: it contributes its counts to the
     * aggregates of the subtree and nothing else.
     *
     * A ticket is listed once, by its ticket id. The ledger is append only, so a ticket that was
     * published again holds several entries: they are collapsed into one identity, and every
     * field of the item is taken from the newest entry that carries it (TOWER-7-DISCLOSURE-4).
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param string|null $stage The stage of the account of the viewer.
     *
     * @return ProjectionItem[]
     */
    private function items(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $authenticated,
        ?string $stage = null,
    ): array {
        $deleted = $this->deletedMilestones($repository);
        $items = [];
        foreach ($repository->ticketIdentities() as $identity) {
            $ticketId = $identity->ticketId;
            $domainId = $identity->domainId
                ?? ($ticketId === null ? null : $repository->domainOfTicket($ticketId));
            $node = $domainId === null ? null : $tree->find($domainId);
            if ($node !== null && !$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $milestoneSlug = $ticketId === null ? null : $repository->milestoneOfTicket($ticketId);
            // A milestone that is deleted hides the tickets below it: a ticket never floats above
            // a milestone that is gone (TOWER-9-REPUBLISH design 9.3).
            if ($this->isBoundToDeletedMilestone($repository, $deleted, $domainId, $milestoneSlug)) {
                continue;
            }
            $labels = $ticketId === null ? [] : $repository->labelsOfTicket($ticketId);
            $state = $ticketId === null ? '' : $repository->stateOfTicket($ticketId);

            $level = $this->effectiveLevel(
                $this->levelOfTicket($rules, $tree, $domainId, $labels, $milestoneSlug, $ticketId),
                $authenticated,
                $stage,
            );
            if ($level->isHidden()) {
                // A ticket that the rules do not publish is not part of the view of the viewers
                // who may not see it.
                continue;
            }
            if (!$level->showsLists()) {
                // A ticket below `summary_open` is counted in the aggregates and not listed.
                continue;
            }
            // The target may be a milestone: only the tickets of that milestone are part of it.
            if ($target->isMilestone() && $milestoneSlug !== $target->milestoneSlug) {
                continue;
            }

            $items[] = new ProjectionItem(
                $identity->id(),
                $identity->kind(),
                $identity->textOf('title') ?? '',
                $ticketId,
                $domainId,
                $node === null ? null : $this->pathOf($tree, $node),
                $milestoneSlug,
                $identity->createdAt(),
                $identity->watermark(),
                $state,
                $labels,
                $level,
                // The instruction belongs to the page of the ticket itself. A list of tickets
                // carries no instruction, on no level.
                null,
                // The badges belong to the row of the ticket (TOWER-M2 design 6.4), and they are
                // carried only for an authenticated viewer (design 6.3).
                $this->badgesOfItem($repository, $identity, $target->repository, $authenticated),
            );
        }
        return $items;
    }

    /**
     * The items whose current milestone binding is null (TOWER-8-UNASSIGNED).
     *
     * A ticket that carries no milestone belongs to no milestone list, so it would be counted in
     * the totals and listed in no list at all. The section of the unassigned tickets holds them:
     * it is carried by the root of the repository and by the root domain, and by no other target,
     * because the milestone lists of the other targets are the lists of their own milestone.
     *
     * The section is a list, so it follows the level rules of the lists: it is present at
     * `summary_open` and above, and below that the items are counted in the aggregates and
     * listed nowhere.
     *
     * The items are the same items the lists carry: the identity, the title, the state and the
     * labels. Their `milestone` field is null, because they carry no milestone.
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param DisclosureLevel|null $level The level of the target, for the viewer.
     * @param string|null $stage The stage of the account of the viewer.
     *
     * @return ProjectionItem[]
     */
    private function unassigned(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $authenticated,
        ?DisclosureLevel $level,
        ?string $stage = null,
    ): array {
        if ($level === null || !$level->showsLists()) {
            // The section is a list: below `summary_open` it is not present at all.
            return [];
        }
        if (!$this->isRootOfTheRepository($tree, $target)) {
            // Only the root of the repository and the root domain carry the section.
            return [];
        }

        $deleted = $this->deletedMilestones($repository);
        $items = [];
        foreach ($repository->ticketIdentities() as $identity) {
            $ticketId = $identity->ticketId;
            $domainId = $identity->domainId
                ?? ($ticketId === null ? null : $repository->domainOfTicket($ticketId));
            $node = $domainId === null ? null : $tree->find($domainId);
            if ($node !== null && !$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $milestoneSlug = $ticketId === null ? null : $repository->milestoneOfTicket($ticketId);
            if ($milestoneSlug !== null) {
                // The ticket carries a milestone: it belongs to the list of that milestone.
                continue;
            }
            // A ticket that lives under a milestone that is deleted is hidden from the section
            // too, so that the section never shows a ticket that the front hides elsewhere
            // (TOWER-9-REPUBLISH design 9.3).
            if ($this->isBoundToDeletedMilestone($repository, $deleted, $domainId, $milestoneSlug)) {
                continue;
            }
            $labels = $ticketId === null ? [] : $repository->labelsOfTicket($ticketId);
            $state = $ticketId === null ? '' : $repository->stateOfTicket($ticketId);

            $itemLevel = $this->effectiveLevel(
                $this->levelOfTicket($rules, $tree, $domainId, $labels, null, $ticketId),
                $authenticated,
                $stage,
            );
            if ($itemLevel->isHidden()) {
                // A ticket that the rules do not publish is not part of the view of the viewers
                // who may not see it.
                continue;
            }
            if (!$itemLevel->showsLists()) {
                // A ticket below `summary_open` is counted in the aggregates and not listed.
                continue;
            }

            $items[] = new ProjectionItem(
                $identity->id(),
                $identity->kind(),
                $identity->textOf('title') ?? '',
                $ticketId,
                $domainId,
                $node === null ? null : $this->pathOf($tree, $node),
                null,
                $identity->createdAt(),
                $identity->watermark(),
                $state,
                $labels,
                $itemLevel,
                // The instruction belongs to the page of the ticket itself. A list of tickets
                // carries no instruction, on no level.
                null,
                // The badges belong to the row of the ticket (TOWER-M2 design 6.4), and they are
                // carried only for an authenticated viewer (design 6.3).
                $this->badgesOfItem($repository, $identity, $target->repository, $authenticated),
            );
        }
        return $items;
    }

    /**
     * The badges of one item of a list, or null when the viewer may not see them.
     *
     * The badges are carried only for an authenticated viewer (TOWER-M2 design 6.3). The anonymous
     * viewer gets no key at all, and not an empty array, so the row of the ticket of the list
     * carries no badge for it.
     *
     * @param ILedgerRepository $repository The repository.
     * @param LedgerIdentity $identity The merged view of the ticket.
     * @param string $repositoryName The name of the repository, for the address of the icons.
     * @param bool $authenticated Whether the viewer is authenticated.
     *
     * @return array<int, ProjectionBadge>|null
     */
    private function badgesOfItem(
        ILedgerRepository $repository,
        LedgerIdentity $identity,
        string $repositoryName,
        bool $authenticated,
    ): ?array {
        if (!$authenticated) {
            return null;
        }
        $badges = $this->badges->badgesOfIdentity($repository, $identity, $repositoryName);
        return $badges === [] ? null : $badges;
    }

    /**
     * Whether the target is the root of the repository or the root domain itself.
     *
     * The root of the repository is the top of the tree, and the root domain is the node the
     * whole tree hangs on. They are the two pages that carry the section of the unassigned
     * tickets: they are the pages that hold every domain of the repository.
     *
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     */
    private function isRootOfTheRepository(DomainTree $tree, FrontTarget $target): bool
    {
        if ($target->isRepository()) {
            return true;
        }
        if ($target->domainId === null) {
            return false;
        }
        $root = $tree->root();
        return $root !== null && $root->domainId === $target->domainId;
    }

    /**
     * The aggregates of the subtree of the target.
     *
     * The counts are computed over the whole subtree of the target, whatever the levels below it
     * are: a subtree whose level is `full_closed` still contributes its counts. The private
     * tickets are excluded from the aggregates of the viewers who may not see them.
     *
     * The counts follow the identities, not the entries: a ticket that was published again is
     * counted once, in its merged current state (TOWER-7-DISCLOSURE-4).
     *
     * The aggregates carry the clear rate, and they carry the breakdown only to the viewers whose
     * level shows the content of the node (TOWER-11-DISCLOSURE-STAGES design 4.2 and 4.3):
     *
     * - the vitals carry the total, the completed count, the cancelled count and the clear rate,
     *   and nothing else: the keys of the breakdown are gone and not empty,
     * - the stage 2 carries the clear rate and the rate of every milestone, and no counts by
     *   status and no counts by domain: those are content and not rates,
     * - the stage 3 and the administrators carry the whole breakdown.
     *
     * @param ILedgerRepository $repository The repository.
     * @param DomainTree $tree The domain tree.
     * @param FrontTarget $target The target.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param DisclosureLevel|null $level The level of the target, for the viewer.
     *
     * @return array<string, mixed>
     */
    private function totals(
        ILedgerRepository $repository,
        DomainTree $tree,
        FrontTarget $target,
        array $rules,
        bool $authenticated,
        ?DisclosureLevel $level = null,
    ): array {
        $total = 0;
        $completed = 0;
        $cancelled = 0;
        $byStatus = [];
        $byMilestone = [];
        $byDomain = [];
        $deleted = $this->deletedMilestones($repository);

        foreach ($repository->ticketIdentities() as $identity) {
            $ticketId = $identity->ticketId;
            $domainId = $identity->domainId
                ?? ($ticketId === null ? null : $repository->domainOfTicket((string) $ticketId));
            $node = $domainId === null ? null : $tree->find($domainId);
            if ($node !== null && !$this->isBelowTarget($tree, $node, $target)) {
                continue;
            }
            $milestoneSlug = $ticketId === null ? null : $repository->milestoneOfTicket($ticketId);
            if ($target->isMilestone() && $milestoneSlug !== $target->milestoneSlug) {
                continue;
            }
            // A milestone that is deleted hides the tickets below it, and the aggregates follow
            // the identities that are shown: the ticket of a deleted milestone is not counted,
            // and the key of that milestone leaves the `by_milestone` groups (TOWER-9-REPUBLISH
            // design 9.3).
            if ($this->isBoundToDeletedMilestone($repository, $deleted, $domainId, $milestoneSlug)) {
                continue;
            }

            $labels = $ticketId === null ? [] : $repository->labelsOfTicket($ticketId);
            $state = $ticketId === null ? '' : $repository->stateOfTicket($ticketId);

            $ticketLevel = $this->levelOfTicket($rules, $tree, $domainId, $labels, $milestoneSlug, $ticketId);
            if ($ticketLevel->isHidden() && !$authenticated) {
                // A private ticket is not counted for the viewers who may not see it. The full
                // view of the authenticated viewer holds it (spec 9.1).
                continue;
            }

            $total++;
            if ($state === 'accepted') {
                $completed++;
            }
            if ($state === 'cancelled') {
                $cancelled++;
            }
            if ($state !== '') {
                $byStatus[$state] = ($byStatus[$state] ?? 0) + 1;
            }

            if ($milestoneSlug !== null) {
                $this->countInto($byMilestone, $milestoneSlug, $state);
            }
            if ($node !== null) {
                $this->countInto($byDomain, $this->pathOf($tree, $node), $state);
            }
        }

        $totals = [
            'total' => $total,
            'completed' => $completed,
            'cancelled' => $cancelled,
            // The clear rate is part of the vitals: it is the number the reader of the public view
            // comes for (the definition of the house: the completed count divided by the total
            // count minus the cancelled count) (TOWER-11-DISCLOSURE-STAGES design 4.2).
            'clear_rate' => self::clearRate($total, $completed, $cancelled),
        ];

        // The breakdown is carried by the viewers whose level shows the content of the node. The
        // stage 2 sees the rate of every milestone (that is the reason it exists) and nothing
        // else: the counts by status and the counts by domain are content and not rates. The
        // stage 3 and the administrators see the whole breakdown.
        $seesBreakdown = $level === null || $level->showsNames();
        $seesRates = $level === null || $level->showsRates();

        if ($seesBreakdown) {
            $totals['by_status'] = $byStatus;
            $totals['by_domain'] = self::groupsOf($byDomain, $seesRates);
        }
        if ($seesBreakdown || $seesRates) {
            $totals['by_milestone'] = self::groupsOf($byMilestone, $seesRates);
        }

        return $totals;
    }

    /**
     * The clear rate of a group of tickets.
     *
     * The rate is the completed count divided by the total count minus the cancelled count (the
     * definition of the house, `docs/guide/progress-viewer.md`). The denominator of zero gives a
     * rate of zero, and no exception is thrown.
     *
     * @param int $total The number of the tickets of the group.
     * @param int $completed The number of the accepted tickets of the group.
     * @param int $cancelled The number of the cancelled tickets of the group.
     */
    private static function clearRate(int $total, int $completed, int $cancelled): float
    {
        $living = $total - $cancelled;
        if ($living <= 0) {
            return 0.0;
        }
        return $completed / $living;
    }

    /**
     * The groups of the aggregates, with the rate of every group when the viewer sees the rates.
     *
     * @param array<string, array<string, mixed>> $groups The groups of the aggregates.
     * @param bool $withRate Whether the viewer sees the rates.
     *
     * @return array<string, array<string, mixed>>
     */
    private static function groupsOf(array $groups, bool $withRate): array
    {
        $carried = [];
        foreach ($groups as $key => $group) {
            $total = (int) ($group['total'] ?? 0);
            $completed = (int) ($group['completed'] ?? 0);
            $cancelled = (int) ($group['cancelled'] ?? 0);
            $carried[$key] = [
                'total' => $total,
                'completed' => $completed,
                'cancelled' => $cancelled,
            ];
            if ($withRate) {
                $carried[$key]['clear_rate'] = self::clearRate($total, $completed, $cancelled);
            }
        }
        return $carried;
    }

    /**
     * Counts a ticket into a group of the aggregates.
     *
     * @param array<string, array<string, mixed>> $groups The groups of the aggregates.
     * @param string $key The key of the group.
     * @param string $state The state of the ticket.
     */
    private function countInto(array &$groups, string $key, string $state): void
    {
        if (!isset($groups[$key])) {
            $groups[$key] = [
                'total' => 0,
                'completed' => 0,
                'cancelled' => 0,
            ];
        }
        $groups[$key]['total']++;
        if ($state === 'accepted') {
            $groups[$key]['completed']++;
        }
        if ($state === 'cancelled') {
            $groups[$key]['cancelled']++;
        }
    }

    /**
     * The disclosure level of the target of the projection.
     *
     * The top of the repository takes the level of the root domain when the root domain is
     * published, and the most open level among the nodes it holds otherwise. A domain and a
     * milestone have their own level.
     *
     * @param DomainTree $tree The domain tree.
     * @param VisibilityRule[] $rules The visibility rules.
     * @param FrontTarget $target The target.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param string|null $stage The stage of the account of the viewer.
     */
    private function levelOfTarget(
        DomainTree $tree,
        array $rules,
        FrontTarget $target,
        bool $authenticated,
        ?string $stage = null,
    ): DisclosureLevel {
        if ($target->isDomain() && $target->domainId !== null) {
            return $this->effectiveLevel(
                $this->levelOfDomain($rules, $tree, $target->domainId),
                $authenticated,
                $stage,
            );
        }
        if ($target->isMilestone() && $target->domainId !== null && $target->milestoneSlug !== null) {
            return $this->effectiveLevel(
                $this->levelOfMilestone($rules, $tree, $target->domainId, $target->milestoneSlug),
                $authenticated,
                $stage,
            );
        }

        // The top of the repository: the level of the root domain when it is published, and the
        // most open level among the domains of the tree otherwise. The root domain holds the
        // repository itself, so its rule governs the whole page.
        //
        // The levels are read out of the tree and not out of the members of the projection: the
        // tree of the domains is empty for the viewers whose cap shows no name, and the level of
        // the page does not depend on what the page shows (TOWER-11-DISCLOSURE-STAGES design
        // 4.5).
        $root = $tree->root();
        if ($root !== null) {
            $rootLevel = $this->effectiveLevel(
                $this->levelOfDomain($rules, $tree, $root->domainId),
                $authenticated,
                $stage,
            );
            if (!$rootLevel->isHidden()) {
                return $rootLevel;
            }
        }

        $level = null;
        foreach ($tree->all() as $node) {
            $candidate = $this->effectiveLevel(
                $this->levelOfDomain($rules, $tree, $node->domainId),
                $authenticated,
                $stage,
            );
            if ($candidate->isHidden()) {
                continue;
            }
            if ($level === null || $candidate->rank() > $level->rank()) {
                $level = $candidate;
            }
        }
        return $level ?? DisclosureLevel::hidden();
    }

    /**
     * The level of a domain, as the rules declare it.
     *
     * @param VisibilityRule[] $rules The visibility rules.
     * @param DomainTree $tree The domain tree.
     * @param string $domainId The identity of the domain.
     */
    private function levelOfDomain(array $rules, DomainTree $tree, string $domainId): DisclosureLevel
    {
        $evaluator = new VisibilityEvaluator(
            VisibilitySubject::TYPE_DOMAIN,
            $domainId,
            $domainId,
        );
        return $evaluator->evaluate($rules, $tree)['level'];
    }

    /**
     * The level of a milestone, as the rules declare it.
     *
     * @param VisibilityRule[] $rules The visibility rules.
     * @param DomainTree $tree The domain tree.
     * @param string $domainId The identity of the domain of the milestone.
     * @param string $slug The slug of the milestone.
     */
    private function levelOfMilestone(
        array $rules,
        DomainTree $tree,
        string $domainId,
        string $slug,
    ): DisclosureLevel {
        $evaluator = new VisibilityEvaluator(
            VisibilitySubject::TYPE_MILESTONE,
            $slug,
            $domainId,
            null,
            $slug,
        );
        return $evaluator->evaluate($rules, $tree)['level'];
    }

    /**
     * The level of a ticket, as the rules declare it.
     *
     * @param VisibilityRule[] $rules The visibility rules.
     * @param DomainTree $tree The domain tree.
     * @param string|null $domainId The domain of the ticket.
     * @param array<int, string> $labels The labels of the ticket.
     * @param string|null $milestone The milestone of the ticket.
     * @param string|null $ticketId The identity of the ticket.
     */
    private function levelOfTicket(
        array $rules,
        DomainTree $tree,
        ?string $domainId,
        array $labels,
        ?string $milestone,
        ?string $ticketId,
    ): DisclosureLevel {
        if ($ticketId === null) {
            return $this->levelOfDomain($rules, $tree, $domainId ?? '');
        }
        $evaluator = new VisibilityEvaluator(
            VisibilitySubject::TYPE_TICKET,
            $ticketId,
            $domainId,
            $labels === [] ? null : $labels[0],
            $milestone,
        );
        return $evaluator->evaluate($rules, $tree)['level'];
    }

    /**
     * The level of a node, as the viewer sees it.
     *
     * The anonymous viewer never sees more than `full_closed`, whatever the level says. The
     * authenticated viewer sees every node at its own level, up to the cap of the stage of the
     * account, and the private nodes at the summary level: the full view holds every node of the
     * repository (spec 9.1).
     *
     * The cap of the stage is composed with the level the rules declare, and the more closed side
     * of the two wins (TOWER-11-DISCLOSURE-STAGES design 3.3): the stage 3 does not lift a rule
     * that says `full_closed`, and the stage 3 does not open a rule that says `private` either.
     *
     * The roles of the administrators are outside the stages (design 3.2): the boss and the top
     * audit see the node at its own level, whatever the stage of the account says.
     *
     * @param DisclosureLevel $level The level the rules declare.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param string|null $stage The stage of the account of the viewer.
     */
    private function effectiveLevel(
        DisclosureLevel $level,
        bool $authenticated,
        ?string $stage = null,
    ): DisclosureLevel {
        if (!$authenticated) {
            // The cap of the anonymous viewer is the vitals (MCT-0030's `full_closed`). A rule of
            // `full_open` does not lift it (TOWER-11-DISCLOSURE-STAGES design 3.3).
            return $level->cappedBy(DisclosureLevel::anonymousCap());
        }
        $cap = $this->capOfStage($stage);
        if ($level->isHidden()) {
            // The private nodes are shown to the full view of the administrator, as the summary
            // level. The full view holds every node of the repository (spec 9.1), and the
            // administrators are outside the stages, so their cap is null.
            //
            // A staged viewer is not the full view, and `private` is the cut of the visibility:
            // no stage opens a private node (TOWER-11-DISCLOSURE-STAGES design 4.4). The node
            // stays hidden, and the caller reads it as a 404.
            if ($cap === null) {
                return DisclosureLevel::of(DisclosureLevel::SUMMARY_OPEN);
            }
            return DisclosureLevel::hidden();
        }
        if ($cap === null) {
            // The stage caps nothing: the viewer is outside the stages.
            return $level;
        }
        return $level->cappedBy($cap);
    }

    /**
     * The cap of the stage of an account, or null when the stage caps nothing.
     *
     * The stage is the attribute of the front account (TOWER-11-DISCLOSURE-STAGES design 3.1).
     * The stage 1 (the default, and the account without a stage) is capped at the vitals, exactly
     * as the anonymous viewer is: the boss ruling of 2026-12-16. The stage 2 is capped at
     * `progress_open` (the rates, no lists) and the stage 3 at `full_open` (the instruction and the
     * note).
     *
     * A null stage is the stage of an administrator, which is outside the stages and caps
     * nothing. A stage the tower does not know fails closed to the stage 1.
     *
     * @param string|null $stage The stage of the account of the viewer.
     */
    private function capOfStage(?string $stage): ?DisclosureLevel
    {
        if ($stage === null) {
            // The viewer is outside the stages: the boss and the top audit see the node at its own
            // level, whatever the stage of the account says (design 3.2).
            return null;
        }
        $stage = trim($stage);
        return match ($stage) {
            '1' => DisclosureLevel::of(DisclosureLevel::FULL_CLOSED),
            '2' => DisclosureLevel::of(DisclosureLevel::PROGRESS_OPEN),
            '3' => DisclosureLevel::of(DisclosureLevel::FULL_OPEN),
            // A stage the tower does not know fails closed to the stage 1: an unknown stage shows
            // no more than the stage 1 shows.
            default => DisclosureLevel::of(DisclosureLevel::FULL_CLOSED),
        };
    }

    /**
     * Whether the node is the domain the target lives in, and not a member of it.
     *
     * The domain of the target is the place the target lives in. At the top of the repository it
     * is the root of the tree, and a repository is not published or hidden by the rules of its own
     * domains.
     *
     * @param DomainNode $node The node of the tree.
     * @param FrontTarget $target The target.
     */
    private function isTheRootOfTheTarget(DomainNode $node, FrontTarget $target): bool
    {
        if ($target->domainId !== null) {
            return $node->domainId === $target->domainId;
        }
        return $node->parentDomainId === null;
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
            return !$this->levelOfMilestone($rules, $tree, $target->domainId, $target->milestoneSlug ?? '')
                ->isHidden();
        }
        return !$this->levelOfDomain($rules, $tree, $target->domainId)->isHidden();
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
     * The instruction of a ticket, when the model allows it.
     *
     * The instruction is shown only to an authenticated viewer and only on a node whose level is
     * `full_open`. It never appears in any other projection, JSON or HTML, and it is never
     * carried beside a count of its length.
     *
     * The instruction itself is resolved by the repository, with the semantics of a carried
     * field: the newest entry of the ticket that carries one wins. The gating is here and only
     * here.
     *
     * @param string|null $instruction The instruction of the ticket, as the ledger resolves it.
     * @param DisclosureLevel $level The level of the ticket, as the viewer sees it.
     * @param bool $authenticated Whether the viewer is authenticated.
     */
    private function instructionOf(?string $instruction, DisclosureLevel $level, bool $authenticated): ?string
    {
        if (!$authenticated || !$level->showsFullText()) {
            return null;
        }
        if ($instruction === null || $instruction === '') {
            return null;
        }
        return $instruction;
    }

    /**
     * The progress note of a milestone, when the model allows it.
     *
     * The note is shown only to an authenticated viewer and only on a node whose level is
     * `full_open`. It never appears in any other projection, JSON or HTML, and it is never
     * carried beside a count of its length.
     *
     * The note is a carried field: it is the one of the newest entry of the milestone that
     * carries one, the semantics of the state applied uniformly (TOWER-7-DISCLOSURE-4).
     *
     * @param LedgerIdentity $identity The merged view of the milestone.
     * @param DisclosureLevel $level The level of the milestone, as the viewer sees it.
     * @param bool $authenticated Whether the viewer is authenticated.
     */
    private function noteOf(LedgerIdentity $identity, DisclosureLevel $level, bool $authenticated): ?string
    {
        if (!$authenticated || !$level->showsFullText()) {
            return null;
        }
        return $identity->textOf('note');
    }

    /**
     * The status an entry carries, or an empty string when it carries none.
     */
    private function statusOf(Entry $entry): string
    {
        $value = $entry->payload['status'] ?? $entry->payload['state'] ?? null;
        return is_string($value) ? $value : '';
    }

    /**
     * The map of the milestones that are deleted, keyed by their domain id and their slug.
     *
     * The mark of the deletion is the boolean `deleted` at the top of the payload of a
     * milestone. The state of the deletion is the value of the newest entry that carries the
     * mark, and the absence of the mark is the absence of the deletion (TOWER-9-REPUBLISH
     * design 9.2). The map is built once for a projection, because every surface of the
     * projection asks the same question of the same milestones.
     *
     * @param ILedgerRepository $repository The repository.
     *
     * @return array<string, bool> The deleted milestones, keyed by domain id and slug.
     */
    private function deletedMilestones(ILedgerRepository $repository): array
    {
        $deleted = [];
        foreach ($repository->milestoneIdentities() as $identity) {
            $domainId = $identity->domainId;
            if ($domainId === null) {
                continue;
            }
            $slug = $identity->slug ?? '';
            if ($slug === '') {
                continue;
            }
            if ($identity->boolOf('deleted')) {
                $deleted[$domainId . "\0" . $slug] = true;
            }
        }
        return $deleted;
    }

    /**
     * Whether a milestone is deleted.
     *
     * A milestone that the ledger does not know is not deleted: the absence of the milestone is
     * the absence of the deletion.
     *
     * @param ILedgerRepository $repository The repository.
     * @param string|null $domainId The domain the milestone is in.
     * @param string|null $slug The slug of the milestone.
     */
    private function isMilestoneDeleted(
        ILedgerRepository $repository,
        ?string $domainId,
        ?string $slug,
    ): bool {
        if ($domainId === null || $domainId === '' || $slug === null || $slug === '') {
            return false;
        }
        $identity = $repository->milestoneIdentity($domainId, $slug);
        if ($identity === null) {
            return false;
        }
        return $identity->boolOf('deleted');
    }

    /**
     * Whether the milestone a ticket is bound to is deleted.
     *
     * The binding of a ticket is its current milestone: the milestone of the newest entry of the
     * ticket that carries one (MCT-0035). A ticket that carries no milestone belongs to no
     * milestone, and a milestone that is not deleted does not hide it.
     *
     * A deleted milestone hides the tickets below it too, so that a ticket never floats above
     * a milestone that is gone (TOWER-9-REPUBLISH design 9.3).
     *
     * @param ILedgerRepository $repository The repository.
     * @param array<string, bool> $deleted The map of the deleted milestones.
     * @param string|null $domainId The domain the ticket is in.
     * @param string|null $milestoneSlug The milestone the ticket is bound to.
     */
    private function isBoundToDeletedMilestone(
        ILedgerRepository $repository,
        array $deleted,
        ?string $domainId,
        ?string $milestoneSlug,
    ): bool {
        if ($milestoneSlug === null || $milestoneSlug === '') {
            return false;
        }
        if ($domainId !== null && $domainId !== '' && isset($deleted[$domainId . "\0" . $milestoneSlug])) {
            return true;
        }
        // The domain of the ticket may be unknown, or the milestone may live in another domain
        // than the one the ticket is in. The map is asked about every milestone of the
        // repository in that case, so that the answer does not depend on the order of the
        // questions.
        foreach ($repository->milestoneIdentities() as $identity) {
            if (($identity->slug ?? '') !== $milestoneSlug) {
                continue;
            }
            if ($identity->boolOf('deleted')) {
                return true;
            }
        }
        return false;
    }
}
