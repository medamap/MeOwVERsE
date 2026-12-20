<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The namespace of the actors of a user (TOWER-M2 design 4.2).
 *
 * The namespace is the front half of the identity of an actor: the identity has the form
 * `actor:{namespace}:{actor_id}`. The namespace is derived from the owner, so that the same
 * actor id under two owners is two different actors (design 4.1 and 4.4).
 *
 * The derivation is deterministic and it is invertible: the namespace of a user is the user id
 * without its `user:` prefix, and the namespace and the user id stand in a one to one
 * relation (design 4.2).
 */
final class ActorNamespace
{
    /** The prefix of the identity of a user. */
    public const USER_PREFIX = 'user:';

    /** The prefix of the identity of an actor. */
    public const ACTOR_PREFIX = 'actor:';

    /** The separator of the elements of a namespace that an actor owns. */
    public const ELEMENT_SEPARATOR = '/';

    /** The least number of characters an actor id holds (TOWER-M2 design 4.1). */
    public const ACTOR_ID_MINIMUM = 1;

    /** The most number of characters an actor id holds (TOWER-M2 design 4.1). */
    public const ACTOR_ID_MAXIMUM = 32;

    /**
     * The namespace of a user id.
     *
     * The namespace is the part of the user id behind the `user:` prefix. A user id that carries
     * no prefix has no namespace: the tower holds no such user id, so the empty namespace is
     * returned and the caller decides what it means.
     *
     * @param string $userId The identity of the user.
     */
    public static function ofUser(string $userId): string
    {
        if (!str_starts_with($userId, self::USER_PREFIX)) {
            return '';
        }
        return substr($userId, strlen(self::USER_PREFIX));
    }

    /**
     * The namespace of the actors an actor owns.
     *
     * The namespace of an actor is its own namespace with the name of the actor appended, and
     * the separator is a slash: a colon is already the separator of an identity, so it is not
     * used here (design 4.2).
     *
     * @param string $actorId The identity of the actor.
     */
    public static function ofActor(string $actorId): string
    {
        $namespace = self::ofActorIdentity($actorId);
        if ($namespace === null) {
            return '';
        }
        $parts = explode(':', $namespace, 2);
        return $parts[1];
    }

    /**
     * The namespace of the identity of an actor, or null when the identity carries none.
     *
     * The form of the identity is `actor:{namespace}:{actor_id}`. The identity of the boss has
     * no namespace: it is the one special form of the design 4.5, and it is the identity
     * `actor:boss`.
     *
     * @param string $actorId The identity of the actor.
     */
    public static function ofActorIdentity(string $actorId): ?string
    {
        if (!str_starts_with($actorId, self::ACTOR_PREFIX)) {
            return null;
        }
        $rest = substr($actorId, strlen(self::ACTOR_PREFIX));
        if (!str_contains($rest, ':')) {
            return null;
        }
        return $rest;
    }

    /**
     * The complete identity of an actor inside a namespace.
     *
     * @param string $namespace The namespace of the owner.
     * @param string $actorId The name of the actor inside the namespace.
     */
    public static function identityOf(string $namespace, string $actorId): string
    {
        return self::ACTOR_PREFIX . $namespace . ':' . $actorId;
    }

    /**
     * Whether a namespace is one the tower accepts.
     *
     * A namespace is a list of slugs, and a slug is `^[a-z0-9][a-z0-9_-]*$` (design 4.2).
     *
     * @param string $namespace The namespace.
     */
    public static function isValid(string $namespace): bool
    {
        if ($namespace === '') {
            return false;
        }
        foreach (explode(self::ELEMENT_SEPARATOR, $namespace) as $element) {
            if (preg_match('/^[a-z0-9][a-z0-9_-]*$/', $element) !== 1) {
                return false;
            }
        }
        return true;
    }

    /**
     * Whether an actor id is one the tower accepts (TOWER-M2 design 4.1).
     *
     * The actor id is the identifier inside the namespace of the owner. It holds lowercase
     * letters, digits, hyphens and underscores, and it is 1 to 32 characters long.
     *
     * @param string $actorId The actor id.
     */
    public static function isValidActorId(string $actorId): bool
    {
        $length = strlen($actorId);
        if ($length < self::ACTOR_ID_MINIMUM || $length > self::ACTOR_ID_MAXIMUM) {
            return false;
        }
        return preg_match('/^[a-z0-9][a-z0-9_-]*$/', $actorId) === 1;
    }
}
