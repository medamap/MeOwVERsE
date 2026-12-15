<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The identity of a human front user (spec 5.5).
 *
 * The identity is the result of an authentication. It says who the user is and what the user may
 * do in the front. The tower never sees a password: the identity comes out of an authentication
 * provider, whichever provider it is.
 *
 * The roles are the ones the permission table of the spec 4.2 uses. Only the boss and the top
 * audit may set the visibility (spec 9.3), so the identity has to carry the role.
 */
final class FrontUser
{
    public const ROLE_BOSS = 'boss';
    public const ROLE_TOP_AUDITOR = 'top-auditor';
    public const ROLE_AUDITOR = 'auditor';
    public const ROLE_OPERATOR = 'operator';
    public const ROLE_WORKER = 'worker';
    public const ROLE_VIEWER = 'viewer';

    /**
     * @param string $userId The identity of the user inside the tower.
     * @param string $displayName The name the front shows for the user.
     * @param string $role The role of the user.
     * @param array<int, string> $domainIds The domains the user is responsible for. An empty list
     *                                       means the whole repository.
     * @param array<string, string> $attributes The attributes the provider handed over. The tower
     *                                           does not interpret them; it keeps them so that the
     *                                           front can show them.
     */
    public function __construct(
        public readonly string $userId,
        public readonly string $displayName,
        public readonly string $role,
        public readonly array $domainIds = [],
        public readonly array $attributes = [],
    ) {
    }

    /**
     * Whether the user may set the visibility (spec 4.2 and 9.3).
     *
     * Only the boss and the top audit may set the visibility rules and the publication flag.
     */
    public function maySetVisibility(): bool
    {
        return $this->role === self::ROLE_BOSS || $this->role === self::ROLE_TOP_AUDITOR;
    }

    /** Whether the user may administer the tower (the registration of the nodes and the tokens). */
    public function mayAdminister(): bool
    {
        return $this->maySetVisibility();
    }
}
