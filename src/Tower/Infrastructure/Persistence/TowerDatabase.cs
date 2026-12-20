using Microsoft.Data.Sqlite;

namespace MeOwVERsE.Tower.Infrastructure.Persistence;

/// <summary>
/// The SQLite database of the tower (spec 6).
/// The tower holds its state in a SQLite database. The schema follows the table plan of the base
/// specification 6.2 with the extensions the domain design asks for: the domain attribution of
/// the entries and the scope of the repository descriptor.
/// The backend is behind a boundary, so the PostgreSQL implementation can replace it later
/// without touching the domain (spec 6.3).
/// </summary>
public sealed class TowerDatabase : IDisposable
{
    private readonly SqliteConnection _connection;

    /// <summary>
    /// Opens the database and creates the schema when it is missing.
    /// </summary>
    /// <param name="path">The path of the database file. The special value :memory: keeps the
    /// database in memory, which the tests use.</param>
    public TowerDatabase(string path)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate };
        _connection = new SqliteConnection(builder.ToString());
        _connection.Open();

        Execute("PRAGMA foreign_keys = ON;");
        Execute("PRAGMA journal_mode = WAL;");
        Migrate();
    }

    /// <summary>The connection to the database.</summary>
    public SqliteConnection Connection() => _connection;

    /// <summary>
    /// Runs a callable inside a transaction. The call is atomic with respect to the other
    /// writers of the same database.
    /// </summary>
    /// <typeparam name="T">The type of the result of the work.</typeparam>
    /// <param name="work">The work to run.</param>
    public T Transaction<T>(Func<T> work) => Run(work, deferred: true);

    /// <summary>
    /// Runs a callable inside a transaction that takes the write lock at its start.
    /// A deferred transaction takes the write lock at its first write, so a read that happens
    /// before that write does not keep the other writers out. The select-and-lease of a work item
    /// has to be the other kind: the candidate is read and the lease of it is written, and a
    /// second writer that reads the same candidate in between would claim the same work item.
    /// The immediate transaction takes the write lock before the read, so the second writer waits
    /// for the first one to finish and then reads the state the first one left behind.
    /// </summary>
    /// <typeparam name="T">The type of the result of the work.</typeparam>
    /// <param name="work">The work to run.</param>
    public T ImmediateTransaction<T>(Func<T> work) => Run(work, deferred: false);

    /// <summary>
    /// Runs a callable inside a transaction.
    /// </summary>
    /// <typeparam name="T">The type of the result of the work.</typeparam>
    /// <param name="work">The work to run.</param>
    /// <param name="deferred">Whether the transaction takes the write lock at its first write.</param>
    private T Run<T>(Func<T> work, bool deferred)
    {
        // The tower is a single writer of its own database, so the transaction is always owned
        // here. A nested call joins the transaction of the caller instead of starting a new one.
        if (_owner is not null) return work();

        // The deferred flag of the transaction decides how the transaction starts: a deferred
        // transaction begins with BEGIN DEFERRED and takes the write lock at its first write, an
        // immediate one begins with BEGIN IMMEDIATE and takes the write lock at its start.
        using var transaction = _connection.BeginTransaction(deferred);
        _owner = transaction;
        try
        {
            var result = work();
            transaction.Commit();
            return result;
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
        finally
        {
            _owner = null;
        }
    }

    /// <summary>The transaction the tower is inside, when it is inside one.</summary>
    private SqliteTransaction? _owner;

    /// <summary>
    /// Runs a statement that carries no parameter.
    /// </summary>
    public void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Closes the connection.</summary>
    public void Dispose() => _connection.Dispose();

    /// <summary>
    /// Creates the schema when it is missing.
    /// </summary>
    private void Migrate()
    {
        Execute(
            """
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
                id                        INTEGER PRIMARY KEY,
                administrator_registered_at TEXT,
                bootstrap_used_at         TEXT
            );
            """);

        AddStageColumnToTheFrontAccounts();
        AddProfileColumnsToTheFrontAccounts();
    }

    /// <summary>
    /// Adds the column of the stage to the accounts of the front when it is missing.
    ///
    /// The `CREATE TABLE IF NOT EXISTS` above does not touch a table that is already there: a
    /// database that was made before the stage existed keeps its own shape, and the column of the
    /// stage is added to it here. The rows that are already there keep their value, and a row
    /// without a stage is the stage 1.
    ///
    /// The migration runs every time the tower starts, and it is a no-op once the column is there.
    /// </summary>
    private void AddStageColumnToTheFrontAccounts()
    {
        var columns = ColumnsOf("front_accounts");
        if (columns.Count == 0 || columns.Contains("stage"))
        {
            // The table is not there yet (it is made by the migration above), or the column is
            // already there.
            return;
        }
        Execute("ALTER TABLE front_accounts ADD COLUMN stage TEXT");
    }

    /// <summary>
    /// Adds the columns of the profile to the accounts of the front when they are missing.
    ///
    /// The `CREATE TABLE IF NOT EXISTS` above does not touch a table that is already there: a
    /// database that was made before the profile columns existed keeps its own shape, and the
    /// columns are added to it here (TOWER-M2 design 5.2). The rows that are already there keep
    /// their value: a row without a bio is the user without a bio, and a row without a locale is
    /// the user that reads the front in Japanese.
    ///
    /// The migration runs every time the tower starts, and it is a no-op once the columns are
    /// there.
    /// </summary>
    private void AddProfileColumnsToTheFrontAccounts()
    {
        var columns = ColumnsOf("front_accounts");
        if (columns.Count == 0)
        {
            // The table is not there yet (it is made by the migration above).
            return;
        }
        var missing = new (string Name, string Definition)[]
        {
            ("bio", "bio TEXT NOT NULL DEFAULT ''"),
            ("icon_id", "icon_id TEXT"),
            ("locale", "locale TEXT NOT NULL DEFAULT 'ja'"),
            ("created_at", "created_at TEXT")
        };
        foreach (var (name, definition) in missing)
        {
            if (!columns.Contains(name))
            {
                Execute($"ALTER TABLE front_accounts ADD COLUMN {definition}");
            }
        }
    }

    /// <summary>
    /// The names of the columns of a table, or an empty list when the table is not there.
    /// </summary>
    /// <param name="table">The name of the table.</param>
    private List<string> ColumnsOf(string table)
    {
        var columns = new List<string>();
        using var command = _connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info('{table}')";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            columns.Add(reader.GetString(reader.GetOrdinal("name")));
        }
        return columns;
    }
}
