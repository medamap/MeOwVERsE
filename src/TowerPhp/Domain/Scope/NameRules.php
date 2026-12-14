<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Scope;

/**
 * The name rules of the domain tree (domain design 3.3).
 *
 * The slug grammar is ^[a-z0-9][a-z0-9-]*$. The word api is reserved. Under one node a child
 * domain slug and a milestone slug may not be the same string. The display name is free and is
 * never an identity.
 */
final class NameRules
{
    /** The slug that may not be used because it is the API entry of the URL structure. */
    public const RESERVED_SLUG = 'api';

    /** Whether the slug matches the grammar. */
    public static function isValidSlug(string $slug): bool
    {
        return preg_match('/^[a-z0-9][a-z0-9-]*$/', $slug) === 1;
    }

    /** Whether the slug is reserved and therefore may not be registered. */
    public static function isReserved(string $slug): bool
    {
        return $slug === self::RESERVED_SLUG;
    }

    /**
     * Whether a slug collides with a name that is already used under the same node.
     *
     * The caller supplies the names that are already registered under the parent node. The
     * caller decides what "under the same node" means for the kind, because a milestone belongs
     * to a domain and a child domain belongs to its parent.
     *
     * @param array<string, true> $usedSlugs The slugs already used under the parent node.
     */
    public static function conflicts(array $usedSlugs, string $slug): bool
    {
        return isset($usedSlugs[$slug]);
    }
}
