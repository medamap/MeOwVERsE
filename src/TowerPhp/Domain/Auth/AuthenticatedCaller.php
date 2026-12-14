<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Auth;

/**
 * The authenticated caller of a request.
 *
 * The caller is a node that speaks for an actor. The scope of the node decides which domains the
 * caller may read and write (spec 5.2, domain design 1.2).
 */
final class AuthenticatedCaller
{
    /**
     * @param string $nodeId The node the request comes from.
     * @param string $actorId The actor the node speaks for.
     * @param array<int, string> $scopeDomainIds The scope of the node.
     */
    public function __construct(
        public readonly string $nodeId,
        public readonly string $actorId,
        public readonly array $scopeDomainIds,
    ) {
    }
}
