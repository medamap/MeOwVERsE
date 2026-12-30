<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Auth;

/**
 * The role of an actor, read out of its actor identity (spec 4.2, spec 9.3).
 *
 * The actor identity of the tower has the form actor:{role}:{name}. The role is the second part
 * of it, so the tower can tell who may do what without a table of permissions: the permission
 * table of the spec 4.2 names the roles that may set the visibility and the roles that may
 * administer the tower.
 *
 * The rules are the ones the spec 4.2 fixes:
 *
 * - the publication flag and the visibility rules may be set by the boss and by the top audit
 *   only,
 * - the registration and the revocation of the nodes may be done by the boss and by the top audit
 *   only.
 *
 * The details of the table that the spec does not fix (which role may move which state) stay
 * undecided, as the spec 13 item 6 says.
 */
final class ActorRole
{
    /** The role of the boss. It takes the final decisions. */
    public const BOSS = 'boss';

    /** The role of the top auditor. It is the auditor of the whole repository. */
    public const TOP_AUDITOR = 'top-auditor';

    /** The role of an auditor of a domain. */
    public const AUDITOR = 'auditor';

    /** The role of an operator. It runs the work. */
    public const OPERATOR = 'operator';

    /** The role of a worker. It does the work. */
    public const WORKER = 'worker';

    /**
     * The prefix of an actor identity.
     */
    public const PREFIX = 'actor:';

    /**
     * The role of an actor identity, or null when the identity carries no role the tower knows.
     *
     * @param string $actorId The actor identity.
     */
    public static function of(string $actorId): ?string
    {
        if (!str_starts_with($actorId, self::PREFIX)) {
            return null;
        }
        $rest = substr($actorId, strlen(self::PREFIX));
        $parts = explode(':', $rest, 2);
        $role = $parts[0];
        return match ($role) {
            self::BOSS, self::AUDITOR, self::OPERATOR, self::WORKER => $role,
            'top-auditor', 'top_auditor' => self::TOP_AUDITOR,
            default => null,
        };
    }

    /**
     * Whether the actor may set the visibility (spec 4.2 and 9.3).
     *
     * @param string $actorId The actor identity.
     */
    public static function maySetVisibility(string $actorId): bool
    {
        $role = self::of($actorId);
        return $role === self::BOSS || $role === self::TOP_AUDITOR;
    }

    /**
     * Whether the actor may administer the tower (spec 4.2 and 5.3).
     *
     * @param string $actorId The actor identity.
     */
    public static function mayAdminister(string $actorId): bool
    {
        return self::maySetVisibility($actorId);
    }
}
