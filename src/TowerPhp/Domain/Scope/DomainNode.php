<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Scope;

/**
 * A node of the domain tree.
 *
 * The identity of a node is its domain id. The slug is a display form for humans and URLs and is
 * not an identity (domain design 1.1 and 2.1).
 */
final class DomainNode
{
    public const STATE_ACTIVE = 'active';
    public const STATE_FROZEN = 'frozen';
    public const STATE_MOUNTED = 'mounted';

    /**
     * @param string $domainId The identity of the node.
     * @param string|null $parentDomainId The identity of the parent node, null for the root.
     * @param string $slug The slug of the node. The root node has an empty slug.
     * @param string $displayName The display name of the node.
     * @param string $state The state of the node.
     * @param string $authorityRepository The repository that holds the authority of the node.
     */
    public function __construct(
        public readonly string $domainId,
        public readonly ?string $parentDomainId,
        public readonly string $slug,
        public readonly string $displayName,
        public readonly string $state,
        public readonly string $authorityRepository,
    ) {
    }

    /** Whether the node is frozen for a transfer. */
    public function isFrozen(): bool
    {
        return $this->state === self::STATE_FROZEN;
    }

    /** Whether the node was delegated to another repository. */
    public function isMounted(): bool
    {
        return $this->state === self::STATE_MOUNTED;
    }
}
