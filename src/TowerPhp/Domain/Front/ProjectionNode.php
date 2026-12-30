<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

use MeOwVERsE\TowerPhp\Domain\Visibility\DisclosureLevel;

/**
 * One node of the domain tree as the front shows it (spec 9.2, domain design 3.4).
 *
 * A node that was delegated to another repository keeps a mount reference in the tree of the
 * repository it was delegated from. The front shows that reference and nothing else: following
 * the mount into an integrated view is the work of TOWER-M2, which is out of the scope of this
 * ticket (the scope item 4 of the instruction).
 *
 * The node carries the disclosure level of its own domain, for the viewer. The level decides how
 * much of the subtree the front shows: a subtree whose level is `full_closed` contributes the
 * vitals only.
 */
final class ProjectionNode
{
    /**
     * @param string $domainId The identity of the domain.
     * @param string $slug The slug of the domain.
     * @param string $displayName The name the front shows for the domain.
     * @param string|null $parentDomainId The identity of the parent domain.
     * @param string $path The slug path of the domain, from the root down.
     * @param string $state The state of the domain: active, frozen or mounted.
     * @param string|null $mountRepository The repository the domain was delegated to, when it was
     *                                     delegated.
     * @param bool $visible Whether the front may show the domain in the unauthenticated view.
     * @param DisclosureLevel|null $level The disclosure level of the domain, for the viewer.
     */
    public function __construct(
        public readonly string $domainId,
        public readonly string $slug,
        public readonly string $displayName,
        public readonly ?string $parentDomainId,
        public readonly string $path,
        public readonly string $state,
        public readonly ?string $mountRepository = null,
        public readonly bool $visible = false,
        public readonly ?DisclosureLevel $level = null,
    ) {
    }

    /** Whether the domain was delegated to another repository. */
    public function isMounted(): bool
    {
        return $this->mountRepository !== null;
    }

    /**
     * The wire form of the node.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        $wire = [
            'domain_id' => $this->domainId,
            'slug' => $this->slug,
            'display_name' => $this->displayName,
            'path' => $this->path,
            'state' => $this->state,
        ];
        if ($this->parentDomainId !== null) {
            $wire['parent_domain_id'] = $this->parentDomainId;
        }
        if ($this->mountRepository !== null) {
            // The reference to the destination of the transfer, and nothing more: the front does
            // not follow the mount (the scope item 4 of the instruction).
            $wire['mount_repository'] = $this->mountRepository;
        }
        if ($this->level !== null) {
            $wire['level'] = $this->level->name;
        }
        return $wire;
    }

    /**
     * Builds a node out of its wire form (TOWER-10-FRONT-CACHE).
     *
     * @param array<string, mixed> $wire The wire form of the node.
     *
     * @return ProjectionNode|null The node, or null when the wire form is broken.
     */
    public static function fromWire(array $wire): ?self
    {
        $domainId = $wire['domain_id'] ?? null;
        $slug = $wire['slug'] ?? null;
        $displayName = $wire['display_name'] ?? null;
        $path = $wire['path'] ?? null;
        $state = $wire['state'] ?? null;
        if (!is_string($domainId) || !is_string($slug) || !is_string($displayName)) {
            return null;
        }
        if (!is_string($path) || !is_string($state)) {
            return null;
        }

        $parent = $wire['parent_domain_id'] ?? null;
        $mount = $wire['mount_repository'] ?? null;
        $level = null;
        $levelName = $wire['level'] ?? null;
        if (is_string($levelName) && $levelName !== '') {
            $level = DisclosureLevel::of($levelName);
        }

        return new self(
            $domainId,
            $slug,
            $displayName,
            is_string($parent) && $parent !== '' ? $parent : null,
            $path,
            $state,
            is_string($mount) && $mount !== '' ? $mount : null,
            true,
            $level,
        );
    }
}
