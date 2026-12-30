<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Persistence;

use PDO;

/**
 * The SQLite database of the tower (spec 6).
 *
 * The tower holds its state in a SQLite database. The schema follows the table plan of the base
 * specification 6.2 with the extensions the domain design asks for: the domain attribution of
 * the entries and the scope of the repository descriptor.
 *
 * The backend is behind a boundary, so the PostgreSQL implementation can replace it later
 * without touching the domain (spec 6.3).
 */
final class TowerDatabase
{
    private PDO $connection;

    /**
     * @param string $path The path of the database file. The special value :memory: keeps the
     *                     database in memory, which the tests use.
     */
    public function __construct(private readonly string $path)
    {
        $this->connection = new PDO('sqlite:' . $path, null, null, [
            PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION,
            PDO::ATTR_DEFAULT_FETCH_MODE => PDO::FETCH_ASSOC,
        ]);
        $this->connection->exec('PRAGMA foreign_keys = ON;');
        $this->connection->exec('PRAGMA journal_mode = WAL;');
        $this->migrate();
    }

    /** The connection to the database. */
    public function connection(): PDO
    {
        return $this->connection;
    }

    /**
     * Runs a callable inside a transaction. The call is atomic with respect to the other
     * writers of the same database.
     *
     * @template T
     * @param callable(): T $work The work to run.
     *
     * @return T The result of the work.
     */
    public function transaction(callable $work): mixed
    {
        return $this->run($work, false);
    }

    /**
     * Runs a callable inside a transaction that takes the write lock at its start.
     *
     * A deferred transaction takes the write lock at its first write, so a read that happens
     * before that write does not keep the other writers out. The select-and-lease of a work item
     * has to be the other kind: the candidate is read and the lease of it is written, and a
     * second writer that reads the same candidate in between would claim the same work item.
     * The immediate transaction takes the write lock before the read, so the second writer waits
     * for the first one to finish and then reads the state the first one left behind.
     *
     * @template T
     * @param callable(): T $work The work to run.
     *
     * @return T The result of the work.
     */
    public function immediateTransaction(callable $work): mixed
    {
        return $this->run($work, true);
    }

    /**
     * Runs a callable inside a transaction.
     *
     * @template T
     * @param callable(): T $work The work to run.
     * @param bool $immediate Whether the transaction takes the write lock at its start.
     *
     * @return T The result of the work.
     */
    private function run(callable $work, bool $immediate): mixed
    {
        $owner = !$this->connection->inTransaction();
        if ($owner) {
            if ($immediate) {
                // exec() binds no parameter, and the statement of the immediate transaction has
                // none: the keyword itself is the whole statement.
                $this->connection->exec('BEGIN IMMEDIATE');
            } else {
                $this->connection->beginTransaction();
            }
        }
        try {
            $result = $work();
            if ($owner) {
                $this->connection->commit();
            }
            return $result;
        } catch (\Throwable $failure) {
            if ($owner && $this->connection->inTransaction()) {
                $this->connection->rollBack();
            }
            throw $failure;
        }
    }

    /**
     * Creates the schema when it is missing.
     */
    private function migrate(): void
    {
        $this->connection->exec(
            <<<'SQL'
            CREATE TABLE IF NOT EXISTS repositories (
                name                TEXT PRIMARY KEY,
                display_name        TEXT NOT NULL,
                scope_domain_ids    TEXT NOT NULL,
                authority_domain_ids TEXT NOT NULL,
                protocol_versions   TEXT NOT NULL,
                parent_repository   TEXT,
                created_by          TEXT NOT NULL,
                created_at          TEXT NOT NULL,
                head_watermark      INTEGER NOT NULL DEFAULT 0,
                claim_epoch         INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS entries (
                repository   TEXT NOT NULL,
                id           TEXT NOT NULL,
                watermark    INTEGER NOT NULL,
                kind         TEXT NOT NULL,
                ticket_id    TEXT,
                actor_id     TEXT,
                created_at   TEXT,
                payload      TEXT NOT NULL,
                sha256       TEXT NOT NULL,
                domain_id    TEXT,
                PRIMARY KEY (repository, id)
            );

            CREATE INDEX IF NOT EXISTS entries_by_watermark
                ON entries (repository, watermark);

            -- The index the content idempotency reads (TOWER-9-REPUBLISH design 12). The lookup
            -- narrows the rows down with the repository, the kind, the domain id, the ticket id
            -- and the content hash. The slug of a milestone is not a column of its own, so the
            -- rows the index narrows down are read and the slug is compared out of their payload.
            --
            -- The index holds no data of its own: adding it changes no row of the ledger and no
            -- answer of the tower. The migration of a database that already holds entries is the
            -- creation of the index alone (docs/tower/deploy-sakura.md).
            CREATE INDEX IF NOT EXISTS entries_by_identity
                ON entries (repository, kind, domain_id, ticket_id, sha256);

            CREATE TABLE IF NOT EXISTS domain_nodes (
                repository           TEXT NOT NULL,
                domain_id            TEXT NOT NULL,
                parent_domain_id     TEXT,
                slug                 TEXT NOT NULL,
                display_name         TEXT NOT NULL,
                state                TEXT NOT NULL,
                authority_repository TEXT NOT NULL,
                PRIMARY KEY (repository, domain_id)
            );

            CREATE TABLE IF NOT EXISTS ticket_domains (
                repository TEXT NOT NULL,
                ticket_id  TEXT NOT NULL,
                domain_id  TEXT NOT NULL,
                version    INTEGER NOT NULL DEFAULT 1,
                claim_epoch INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (repository, ticket_id)
            );

            CREATE TABLE IF NOT EXISTS names (
                repository  TEXT NOT NULL,
                parent_id   TEXT NOT NULL,
                slug        TEXT NOT NULL,
                kind        TEXT NOT NULL,
                PRIMARY KEY (repository, parent_id, slug, kind)
            );

            CREATE TABLE IF NOT EXISTS nodes (
                node_id         TEXT PRIMARY KEY,
                actor_id        TEXT NOT NULL,
                machine         TEXT NOT NULL,
                scope_domain_ids TEXT NOT NULL,
                state           TEXT NOT NULL,
                last_seen       TEXT
            );

            CREATE TABLE IF NOT EXISTS actor_tokens (
                token_hash TEXT PRIMARY KEY,
                actor_id   TEXT NOT NULL,
                node_id    TEXT NOT NULL,
                expires_at TEXT NOT NULL,
                revoked    INTEGER NOT NULL DEFAULT 0
            );

            CREATE INDEX IF NOT EXISTS actor_tokens_by_node ON actor_tokens (node_id);

            CREATE TABLE IF NOT EXISTS leases (
                repository    TEXT NOT NULL,
                queue_item_id TEXT NOT NULL,
                claimed_by    TEXT NOT NULL,
                claim_epoch   INTEGER NOT NULL,
                expires_at    TEXT NOT NULL,
                claim_entry_id TEXT,
                state         TEXT NOT NULL DEFAULT 'active',
                PRIMARY KEY (repository, queue_item_id)
            );

            CREATE TABLE IF NOT EXISTS visibility_rules (
                repository TEXT NOT NULL,
                ordinal    INTEGER NOT NULL,
                subject_type TEXT NOT NULL,
                subject_value TEXT NOT NULL,
                value      TEXT NOT NULL,
                PRIMARY KEY (repository, ordinal)
            );

            CREATE TABLE IF NOT EXISTS front_accounts (
                user_id       TEXT PRIMARY KEY,
                user_name     TEXT NOT NULL UNIQUE,
                password_hash TEXT NOT NULL,
                display_name  TEXT NOT NULL,
                role          TEXT NOT NULL,
                domain_ids    TEXT NOT NULL DEFAULT '[]',
                stage         TEXT,
                bio           TEXT NOT NULL DEFAULT '',
                icon_id       TEXT,
                locale        TEXT NOT NULL DEFAULT 'ja',
                created_at    TEXT
            );

            CREATE TABLE IF NOT EXISTS front_sessions (
                token_hash TEXT PRIMARY KEY,
                user_id    TEXT NOT NULL,
                expires_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS tower_bootstrap_state (
                id                       INTEGER PRIMARY KEY,
                administrator_registered_at TEXT,
                bootstrap_used_at        TEXT
            );
            SQL
        );

        $this->addStageColumnToTheFrontAccounts();
        $this->addProfileColumnsToTheFrontAccounts();
    }

    /**
     * Adds the column of the stage to the accounts of the front when it is missing.
     *
     * The `CREATE TABLE IF NOT EXISTS` above does not touch a table that is already there: a
     * database that was made before the stage existed keeps its own shape, and the column of the
     * stage is added to it here. The rows that are already there keep their value, and a row
     * without a stage is the stage 1.
     *
     * The migration runs every time the tower starts, and it is a no-op once the column is there.
     */
    private function addStageColumnToTheFrontAccounts(): void
    {
        $statement = $this->connection->prepare("PRAGMA table_info('front_accounts')");
        $statement->execute();
        $columns = [];
        foreach ($statement->fetchAll() as $row) {
            $columns[] = (string) $row['name'];
        }
        if ($columns === [] || in_array('stage', $columns, true)) {
            // The table is not there yet (it is made by the migration above), or the column is
            // already there.
            return;
        }
        $this->connection->exec("ALTER TABLE front_accounts ADD COLUMN stage TEXT");
    }

    /**
     * Adds the columns of the profile to the accounts of the front when they are missing.
     *
     * The `CREATE TABLE IF NOT EXISTS` above does not touch a table that is already there: a
     * database that was made before the profile columns existed keeps its own shape, and the
     * columns are added to it here (TOWER-M2 design 5.2). The rows that are already there keep
     * their value: a row without a bio is the user without a bio, and a row without a locale is
     * the user that reads the front in Japanese.
     *
     * The migration runs every time the tower starts, and it is a no-op once the columns are
     * there.
     */
    private function addProfileColumnsToTheFrontAccounts(): void
    {
        $statement = $this->connection->prepare("PRAGMA table_info('front_accounts')");
        $statement->execute();
        $columns = [];
        foreach ($statement->fetchAll() as $row) {
            $columns[] = (string) $row['name'];
        }
        if ($columns === []) {
            // The table is not there yet (it is made by the migration above).
            return;
        }
        $missing = [
            'bio' => "bio TEXT NOT NULL DEFAULT ''",
            'icon_id' => 'icon_id TEXT',
            'locale' => "locale TEXT NOT NULL DEFAULT 'ja'",
            'created_at' => 'created_at TEXT',
        ];
        foreach ($missing as $name => $definition) {
            if (!in_array($name, $columns, true)) {
                $this->connection->exec("ALTER TABLE front_accounts ADD COLUMN {$definition}");
            }
        }
    }
}
