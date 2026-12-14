<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Scope;

/**
 * The domain tree of one repository, as the tower knows it.
 *
 * The tree is the materialized form of the domain entries of the ledger. It answers the three
 * questions the protocol asks about a domain:
 *
 * - which domain does an entry belong to (domain design 2.3),
 * - is the domain inside the scope of the requester (domain design 4.1),
 * - is this repository the authority for the domain (domain design 1.3).
 *
 * The tree is immutable. A change of the tree is a new tree, built from the ledger again. That
 * keeps the domain rules free of the storage details.
 */
final class DomainTree
{
    /** @var array<string, DomainNode> */
    private array $nodes = [];

    /**
     * @param DomainNode[] $nodes The nodes of the tree.
     */
    public function __construct(array $nodes = [])
    {
        foreach ($nodes as $node) {
            $this->nodes[$node->domainId] = $node;
        }
    }

    /** The node with the given identity, or null when the tree does not hold it. */
    public function find(string $domainId): ?DomainNode
    {
        return $this->nodes[$domainId] ?? null;
    }

    /** The node with the given identity. */
    public function require(string $domainId): DomainNode
    {
        $node = $this->find($domainId);
        if ($node === null) {
            throw new \RuntimeException('The domain ' . $domainId . ' is not part of the tree.');
        }
        return $node;
    }

    /** Whether the tree holds the given domain. */
    public function holds(string $domainId): bool
    {
        return isset($this->nodes[$domainId]);
    }

    /** All the nodes of the tree. */
    public function all(): array
    {
        return array_values($this->nodes);
    }

    /** The root node of the tree, or null when the tree is empty. */
    public function root(): ?DomainNode
    {
        foreach ($this->nodes as $node) {
            if ($node->parentDomainId === null) {
                return $node;
            }
        }
        return null;
    }

    /**
     * The ancestors of a domain, from the closest parent to the root.
     *
     * @return array<int, string> The identities of the ancestors.
     */
    public function ancestorsOf(string $domainId): array
    {
        $ancestors = [];
        $current = $this->find($domainId);
        while ($current !== null && $current->parentDomainId !== null) {
            $ancestors[] = $current->parentDomainId;
            $current = $this->find($current->parentDomainId);
        }
        return $ancestors;
    }

    /**
     * Whether the first domain is an ancestor of the second one.
     */
    public function isAncestorOf(string $candidate, string $domainId): bool
    {
        return in_array($candidate, $this->ancestorsOf($domainId), true);
    }

    /**
     * Whether the domain is inside the subtree rooted at the given node.
     */
    public function isWithinSubtree(string $domainId, string $rootDomainId): bool
    {
        if ($domainId === $rootDomainId) {
            return true;
        }
        return $this->isAncestorOf($rootDomainId, $domainId);
    }

    /**
     * The domains a scope covers.
     *
     * A scope is a list of domain ids and each element covers the whole subtree below it
     * (domain design 1.1). The root domain covers every domain of the tree.
     *
     * @param array<int, string> $scopeDomainIds The elements of the scope.
     *
     * @return array<string, true> The covered domains, keyed by their identity.
     */
    public function expandScope(array $scopeDomainIds): array
    {
        $covered = [];
        foreach ($scopeDomainIds as $scopeDomainId) {
            foreach ($this->nodes as $domainId => $node) {
                if ($this->isWithinSubtree($domainId, $scopeDomainId)) {
                    $covered[$domainId] = true;
                }
            }
            // A scope element that the tree does not hold covers nothing, but it still names a
            // domain, so the tower keeps it as a known member of the scope.
            if (!isset($this->nodes[$scopeDomainId])) {
                $covered[$scopeDomainId] = true;
            }
        }
        return $covered;
    }
}
