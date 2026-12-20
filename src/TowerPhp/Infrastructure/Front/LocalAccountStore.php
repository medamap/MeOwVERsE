<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Front;

use MeOwVERsE\TowerPhp\Infrastructure\Persistence\TowerDatabase;

/**
 * The store of the local accounts of the front and of their sessions (spec 5.5).
 *
 * The store is the local provider's own persistence. It is not part of the authentication
 * provider boundary: a provider that talks to an identity provider of the company keeps its
 * accounts and its sessions there, and the tower holds nothing.
 *
 * The store holds the hash of the password and never the password itself. A session holds the
 * hash of its token and never the token itself, exactly like the actor tokens of the nodes do
 * (spec 5.2).
 */
final class LocalAccountStore
{
    public function __construct(private readonly TowerDatabase $database)
    {
    }

    /**
     * The accounts of the tower, keyed by their user name.
     *
     * @return array<string, LocalAccount>
     */
    public function all(): array
    {
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM front_accounts ORDER BY user_name'
        );
        $statement->execute();
        $accounts = [];
        foreach ($statement->fetchAll() as $row) {
            $account = new LocalAccount(
                (string) $row['user_id'],
                (string) $row['user_name'],
                (string) $row['password_hash'],
                (string) $row['display_name'],
                (string) $row['role'],
                self::decodeList((string) $row['domain_ids']),
                self::stageOf($row),
                self::bioOf($row),
                self::iconIdOf($row),
                self::localeOf($row),
                self::createdAtOf($row),
            );
            $accounts[$account->userName] = $account;
        }
        return $accounts;
    }

    /**
     * The account of a user name, or null when the tower does not hold it.
     */
    public function find(string $userName): ?LocalAccount
    {
        return $this->all()[$userName] ?? null;
    }

    /**
     * Adds an account, or replaces the one that carries the same user name.
     *
     * @param LocalAccount $account The account.
     */
    public function save(LocalAccount $account): void
    {
        $this->database->connection()->prepare(
            'INSERT INTO front_accounts
                (user_id, user_name, password_hash, display_name, role, domain_ids, stage,
                 bio, icon_id, locale, created_at)
             VALUES (:user_id, :user_name, :password_hash, :display_name, :role, :domain_ids, :stage,
                 :bio, :icon_id, :locale, :created_at)
             ON CONFLICT (user_name) DO UPDATE SET
                user_id = excluded.user_id,
                password_hash = excluded.password_hash,
                display_name = excluded.display_name,
                role = excluded.role,
                domain_ids = excluded.domain_ids,
                stage = excluded.stage,
                bio = excluded.bio,
                icon_id = excluded.icon_id,
                locale = excluded.locale'
        )->execute([
            ':user_id' => $account->userId,
            ':user_name' => $account->userName,
            ':password_hash' => $account->passwordHash,
            ':display_name' => $account->displayName,
            ':role' => $account->role,
            ':domain_ids' => json_encode($account->domainIds),
            ':stage' => $account->stage,
            ':bio' => $account->bio,
            ':icon_id' => $account->iconId,
            ':locale' => $account->locale,
            ':created_at' => $account->createdAt,
        ]);
    }

    /**
     * Deletes an account and takes its sessions away with it.
     *
     * The sessions of a deleted user are all lost: the rows of the sessions of the user are
     * deleted, and there is no way back. A user that is registered again is a different user
     * (TOWER-M2 design 3.3.5 and 8.7).
     *
     * @param string $userId The identity of the user.
     */
    public function delete(string $userId): void
    {
        $this->database->connection()->prepare(
            'DELETE FROM front_sessions WHERE user_id = :user_id'
        )->execute([':user_id' => $userId]);
        $this->database->connection()->prepare(
            'DELETE FROM front_accounts WHERE user_id = :user_id'
        )->execute([':user_id' => $userId]);
    }

    /**
     * Opens a session for a user and returns the token of the session.
     *
     * The token is a random value of 32 bytes. The store keeps only its hash, so that a leak of
     * the table does not hand the sessions over. The value is returned once, to the caller that
     * opened the session.
     *
     * @param string $userId The identity of the user.
     *
     * @return string The token of the session.
     */
    public function openSession(string $userId): string
    {
        $token = bin2hex(random_bytes(32));
        $this->database->connection()->prepare(
            'INSERT INTO front_sessions (token_hash, user_id, expires_at)
             VALUES (:token_hash, :user_id, :expires_at)'
        )->execute([
            ':token_hash' => hash('sha256', $token),
            ':user_id' => $userId,
            ':expires_at' => gmdate('Y-m-d\TH:i:s\Z', time() + LocalAccountProvider::SESSION_SECONDS),
        ]);
        return $token;
    }

    /**
     * Opens a session for a user with a token the caller names.
     *
     * The seeding of the tower uses it, so that the conformance harness can drive the front
     * without a sign in of its own. The tower still keeps only the hash of the token.
     *
     * @param string $userId The identity of the user.
     * @param string $token The token of the session.
     */
    public function openSessionWithToken(string $userId, string $token): void
    {
        $this->database->connection()->prepare(
            'INSERT INTO front_sessions (token_hash, user_id, expires_at)
             VALUES (:token_hash, :user_id, :expires_at)
             ON CONFLICT (token_hash) DO UPDATE SET
                user_id = excluded.user_id,
                expires_at = excluded.expires_at'
        )->execute([
            ':token_hash' => hash('sha256', $token),
            ':user_id' => $userId,
            ':expires_at' => gmdate('Y-m-d\TH:i:s\Z', time() + LocalAccountProvider::SESSION_SECONDS),
        ]);
    }

    /**
     * The identity of the user a session token belongs to, or null when the token is unknown or
     * expired.
     *
     * @param string $token The token of the session.
     */
    public function userOfSession(string $token): ?string
    {
        $statement = $this->database->connection()->prepare(
            'SELECT user_id FROM front_sessions WHERE token_hash = :hash AND expires_at > :now'
        );
        $statement->execute([
            ':hash' => hash('sha256', $token),
            ':now' => gmdate('Y-m-d\TH:i:s\Z'),
        ]);
        $value = $statement->fetchColumn();
        return $value === false ? null : (string) $value;
    }

    /**
     * The stage of a row of the accounts, or null when the row carries none.
     *
     * The stage is a text column, and a row that was written before the stage existed has none:
     * the account without a stage is the stage 1 (TOWER-11-DISCLOSURE-STAGES design 3.1).
     *
     * @param array<string, mixed> $row The row of the table.
     */
    private static function stageOf(array $row): ?string
    {
        if (!array_key_exists('stage', $row)) {
            return null;
        }
        $value = $row['stage'];
        if (!is_string($value)) {
            return null;
        }
        $value = trim($value);
        return $value === '' ? null : $value;
    }

    /**
     * Decodes a list of strings the store keeps as JSON.
     *
     * @return array<int, string>
     */
    private static function decodeList(string $json): array
    {
        $decoded = json_decode($json, true);
        if (!is_array($decoded)) {
            return [];
        }
        $values = [];
        foreach ($decoded as $value) {
            if (is_string($value)) {
                $values[] = $value;
            }
        }
        return $values;
    }

    /**
     * The bio of a row of the accounts, or the empty string when the row carries none.
     *
     * The bio is a text column, and a row that was written before the bio existed has none: the
     * user without a bio is the empty string (TOWER-M2 design 5.2).
     *
     * @param array<string, mixed> $row The row of the table.
     */
    private static function bioOf(array $row): string
    {
        $value = $row['bio'] ?? null;
        return is_string($value) ? $value : '';
    }

    /**
     * The icon of a row of the accounts, or null when the row carries none.
     *
     * The icon is a text column, and a row that was written before the icon existed has none: the
     * user without an icon is null (TOWER-M2 design 5.2).
     *
     * @param array<string, mixed> $row The row of the table.
     */
    private static function iconIdOf(array $row): ?string
    {
        $value = $row['icon_id'] ?? null;
        return is_string($value) ? $value : null;
    }

    /**
     * The locale of a row of the accounts, or the default language when the row carries none.
     *
     * The locale is a text column, and a row that was written before the locale existed has none:
     * the user reads the front in Japanese until the user changes the locale (TOWER-M2 design 5.2).
     *
     * @param array<string, mixed> $row The row of the table.
     */
    private static function localeOf(array $row): string
    {
        $value = $row['locale'] ?? null;
        if (!is_string($value) || $value === '') {
            return 'ja';
        }
        return $value;
    }

    /**
     * The registration time of a row of the accounts, or null when the row carries none.
     *
     * The registration time is a text column, and a row that was written before it was kept has
     * none (TOWER-M2 design 5.2).
     *
     * @param array<string, mixed> $row The row of the table.
     */
    private static function createdAtOf(array $row): ?string
    {
        $value = $row['created_at'] ?? null;
        return is_string($value) ? $value : null;
    }
}
