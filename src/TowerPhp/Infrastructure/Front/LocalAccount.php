<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Front;

/**
 * A local account of the front (spec 5.5).
 *
 * The account is the first provider of the front authentication: a user name, the hash of the
 * password, the role and the domains the user is responsible for.
 *
 * The account holds no plain password. It holds the hash of the password, and the comparison is
 * made in constant time so that a probe cannot learn the hash by its timing.
 */
final class LocalAccount
{
    /**
     * @param string $userId The identity of the user inside the tower.
     * @param string $userName The name the user logs in with.
     * @param string $passwordHash The hash of the password.
     * @param string $displayName The name the front shows for the user.
     * @param string $role The role of the user.
     * @param array<int, string> $domainIds The domains the user is responsible for.
     * @param string|null $stage The stage of the account (TOWER-11-DISCLOSURE-STAGES). It is
     *                            `'1'`, `'2'` or `'3'`, and null is the stage 1: the account
     *                            without a stage is the stage 1.
     * @param string $bio The self introduction of the user (TOWER-M2 design 5.1). It holds at
     *                    most 500 characters, and the empty string is the user without a bio.
     * @param string|null $iconId The icon the user picked (TOWER-M2 design 5.1). It is null until
     *                            the user picks one, and this ticket only prepares the column.
     * @param string $locale The language tag the user reads the front in (TOWER-M2 design 5.1).
     *                       It is `'ja'` until the user changes it.
     * @param string|null $createdAt The time the account was registered (TOWER-M2 design 5.2). It
     *                               is null for the accounts that were made before it was kept.
     */
    public function __construct(
        public readonly string $userId,
        public readonly string $userName,
        public readonly string $passwordHash,
        public readonly string $displayName,
        public readonly string $role,
        public readonly array $domainIds = [],
        public readonly ?string $stage = null,
        public readonly string $bio = '',
        public readonly ?string $iconId = null,
        public readonly string $locale = 'ja',
        public readonly ?string $createdAt = null,
    ) {
    }

    /**
     * The hash of a password, in the form the accounts store.
     *
     * The form is a salted digest: the salt is a random value of 16 bytes, and the digest is the
     * SHA-256 of the salt, the password and the salt again. The salt is stored with the digest,
     * so that two accounts with the same password do not share a digest.
     *
     * @param string $password The password.
     */
    public static function hashPassword(string $password): string
    {
        $salt = bin2hex(random_bytes(16));
        return $salt . ':' . hash('sha256', $salt . $password . $salt);
    }

    /**
     * Whether the password is the one of the account.
     *
     * The comparison is in constant time, so that the answer does not depend on how many
     * characters of the digest matched.
     *
     * @param string $password The password to check.
     */
    public function matches(string $password): bool
    {
        $parts = explode(':', $this->passwordHash, 2);
        if (count($parts) !== 2) {
            return false;
        }
        $expected = hash('sha256', $parts[0] . $password . $parts[0]);
        return hash_equals($expected, $parts[1]);
    }
}
