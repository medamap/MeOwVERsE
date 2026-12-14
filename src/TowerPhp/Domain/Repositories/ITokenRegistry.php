<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Repositories;

use MeOwVERsE\TowerPhp\Domain\Auth\ActorToken;

/**
 * The registry of the actor tokens (spec 5.2).
 *
 * The tower keeps the SHA-256 hash of the token and never the value. The value is shown once, to
 * the receiver of the token.
 */
interface ITokenRegistry
{
    /**
     * Finds the token record of a token value.
     *
     * The lookup is by hash, so the value itself never reaches the storage.
     */
    public function findByValue(string $value): ?ActorToken;

    /** Issues a token for an actor and a node. */
    public function issue(string $actorId, string $nodeId, \DateTimeImmutable $now): array;

    /** Revokes the token of a node. */
    public function revokeNode(string $nodeId, \DateTimeImmutable $now): void;

    /** Every token record the registry holds. */
    public function all(): array;
}
