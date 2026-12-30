<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Scope;

/**
 * The scope of a requester and the rules that decide whether an entry belongs to it.
 *
 * The scope is the range of the domain responsibility tree that the repository and the node
 * connected to it may hold and read. Scope is not visibility: scope cuts the synchronization
 * (the confidentiality boundary), visibility cuts the public projection (spec 9.3). The two are
 * kept apart here as well.
 *
 * The rules are the ones of the domain design 2.3 and 4.1:
 *
 * - an entry that belongs to a domain inside the scope is delivered,
 * - the domain entries of the ancestors of a scoped domain are delivered so that the node can
 *   rebuild the tree skeleton, but the content of an ancestor domain is not delivered,
 * - the child domains of a domain outside the scope are not delivered,
 * - an entry that belongs to no domain (the node registry and the other common elements) is
 *   delivered to every scope of the repository.
 */
final class Scope
{
    /** The scope of a requester that covers every domain of the repository. */
    public const FULL = 'full';

    /**
     * @param string $name The name of the scope. It selects the actor token of the probe.
     * @param array<int, string> $domainIds The elements of the scope.
     */
    public function __construct(
        public readonly string $name,
        public readonly array $domainIds = [],
    ) {
    }

    /**
     * The scope that covers the whole repository.
     */
    public static function full(): self
    {
        return new self(self::FULL, []);
    }

    /**
     * Whether the domain is inside the scope.
     *
     * The scope of a node is the set of the domains the node holds. A node holds the domain it
     * is responsible for and no other (domain design 1.2: a worker node holds only the domain
     * it is responsible for), so the domain is inside the scope when the scope names it. The
     * scope of the repository is the wider one: it covers the subtree of every domain it names
     * (domain design 1.1).
     *
     * @param DomainTree $tree The domain tree of the repository.
     */
    public function covers(DomainTree $tree, string $domainId): bool
    {
        if ($this->domainIds === []) {
            return true;
        }
        return in_array($domainId, $this->domainIds, true);
    }

    /**
     * Whether the domain entry is delivered to the requester.
     *
     * A domain entry is delivered when the domain is inside the scope, and also when the domain
     * is an ancestor of a scoped domain: the node needs the skeleton of the tree to know where
     * it stands (domain design 2.3, domain for the domain kind).
     *
     * @param DomainTree $tree The domain tree of the repository.
     */
    public function deliversDomainEntry(DomainTree $tree, string $domainId): bool
    {
        if ($this->covers($tree, $domainId)) {
            return true;
        }
        foreach ($this->domainIds as $scopeDomainId) {
            if ($tree->isAncestorOf($domainId, $scopeDomainId)) {
                return true;
            }
        }
        return false;
    }
}
