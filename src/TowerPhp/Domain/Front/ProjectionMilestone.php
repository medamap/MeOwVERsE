<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

use MeOwVERsE\TowerPhp\Domain\Visibility\DisclosureLevel;

/**
 * One milestone of the domain tree as the front shows it (spec 9.2).
 *
 * A milestone is the last segment of a path, so the front shows it as a node of its own below the
 * domain it belongs to.
 *
 * The milestone carries the disclosure level of its own node, for the viewer. The level decides
 * how much of the milestone the front shows: below `summary_open` the milestone is not listed
 * and only counts towards the aggregates of its subtree.
 *
 * The progress note (所感) of the milestone is carried only when the model allows it: the level
 * of the milestone is `full_open` and the viewer is authenticated.
 */
final class ProjectionMilestone
{
    /**
     * @param string $slug The slug of the milestone.
     * @param string $displayName The name the front shows for the milestone.
     * @param string $domainId The identity of the domain the milestone belongs to.
     * @param string $path The slug path of the milestone, from the root down.
     * @param string|null $title The title of the milestone.
     * @param bool $visible Whether the front may show the milestone in the unauthenticated view.
     * @param DisclosureLevel|null $level The disclosure level of the milestone, for the viewer.
     * @param string|null $note The progress note (所感) of the milestone. It is carried only at
     *                           `full_open` and only for an authenticated viewer.
     */
    public function __construct(
        public readonly string $slug,
        public readonly string $displayName,
        public readonly string $domainId,
        public readonly string $path,
        public readonly ?string $title = null,
        public readonly bool $visible = false,
        public readonly ?DisclosureLevel $level = null,
        public readonly ?string $note = null,
    ) {
    }

    /**
     * The wire form of the milestone.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        $wire = [
            'slug' => $this->slug,
            'display_name' => $this->displayName,
            'domain_id' => $this->domainId,
            'path' => $this->path,
        ];
        if ($this->title !== null) {
            $wire['title'] = $this->title;
        }
        if ($this->level !== null) {
            $wire['level'] = $this->level->name;
        }
        if ($this->note !== null) {
            // The note is carried only where the model allows it. It is never carried beside a
            // count of its length, and it appears in no other projection.
            $wire['note'] = $this->note;
        }
        return $wire;
    }

    /**
     * Builds a milestone out of its wire form (TOWER-10-FRONT-CACHE).
     *
     * @param array<string, mixed> $wire The wire form of the milestone.
     *
     * @return ProjectionMilestone|null The milestone, or null when the wire form is broken.
     */
    public static function fromWire(array $wire): ?self
    {
        $slug = $wire['slug'] ?? null;
        $displayName = $wire['display_name'] ?? null;
        $domainId = $wire['domain_id'] ?? null;
        $path = $wire['path'] ?? null;
        if (!is_string($slug) || !is_string($displayName) || !is_string($domainId)) {
            return null;
        }
        if (!is_string($path)) {
            return null;
        }

        $title = $wire['title'] ?? null;
        $note = $wire['note'] ?? null;
        $level = null;
        $levelName = $wire['level'] ?? null;
        if (is_string($levelName) && $levelName !== '') {
            $level = DisclosureLevel::of($levelName);
        }

        return new self(
            $slug,
            $displayName,
            $domainId,
            $path,
            is_string($title) ? $title : null,
            true,
            $level,
            is_string($note) ? $note : null,
        );
    }
}
