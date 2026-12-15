<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * One milestone of the domain tree as the front shows it (spec 9.2).
 *
 * A milestone is the last segment of a path, so the front shows it as a node of its own below the
 * domain it belongs to.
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
     */
    public function __construct(
        public readonly string $slug,
        public readonly string $displayName,
        public readonly string $domainId,
        public readonly string $path,
        public readonly ?string $title = null,
        public readonly bool $visible = false,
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
        return $wire;
    }
}
