using System.Globalization;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Tower.Domain;
using Microsoft.Data.Sqlite;

namespace MeOwVERsE.KittenKitten.Tower.Infrastructure;

/// <summary>
/// The store of the client state of the tower, one database file of its own.
/// The state is the watermark the node has applied up to, the entries it holds for sending and the
/// rejections the tower has answered. It is the bookkeeping of the node and not part of the tower
/// protocol, so it lives in a database file of its own under the MewMew folder and the kk schema
/// stays untouched (the schema is at version 27 and this store adds no table to it).
/// The file holds no credential: the actor token is read from the environment by the caller and
/// never reaches this store.
/// </summary>
public sealed class SqliteTowerClientStore : ITowerClientStore
{
    /// <summary>The name of the database file of the client state under the MewMew folder.</summary>
    public const string FileName = "tower-client.db";

    private readonly SqliteConnection _connection;

    /// <summary>
    /// Opens the store of the client state, creating the file when it does not exist.
    /// </summary>
    /// <param name="path">The path of the database file.</param>
    public SqliteTowerClientStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = full }.ToString());
        _connection.Open();
        Migrate();
    }

    /// <summary>
    /// The path of the store of the client state under a MewMew folder.
    /// </summary>
    /// <param name="mewMewRoot">The root of the MewMew folder of the project.</param>
    public static string PathOf(string mewMewRoot) =>
        Path.Combine(Path.GetFullPath(mewMewRoot), FileName);

    /// <summary>
    /// The state of the node about one repository.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    public TowerRepositoryState State(string repository)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        var watermark = WatermarkOf(repository);
        return new TowerRepositoryState(repository, watermark, Held(repository), Rejections(repository));
    }

    /// <summary>
    /// The watermark the node has applied up to for the repository.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    public int WatermarkOf(string repository)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT watermark FROM tower_watermarks WHERE repository = $repository";
        command.Parameters.AddWithValue("$repository", repository);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Moves the watermark of the repository forward. The watermark never moves back.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    /// <param name="watermark">The watermark the node has applied up to.</param>
    public void SetWatermark(string repository, int watermark)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        using var command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO tower_watermarks (repository, watermark) VALUES ($repository, $watermark)
            ON CONFLICT (repository) DO UPDATE SET watermark = MAX(watermark, excluded.watermark)
            """;
        command.Parameters.AddWithValue("$repository", repository);
        command.Parameters.AddWithValue("$watermark", watermark);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Holds an entry for sending. An entry the node already holds keeps the entry it holds, so
    /// that the identity of the entry and its sha256 never change between two sends.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    /// <param name="entry">The entry to hold.</param>
    public void Hold(string repository, TowerHeldEntry entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentNullException.ThrowIfNull(entry);
        using var command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO tower_held_entries (repository, entry_id, kind, ticket_id, payload_json, sha256, created_at)
            VALUES ($repository, $id, $kind, $ticket, $payload, $sha256, $created_at)
            ON CONFLICT (repository, entry_id) DO NOTHING
            """;
        command.Parameters.AddWithValue("$repository", repository);
        command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$kind", entry.Kind);
        command.Parameters.AddWithValue("$ticket", (object?)entry.TicketId ?? DBNull.Value);
        command.Parameters.AddWithValue("$payload", entry.PayloadJson);
        command.Parameters.AddWithValue("$sha256", entry.Sha256);
        command.Parameters.AddWithValue("$created_at", Utc(entry.CreatedAt));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// The entries the node holds for sending, in the order they were created.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    public IReadOnlyList<TowerHeldEntry> Held(string repository)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT entry_id, kind, ticket_id, payload_json, sha256, created_at
            FROM tower_held_entries WHERE repository = $repository ORDER BY created_at, rowid
            """;
        command.Parameters.AddWithValue("$repository", repository);
        using var reader = command.ExecuteReader();
        var entries = new List<TowerHeldEntry>();
        while (reader.Read())
            entries.Add(new(reader.GetString(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3), reader.GetString(4),
                Time(reader.GetString(5))));
        return entries;
    }

    /// <summary>
    /// Drops an entry from the hold. The tower has taken the entry, so the node does not send it
    /// again.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    /// <param name="entryId">The identity of the entry.</param>
    public void Release(string repository, string entryId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM tower_held_entries WHERE repository = $repository AND entry_id = $id";
        command.Parameters.AddWithValue("$repository", repository);
        command.Parameters.AddWithValue("$id", entryId);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Records the answer of the tower to an entry the node pushed.
    /// The note replaces the note of the same entry, so that the operator sees the latest answer.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    /// <param name="rejection">The rejection the tower answered.</param>
    public void Reject(string repository, TowerRejection rejection)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentNullException.ThrowIfNull(rejection);
        using var command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO tower_rejections (repository, entry_id, reason, detail, rejected_at)
            VALUES ($repository, $id, $reason, $detail, $at)
            ON CONFLICT (repository, entry_id) DO UPDATE SET
                reason = excluded.reason, detail = excluded.detail, rejected_at = excluded.rejected_at
            """;
        command.Parameters.AddWithValue("$repository", repository);
        command.Parameters.AddWithValue("$id", rejection.Id);
        command.Parameters.AddWithValue("$reason", rejection.Reason);
        command.Parameters.AddWithValue("$detail", rejection.Detail);
        command.Parameters.AddWithValue("$at", Utc(rejection.RejectedAt));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// The rejections of the repository, in the order they were answered.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    public IReadOnlyList<TowerRejection> Rejections(string repository)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT entry_id, reason, detail, rejected_at FROM tower_rejections
            WHERE repository = $repository ORDER BY rejected_at, rowid
            """;
        command.Parameters.AddWithValue("$repository", repository);
        using var reader = command.ExecuteReader();
        var rejections = new List<TowerRejection>();
        while (reader.Read())
            rejections.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                Time(reader.GetString(3))));
        return rejections;
    }

    /// <summary>
    /// Removes the note of an entry that the tower has taken. The note of an entry that is still
    /// held stays, so that the operator sees why it is held.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    /// <param name="entryId">The identity of the entry.</param>
    public void ClearRejection(string repository, string entryId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM tower_rejections WHERE repository = $repository AND entry_id = $id";
        command.Parameters.AddWithValue("$repository", repository);
        command.Parameters.AddWithValue("$id", entryId);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Applies an entry of the tower into the local replica of the node.
    /// The replica holds the entries the node has taken, in watermark order. An entry that the
    /// replica already holds keeps the watermark it has, so that an application that runs twice
    /// changes nothing.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    /// <param name="entry">The entry of the tower.</param>
    public void Apply(string repository, TowerEntry entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentNullException.ThrowIfNull(entry);
        using var command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO tower_replica_entries (repository, entry_id, watermark, kind, ticket_id, payload_json, sha256)
            VALUES ($repository, $id, $watermark, $kind, $ticket, $payload, $sha256)
            ON CONFLICT (repository, entry_id) DO UPDATE SET
                watermark = excluded.watermark, kind = excluded.kind, ticket_id = excluded.ticket_id,
                payload_json = excluded.payload_json, sha256 = excluded.sha256
            """;
        command.Parameters.AddWithValue("$repository", repository);
        command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$watermark", (object?)entry.Watermark ?? DBNull.Value);
        command.Parameters.AddWithValue("$kind", entry.Kind);
        command.Parameters.AddWithValue("$ticket", (object?)entry.TicketId ?? DBNull.Value);
        command.Parameters.AddWithValue("$payload", CanonicalJson.Serialize(entry.Payload));
        command.Parameters.AddWithValue("$sha256", entry.Sha256);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// The entries the local replica of the node holds, in watermark order.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    public IReadOnlyList<TowerReplicaEntry> Replica(string repository)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT entry_id, watermark, kind, ticket_id, payload_json, sha256 FROM tower_replica_entries
            WHERE repository = $repository ORDER BY watermark, entry_id
            """;
        command.Parameters.AddWithValue("$repository", repository);
        using var reader = command.ExecuteReader();
        var entries = new List<TowerReplicaEntry>();
        while (reader.Read())
            entries.Add(new(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt32(1),
                reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetString(4),
                reader.GetString(5)));
        return entries;
    }

    /// <summary>
    /// Creates the tables of the store. The schema of this store is its own: it is not the kk
    /// schema and it never becomes a part of it.
    /// </summary>
    private void Migrate()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS tower_watermarks (
                repository TEXT PRIMARY KEY NOT NULL, watermark INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS tower_held_entries (
                repository TEXT NOT NULL, entry_id TEXT NOT NULL, kind TEXT NOT NULL, ticket_id TEXT,
                payload_json TEXT NOT NULL, sha256 TEXT NOT NULL, created_at TEXT NOT NULL,
                PRIMARY KEY (repository, entry_id));
            CREATE TABLE IF NOT EXISTS tower_rejections (
                repository TEXT NOT NULL, entry_id TEXT NOT NULL, reason TEXT NOT NULL, detail TEXT NOT NULL,
                rejected_at TEXT NOT NULL, PRIMARY KEY (repository, entry_id));
            CREATE TABLE IF NOT EXISTS tower_replica_entries (
                repository TEXT NOT NULL, entry_id TEXT NOT NULL, watermark INTEGER, kind TEXT NOT NULL,
                ticket_id TEXT, payload_json TEXT NOT NULL, sha256 TEXT NOT NULL,
                PRIMARY KEY (repository, entry_id));
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>Writes an instant in the format the store reads it back.</summary>
    private static string Utc(DateTimeOffset value) =>
        value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Reads an instant the store wrote.</summary>
    private static DateTimeOffset Time(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    /// <summary>Closes the store.</summary>
    public void Dispose() => _connection.Dispose();
}
