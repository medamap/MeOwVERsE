<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Registry;

use MeOwVERsE\TowerPhp\Domain\Auth\Node;
use MeOwVERsE\TowerPhp\Domain\Repositories\INodeRegistry;
use MeOwVERsE\TowerPhp\Domain\Repositories\ITokenRegistry;
use MeOwVERsE\TowerPhp\Domain\Time\IClock;

/**
 * The registration of the nodes (spec 5.3).
 *
 * The registration and the revocation are operations of the boss and the top audit. The tower
 * issues the token once: the value reaches the receiver only, and the tower keeps the hash.
 *
 * The scope of a node may be narrower than the scope of the repository (domain design 1.2). A
 * worker node for example holds only the domain it is responsible for.
 */
final class NodeRegistrationService
{
    public function __construct(
        private readonly INodeRegistry $nodes,
        private readonly ITokenRegistry $tokens,
        private readonly IClock $clock,
    ) {
    }

    /**
     * Registers a node and issues its actor token.
     *
     * @param array<int, string> $scopeDomainIds The scope of the node.
     *
     * @return array{node: Node, token: string} The node and the token value. The value is
     *                                               returned once and is never stored.
     */
    public function register(
        string $nodeId,
        string $actorId,
        string $machine,
        array $scopeDomainIds,
    ): array {
        $node = $this->nodes->register($nodeId, $actorId, $machine, $scopeDomainIds, $this->clock->now());
        $issued = $this->tokens->issue($actorId, $nodeId, $this->clock->now());
        return ['node' => $node, 'token' => $issued['value']];
    }

    /**
     * Revokes a node. The revocation takes effect at once (spec 5.3).
     */
    public function revoke(string $nodeId): void
    {
        $this->nodes->revoke($nodeId, $this->clock->now());
        $this->tokens->revokeNode($nodeId, $this->clock->now());
    }

    /** Every node the tower knows, with the last seen instant. */
    public function list(): array
    {
        return $this->nodes->all();
    }
}
