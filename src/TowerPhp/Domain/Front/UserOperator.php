<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The caller of the operations on the users (TOWER-M2 design 8.3).
 *
 * The operations on the users open with two kinds of credential, and the two are not mixed
 * (design 8.3):
 *
 * - the session of a human user. The caller is the user the session belongs to, and the role of
 *   the user decides what the caller may do.
 * - the token of an actor of the machine plane. The caller is the actor the token speaks for.
 *   An actor token carries no role, so only a boss actor may administer the tower
 *   (`ActorRole::mayAdminister()`).
 *
 * The two are tried in turn and the one that went through is recorded. The permission itself is
 * always decided by the role of the front account: a boss session and a boss actor token are
 * treated the same way (design 3.3.1 and 8.3).
 */
final class UserOperator
{
    /** The plane of a caller whose credential is the session of a human user. */
    public const PLANE_FRONT = 'front';

    /** The plane of a caller whose credential is the token of an actor. */
    public const PLANE_ACTOR = 'actor';

    /**
     * @param string $plane One of the PLANE_* constants.
     * @param FrontUser|null $user The user the session belongs to, or null when the caller is an
     *                             actor.
     * @param string $actorId The identity of the actor the token speaks for, or an empty string
     *                        when the caller is a human user.
     */
    private function __construct(
        public readonly string $plane,
        public readonly ?FrontUser $user,
        public readonly string $actorId,
    ) {
    }

    /**
     * The caller whose credential is the session of a human user.
     *
     * @param FrontUser $user The user the session belongs to.
     */
    public static function ofUser(FrontUser $user): self
    {
        return new self(self::PLANE_FRONT, $user, '');
    }

    /**
     * The caller whose credential is the token of an actor.
     *
     * @param string $actorId The identity of the actor the token speaks for.
     */
    public static function ofActor(string $actorId): self
    {
        return new self(self::PLANE_ACTOR, null, $actorId);
    }

    /**
     * The identity of the user behind the caller.
     *
     * The identity is empty when the caller is an actor: an actor token carries no user id.
     */
    public function userId(): string
    {
        return $this->user?->userId ?? '';
    }

    /**
     * The role of the caller.
     *
     * The role of an actor caller is read out of its actor identity. An actor that is not a boss
     * actor carries no role that may administer the tower, so the role of the caller is the one
     * the actor identity names.
     */
    public function role(): string
    {
        if ($this->user !== null) {
            return $this->user->role;
        }
        return \MeOwVERsE\TowerPhp\Domain\Auth\ActorRole::of($this->actorId) ?? '';
    }

    /**
     * Whether the caller may register and administer the users (design 3.5).
     *
     * A human caller may do it when its role is `boss`. An actor caller may do it when it is a
     * boss actor, which is the existing rule of `ActorRole::mayAdminister()` (design 8.3).
     */
    public function mayAdministerUsers(): bool
    {
        if ($this->user !== null) {
            return $this->user->isAdministrator();
        }
        return \MeOwVERsE\TowerPhp\Domain\Auth\ActorRole::mayAdminister($this->actorId);
    }
}
