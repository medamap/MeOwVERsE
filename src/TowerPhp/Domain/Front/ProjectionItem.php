<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

use MeOwVERsE\TowerPhp\Domain\Visibility\DisclosureLevel;

/**
 * One item of the projection of a repository (spec 9.1).
 *
 * The projection is a read only view. It is cut from the ledger by the visibility rules, and it
 * holds only what the front needs to show: the identity of the item, its kind, its title, the
 * domain and the milestone it belongs to, and the moment it was made.
 *
 * The projection holds no raw entry. The unauthenticated front must never see the payload of an
 * entry, because the payload may hold material the visibility rules do not classify. This is the
 * hard security condition of the ticket: nothing private may appear in the unauthenticated view.
 *
 * The item carries the disclosure level of the ticket it was cut from. The level decides what
 * the front may show of it: below `summary_open` the item is not listed at all and only counts
 * towards the aggregates of its subtree.
 *
 * The instruction of the ticket is carried only when the model allows it: the level of the
 * ticket is `full_open` and the viewer is authenticated. It never appears in any other
 * projection, JSON or HTML.
 *
 * The badges of the ticket are carried only when the viewer is authenticated (TOWER-M2 design
 * 6.3). They are the five roles of the ticket, and they are the same badges the page of the
 * ticket shows. They appear in no projection of an anonymous viewer, in no list of a domain and
 * in no list of a milestone, and they are never carried beside a count of their length.
 */
final class ProjectionItem
{
    /**
     * @param string $id The identity of the entry the item was cut from.
     * @param string $kind The kind of the entry.
     * @param string $title The title of the item. It is empty when the entry has none.
     * @param string|null $ticketId The ticket the item belongs to.
     * @param string|null $domainId The domain the item belongs to.
     * @param string|null $domainPath The slug path of the domain, from the root down.
     * @param string|null $milestoneSlug The slug of the milestone the item belongs to.
     * @param string|null $createdAt The moment the entry was made at.
     * @param int $watermark The watermark of the entry in the ledger.
     * @param string $state The state of the ticket, when the item knows one.
     * @param array<int, string> $labels The labels of the item.
     * @param DisclosureLevel|null $level The disclosure level of the ticket, for the viewer.
     * @param string|null $instruction The instruction of the ticket. It is carried only at
     *                                  `full_open` and only for an authenticated viewer.
     * @param array<int, ProjectionBadge>|null $badges The badges of the ticket. They are carried
     *                                                only for an authenticated viewer.
     */
    public function __construct(
        public readonly string $id,
        public readonly string $kind,
        public readonly string $title,
        public readonly ?string $ticketId = null,
        public readonly ?string $domainId = null,
        public readonly ?string $domainPath = null,
        public readonly ?string $milestoneSlug = null,
        public readonly ?string $createdAt = null,
        public readonly int $watermark = 0,
        public readonly string $state = '',
        public readonly array $labels = [],
        public readonly ?DisclosureLevel $level = null,
        public readonly ?string $instruction = null,
        public readonly ?array $badges = null,
    ) {
    }

    /**
     * The wire form of the item.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        $wire = [
            'id' => $this->id,
            'kind' => $this->kind,
            'title' => $this->title,
            'watermark' => $this->watermark,
        ];
        if ($this->ticketId !== null) {
            $wire['ticket_id'] = $this->ticketId;
        }
        if ($this->domainId !== null) {
            $wire['domain_id'] = $this->domainId;
        }
        if ($this->domainPath !== null) {
            $wire['domain_path'] = $this->domainPath;
        }
        if ($this->milestoneSlug !== null) {
            $wire['milestone'] = $this->milestoneSlug;
        }
        if ($this->createdAt !== null) {
            $wire['created_at'] = $this->createdAt;
        }
        if ($this->state !== '') {
            $wire['state'] = $this->state;
        }
        if ($this->labels !== []) {
            $wire['labels'] = $this->labels;
        }
        if ($this->level !== null) {
            $wire['level'] = $this->level->name;
        }
        if ($this->instruction !== null) {
            // The instruction is carried only where the model allows it. It is never carried
            // beside a count of its length, and it appears in no other projection.
            $wire['instruction'] = $this->instruction;
        }
        if ($this->badges !== null && $this->badges !== []) {
            // The badges are carried only for an authenticated viewer (TOWER-M2 design 6.3). The
            // key is left out entirely for the anonymous viewer, and it is never an empty array.
            $wire['badges'] = array_map(
                static fn (ProjectionBadge $badge): array => $badge->toWire(),
                $this->badges,
            );
        }
        return $wire;
    }

    /**
     * Builds an item out of its wire form (TOWER-10-FRONT-CACHE).
     *
     * @param array<string, mixed> $wire The wire form of the item.
     *
     * @return ProjectionItem|null The item, or null when the wire form is broken.
     */
    public static function fromWire(array $wire): ?self
    {
        $id = $wire['id'] ?? null;
        $kind = $wire['kind'] ?? null;
        $title = $wire['title'] ?? null;
        if (!is_string($id) || !is_string($kind) || !is_string($title)) {
            return null;
        }

        $ticketId = $wire['ticket_id'] ?? null;
        $domainId = $wire['domain_id'] ?? null;
        $domainPath = $wire['domain_path'] ?? null;
        $milestone = $wire['milestone'] ?? null;
        $createdAt = $wire['created_at'] ?? null;
        $state = $wire['state'] ?? null;
        $instruction = $wire['instruction'] ?? null;

        $labels = [];
        foreach (self::listOf($wire['labels'] ?? null) as $label) {
            if (is_string($label)) {
                $labels[] = $label;
            }
        }

        $level = null;
        $levelName = $wire['level'] ?? null;
        if (is_string($levelName) && $levelName !== '') {
            $level = DisclosureLevel::of($levelName);
        }

        $badges = null;
        $badgeWires = self::listOf($wire['badges'] ?? null);
        if ($badgeWires !== []) {
            $badges = [];
            foreach ($badgeWires as $badgeWire) {
                if (!is_array($badgeWire)) {
                    continue;
                }
                $badge = ProjectionBadge::fromWire($badgeWire);
                if ($badge === null) {
                    continue;
                }
                $badges[] = $badge;
            }
            if ($badges === []) {
                $badges = null;
            }
        }

        return new self(
            $id,
            $kind,
            $title,
            is_string($ticketId) && $ticketId !== '' ? $ticketId : null,
            is_string($domainId) && $domainId !== '' ? $domainId : null,
            is_string($domainPath) && $domainPath !== '' ? $domainPath : null,
            is_string($milestone) && $milestone !== '' ? $milestone : null,
            is_string($createdAt) ? $createdAt : null,
            (int) ($wire['watermark'] ?? 0),
            is_string($state) ? $state : '',
            $labels,
            $level,
            is_string($instruction) && $instruction !== '' ? $instruction : null,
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
