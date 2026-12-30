<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

use MeOwVERsE\TowerPhp\Domain\Visibility\DisclosureLevel;

/**
 * The projection of one target of the front (spec 9.1).
 *
 * The projection is the read model the front reads. It is built from the same reading face of
 * the tower as the full view, so that there is no path from the raw ledger to the unauthenticated
 * front (spec 9.1: the tower never opens a path from the raw entries to the unauthenticated side).
 *
 * The projection holds three things: the nodes of the domain tree below the target, the
 * milestones below the target, and the items of the work. Which of them appear is decided by the
 * visibility rules: the unauthenticated projection holds only what the rules publish, and the
 * authenticated projection holds everything.
 *
 * The projection holds the aggregates of the subtree beside them. The aggregates are computed
 * over the whole subtree of the target, whatever the levels below it are, so that a subtree whose
 * level is `full_closed` still contributes its counts. The private nodes are excluded from the
 * aggregates of the viewers who may not see them.
 *
 * A ticket target carries one more thing: the history of the ticket, which is the trail of the
 * work. The history holds no payload, like the rest of the projection.
 */
final class Projection
{
    /**
     * @param FrontTarget $target The target the projection was built for.
     * @param ProjectionNode[] $nodes The nodes of the domain tree below the target.
     * @param ProjectionMilestone[] $milestones The milestones below the target.
     * @param ProjectionItem[] $items The items of the work below the target.
     * @param bool $complete Whether the projection is the full view. It is false for the
     *                        unauthenticated projection, which is cut by the visibility rules.
     * @param ProjectionHistoryEntry[] $history The history of the ticket of the target. It is
     *                                           empty for every target but a ticket.
     * @param DisclosureLevel|null $level The disclosure level of the target, for the viewer.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     * @param ProjectionItem[] $unassigned The items whose current milestone binding is null. They
     *                                      are carried by the root of the repository and by the
     *                                      root domain only (TOWER-8-UNASSIGNED).
     * @param ProjectionBadge[] $badges The badges of the ticket of the target. They are carried
     *                                  by a ticket target only, and only for an authenticated
     *                                  viewer (TOWER-M2 design 6.3).
     */
    public function __construct(
        public readonly FrontTarget $target,
        public readonly array $nodes,
        public readonly array $milestones,
        public readonly array $items,
        public readonly bool $complete = false,
        public readonly array $history = [],
        public readonly ?DisclosureLevel $level = null,
        public readonly array $totals = [],
        public readonly array $unassigned = [],
        public readonly array $badges = [],
    ) {
    }

    /**
     * The wire form of the projection.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        $wire = [
            'repository' => $this->target->repository,
            'target' => [
                'kind' => $this->target->kind,
                'path' => $this->target->relativePath(),
                'domain_id' => $this->target->domainId,
                'domain_path' => $this->target->domainPath,
                'milestone' => $this->target->milestoneSlug,
            ],
            'complete' => $this->complete,
            'domains' => array_map(
                static fn (ProjectionNode $node): array => $node->toWire(),
                $this->nodes
            ),
            'milestones' => array_map(
                static fn (ProjectionMilestone $milestone): array => $milestone->toWire(),
                $this->milestones
            ),
            'items' => array_map(
                static fn (ProjectionItem $item): array => $item->toWire(),
                $this->items
            ),
        ];

        if ($this->level !== null) {
            $wire['target']['level'] = $this->level->name;
        }

        // The items whose current milestone binding is null are carried beside the lists of the
        // root of the repository and of the root domain. Their `milestone` field is null, because
        // they carry no milestone (TOWER-8-UNASSIGNED).
        if ($this->unassigned !== []) {
            $wire['unassigned'] = array_map(
                static fn (ProjectionItem $item): array => $item->toWire(),
                $this->unassigned
            );
        }

        // The aggregates are carried beside the lists. The lists hold the items the viewer may
        // see, and the aggregates hold the counts of the whole subtree.
        if ($this->totals !== []) {
            $wire['totals'] = $this->totals;
        }

        // The target of a ticket carries its identity, so that the page of the ticket knows which
        // ticket it shows even when the item itself was cut away by the visibility rules.
        if ($this->target->isTicket()) {
            $wire['target']['ticket_id'] = $this->target->ticketId;
            $wire['target']['ticket_number'] = $this->target->ticketNumber;
        }

        // The history belongs to a ticket. It is left out of the other targets, so that their
        // wire form stays exactly as it was.
        if ($this->history !== []) {
            $wire['history'] = array_map(
                static fn (ProjectionHistoryEntry $entry): array => $entry->toWire(),
                $this->history
            );
        }

        // The badges belong to a ticket, and they are carried only for an authenticated viewer
        // (TOWER-M2 design 6.3). The key is left out entirely for the anonymous viewer, and it is
        // never an empty array.
        if ($this->badges !== []) {
            $wire['badges'] = array_map(
                static fn (ProjectionBadge $badge): array => $badge->toWire(),
                $this->badges
            );
        }

        return $wire;
    }

    /**
     * Builds a projection out of its wire form (TOWER-10-FRONT-CACHE).
     *
     * The wire form is the whole projection, so a projection that was read out of the cache is
     * the projection that was built. The round trip is exact: the wire form of the projection
     * that is rebuilt here is the wire form that was read.
     *
     * @param FrontTarget $target The target the projection was built for.
     * @param array<string, mixed> $wire The wire form of the projection.
     *
     * @return Projection|null The projection, or null when the wire form is broken.
     */
    public static function fromWire(FrontTarget $target, array $wire): ?self
    {
        $level = null;
        $levelName = $wire['target']['level'] ?? null;
        if (is_string($levelName) && $levelName !== '') {
            $level = DisclosureLevel::of($levelName);
        }

        $nodes = [];
        foreach (self::listOf($wire['domains'] ?? null) as $entry) {
            $node = ProjectionNode::fromWire($entry);
            if ($node === null) {
                return null;
            }
            $nodes[] = $node;
        }

        $milestones = [];
        foreach (self::listOf($wire['milestones'] ?? null) as $entry) {
            $milestone = ProjectionMilestone::fromWire($entry);
            if ($milestone === null) {
                return null;
            }
            $milestones[] = $milestone;
        }

        $items = [];
        foreach (self::listOf($wire['items'] ?? null) as $entry) {
            $item = ProjectionItem::fromWire($entry);
            if ($item === null) {
                return null;
            }
            $items[] = $item;
        }

        $unassigned = [];
        foreach (self::listOf($wire['unassigned'] ?? null) as $entry) {
            $item = ProjectionItem::fromWire($entry);
            if ($item === null) {
                return null;
            }
            $unassigned[] = $item;
        }

        $history = [];
        foreach (self::listOf($wire['history'] ?? null) as $entry) {
            $item = ProjectionHistoryEntry::fromWire($entry);
            if ($item === null) {
                return null;
            }
            $history[] = $item;
        }

        $totals = [];
        if (isset($wire['totals']) && is_array($wire['totals'])) {
            $totals = $wire['totals'];
        }

        $badges = [];
        foreach (self::listOf($wire['badges'] ?? null) as $entry) {
            if (!is_array($entry)) {
                continue;
            }
            $badge = ProjectionBadge::fromWire($entry);
            if ($badge === null) {
                continue;
            }
            $badges[] = $badge;
        }

        return new self(
            $target,
            $nodes,
            $milestones,
            $items,
            (bool) ($wire['complete'] ?? false),
            $history,
            $level,
            $totals,
            $unassigned,
            $badges,
        );
    }

    /**
     * A list of the wire form, or an empty list when the wire holds none.
     *
     * @param mixed $value The value of the wire form.
     *
     * @return array<int, mixed>
     */
    private static function listOf(mixed $value): array
    {
        return is_array($value) ? array_values($value) : [];
    }
}
