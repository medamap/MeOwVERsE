<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Auth;

use MeOwVERsE\TowerPhp\Domain\Auth\AuthenticatedCaller;
use MeOwVERsE\TowerPhp\Domain\Auth\Node;
use MeOwVERsE\TowerPhp\Domain\Repositories\INodeRegistry;
use MeOwVERsE\TowerPhp\Domain\Repositories\ITokenRegistry;
use MeOwVERsE\TowerPhp\Domain\Time\IClock;

/**
 * The authentication of a request (spec 5).
 *
 * The actor token is an opaque 256 bit value. The tower keeps only its SHA-256 hash, so the
 * lookup is by hash. A token that is missing, unknown, expired or revoked is refused.
 *
 * The authentication of the human front and the authentication of the node are two separate
 * planes and are not mixed (spec 5.5). This service handles the node plane only.
 */
final class AuthenticationService
{
    public function __construct(
        private readonly ITokenRegistry $tokens,
        private readonly INodeRegistry $nodes,
        private readonly IClock $clock,
    ) {
    }

    /**
     * Authenticates the caller of a request.
     *
     * @param string|null $bearer The value of the authorization header, without the scheme.
     *
     * @throws AuthenticationException When the token is missing or not usable.
     */
    public function authenticate(?string $bearer): AuthenticatedCaller
    {
        if ($bearer === null || trim($bearer) === '') {
            throw new AuthenticationException('The actor token is missing.');
        }

        $token = $this->tokens->findByValue(trim($bearer));
        if ($token === null) {
            throw new AuthenticationException('The actor token is unknown.');
        }
        if (!$token->isUsableAt($this->clock->now())) {
            throw new AuthenticationException('The actor token is expired or revoked.');
        }

        $node = $this->nodes->find($token->nodeId);
        if ($node === null) {
            throw new AuthenticationException('The node of the actor token is not registered.');
        }
        if (!$node->isActive()) {
            throw new AuthenticationException('The node of the actor token is revoked.');
        }

        // The last seen instant of the node is the survival signal of the tower. There is no
        // dedicated heartbeat traffic (spec 5.4).
        $this->nodes->touch($node->nodeId, $this->clock->now());

        return new AuthenticatedCaller($node->nodeId, $node->actorId, $node->scopeDomainIds);
    }
}

/** The request could not be authenticated. */
final class AuthenticationException extends \RuntimeException
{
}
