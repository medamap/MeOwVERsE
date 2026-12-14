<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Auth;

/**
 * A node of the tower (spec 5.3).
 *
 * A node is the unit of an actor plus a machine or a cloud. The boss or the top audit registers
 * it, the tower issues the token once and the revocation takes effect at once for that node.
 */
final class Node
{
    public const STATE_ACTIVE = 'active';
    public const STATE_REVOKED = 'revoked';

    /**
     * @param string $nodeId The identity of the node.
     * @param string $actorId The actor the node speaks for.
     * @param string $machine The name of the machine or the cloud.
     * @param array<int, string> $scopeDomainIds The scope of the node. It may be narrower than
     *                                            the scope of the repository (domain design 1.2).
     * @param string $state The state of the node.
     * @param \DateTimeImmutable|null $lastSeen The instant the node was seen last.
     */
    public function __construct(
        public readonly string $nodeId,
        public readonly string $actorId,
        public readonly string $machine,
        public readonly array $scopeDomainIds,
        public readonly string $state = self::STATE_ACTIVE,
        public readonly ?\DateTimeImmutable $lastSeen = null,
    ) {
    }

    /** Whether the node may use the tower. */
    public function isActive(): bool
    {
        return $this->state === self::STATE_ACTIVE;
    }
}
