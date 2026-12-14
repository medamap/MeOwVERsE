<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Repositories;

use MeOwVERsE\TowerPhp\Domain\Auth\Node;

/**
 * The registry of the nodes of the tower (spec 5.3).
 *
 * The boss or the top audit registers a node and revokes it. The registry is also the place
 * where the last seen instant of a node is kept (spec 5.4).
 */
interface INodeRegistry
{
    /** The node with the given identity, or null when it is not registered. */
    public function find(string $nodeId): ?Node;

    /** The node that speaks for the given actor, or null when it is not registered. */
    public function findByActor(string $actorId): ?Node;

    /**
     * Registers a node.
     *
     * @param array<int, string> $scopeDomainIds The scope of the node.
     */
    public function register(
        string $nodeId,
        string $actorId,
        string $machine,
        array $scopeDomainIds,
        \DateTimeImmutable $now,
    ): Node;

    /** Revokes a node. The revocation takes effect at once. */
    public function revoke(string $nodeId, \DateTimeImmutable $now): void;

    /** Records that the node was seen at the given instant. */
    public function touch(string $nodeId, \DateTimeImmutable $now): void;

    /** Every node the registry holds. */
    public function all(): array;
}
