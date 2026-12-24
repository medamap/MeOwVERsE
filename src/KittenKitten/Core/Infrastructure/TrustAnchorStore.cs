using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

// No DB writes, migrations, event generation, recovery or Git operations.
public sealed class TrustAnchorStore(string connectionString, string workspace)
{
    public sealed record Finding(string Code, string Subject, string Evidence, bool Warning = false);
    public sealed record Configuration(string ProjectId, long Epoch, long Format, long LatestSeq = 0);
    public sealed record RowProof(string Key, string Digest);
    public sealed record TableProof(string Name, string[] Columns, long Count, string Root, RowProof[] Keys, string? TailId, string? TailHash);
    public sealed record Generation(string Domain, string ProjectId, long Epoch, long Format, long Seq,
        string PrevAnchorDigest, string CreatedAt, long SchemaVersion, TableProof[] Tables, string AnchorDigest);
    public sealed record Projection(string ProjectionFormat, string Domain, string ProjectId, long Epoch,
        long Format, long Seq, string AnchorDigest);
    private sealed record Definition(string Name, string Columns, string Order, int KeyLength = 1, bool Ordered = false,
        string? LegacyColumns = null, long LegacySchemaBelow = 0);
    private static readonly Definition[] Definitions =
    [
        new("verdicts", "verdict_id,ticket_id,stage,decision,reason_code,reason,reason_location,judge_actor_id,model,session_ref,decided_at,reverses_verdict_id,prev_hash,entry_hash", "rowid", Ordered: true),
        new("events", "event_id,occurred_at,actor_id,ticket_id,event_kind,payload_json,is_manual,is_force", "rowid", Ordered: true),
        // Schema 24 added three columns to archives. Generations issued before it keep the
        // eight-column evidence they signed; their digests stay verifiable against the
        // leading columns of the wider table.
        new("archives", "archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at,summary,implementer_participant_id,auditor_participant_id", "archive_id COLLATE BINARY",
            LegacyColumns: "archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at", LegacySchemaBelow: 24),
        new("archive_snapshots", "archive_id,manifest_blob_hash,zip_blob_hash,format_version,recipe_version,content_set_hash", "archive_id COLLATE BINARY"),
        new("archive_entries", "archive_id,path,ordinal,blob_hash,size", "archive_id COLLATE BINARY,ordinal", 2),
        new("archive_blobs", "hash,size,data", "hash COLLATE BINARY"),
        new("artifact_versions", "ref,version,blob_hash,size,captured_at,captured_by,source", "ref COLLATE BINARY,version", 2)
    ];
    // The anchored column set follows the schema version the generation was issued under.
    private static string[] Columns(Definition definition, long schema) =>
        (definition.LegacyColumns is not null && schema < definition.LegacySchemaBelow
            ? definition.LegacyColumns : definition.Columns).Split(',');
    private static string[] Columns(Definition definition) => Columns(definition, 24);
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
    private string DirectoryPath => Path.Combine(workspace, ".mewmew-anchor");
    private string ConfigPath => Path.Combine(DirectoryPath, "config.json");
    private string AnchorsPath => Path.Combine(DirectoryPath, "anchors.jsonl");
    public string ProjectionPath => Path.GetFullPath(Path.Combine(workspace, "MewMew", "anchor-projection.json"));

    // Canonical F encoding is independent of the JSON representation.
    public static byte[] Encode(object? value)
    {
        using var stream = new MemoryStream();
        void Number(long n) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteInt64BigEndian(b, n); stream.Write(b); }
        void Write(object? v)
        {
            switch (v)
            {
                case null: stream.WriteByte(0); break;
                case string s: var bytes = Utf8.GetBytes(s); stream.WriteByte(1); Number(bytes.LongLength); stream.Write(bytes); break;
                case long n: stream.WriteByte(2); Number(n); break;
                case byte[] raw: stream.WriteByte(3); Number(raw.LongLength); stream.Write(raw); break;
                case IEnumerable<object?> list: var items = list.ToArray(); stream.WriteByte(4); Number(items.LongLength); foreach (var item in items) Write(item); break;
                default: throw new InvalidDataException("Unsupported canonical type or out-of-range integer.");
            }
        }
        Write(value); return stream.ToArray();
    }
    private static string Hash(object? value) => Convert.ToHexStringLower(SHA256.HashData(Encode(value)));
    private static string Root(string table, string[] columns, IEnumerable<object?[]> rows) => Hash(new object?[] { "trust-anchor-table-v1", table, columns, rows.ToArray() });
    private static string Digest(Generation g) => Hash(new object?[] { g.Domain, g.ProjectId, g.Epoch, g.Format, g.Seq, g.PrevAnchorDigest, g.CreatedAt, g.SchemaVersion,
        g.Tables.Select(t => new object?[] { t.Name, t.Columns, t.Count, t.Root, t.Keys.Select(k => new object?[] { k.Key, k.Digest }).ToArray(), t.TailId, t.TailHash }).ToArray() });
    private SqliteConnection OpenSource()
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open(); return c;
    }
    private void RequireActor(string actor)
    {
        using var c = OpenSource(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM actors WHERE actor_id=$actor AND state='active' AND actor_kind<>'system'";
        cmd.Parameters.AddWithValue("$actor", actor);
        if (cmd.ExecuteScalar() is null) throw new UnauthorizedAccessException("An active registered actor is required.");
    }
    public Configuration Initialize(string actor)
    {
        RequireActor(actor); Directory.CreateDirectory(DirectoryPath);
        // CreateNew deliberately refuses both reinitialization and orphan generation files.
        if (File.Exists(ConfigPath) || File.Exists(AnchorsPath)) throw new IOException("Anchor settings or generations already exist.");
        var config = new Configuration(Guid.NewGuid().ToString("D"), 1, 1);
        using (var anchors = new FileStream(AnchorsPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) anchors.Flush(true);
        using var file = new FileStream(ConfigPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        file.Write(JsonSerializer.SerializeToUtf8Bytes(config, Json)); file.Flush(true); return config;
    }
    private Configuration ReadConfig()
    {
        var c = JsonSerializer.Deserialize<Configuration>(Utf8.GetString(File.ReadAllBytes(ConfigPath)), Json) ?? throw new InvalidDataException("Missing configuration.");
        if (!Guid.TryParseExact(c.ProjectId, "D", out _) || c.Epoch != 1 || c.Format != 1 || c.LatestSeq < 0) throw new InvalidDataException("Unsupported anchor configuration.");
        return c;
    }
    private static bool ValidTables(TableProof[]? tables, long schema)
    {
        if (tables is null || tables.Length < Definitions.Length || tables.Any(t => t is null || t.Name is null) ||
            tables.Select(t => t.Name).Distinct(StringComparer.Ordinal).Count() != tables.Length) return false;
        for (var index = 0; index < tables.Length; index++)
        {
            var t = tables[index];
            var d = index < Definitions.Length ? Definitions[index] : Definitions[0];
            if (index < Definitions.Length ? t.Name != d.Name : !t.Name.StartsWith("verdicts/ticket/", StringComparison.Ordinal)) return false;
            var columns = d.Name == "archive_blobs" ? new[] { "hash", "size", "actual_sha256" } : Columns(d, schema);
            if (t.Columns is null || !t.Columns.SequenceEqual(columns) || t.Keys is null || t.Count < 0 || t.Count != t.Keys.LongLength ||
                !IsHash(t.Root) || t.Keys.Any(k => k is null || !IsHash(k.Key) || !IsHash(k.Digest)) ||
                t.Keys.Select(k => k.Key).Distinct(StringComparer.Ordinal).Count() != t.Keys.Length) return false;
        }
        return true;
    }
    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static List<Generation> ReadChain(Stream file, Configuration config)
    {
        file.Position = 0; using var buffer = new MemoryStream(); file.CopyTo(buffer);
        var bytes = buffer.ToArray();
        if (bytes.Length != 0 && bytes[^1] != 10) throw new InvalidDataException("Partial final anchor line.");
        var result = new List<Generation>();
        foreach (var line in Utf8.GetString(bytes).Split('\n').SkipLast(1))
        {
            var g = JsonSerializer.Deserialize<Generation>(line, Json) ?? throw new InvalidDataException("Empty anchor line.");
            if (g.Domain != "trust-anchor-generation-v1" || g.ProjectId != config.ProjectId || g.Epoch != config.Epoch || g.Format != 1 ||
                g.Seq != result.Count + 1L || g.PrevAnchorDigest != (result.LastOrDefault()?.AnchorDigest ?? "") ||
                g.SchemaVersion is not (18 or 19 or 20 or 21 or 22 or 23 or 24 or 25 or 26 or 27 or 28 or 29) || !ValidTables(g.Tables, g.SchemaVersion) ||
                !DateTimeOffset.TryParseExact(g.CreatedAt, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) || Digest(g) != g.AnchorDigest)
                throw new InvalidDataException($"Invalid anchor chain at seq={g.Seq}.");
            result.Add(g);
        }
        return result;
    }
    private static List<object?[]> ReadRows(SqliteConnection c, Definition d)
    {
        var columns = Columns(d);
        using var schema = c.CreateCommand(); schema.CommandText = $"PRAGMA table_info({d.Name})";
        using (var r = schema.ExecuteReader())
        {
            var names = new List<string>(); while (r.Read()) names.Add(r.GetString(1));
            if (!names.SequenceEqual(columns)) throw new InvalidDataException("Unsupported columns: " + d.Name);
        }
        using var cmd = c.CreateCommand();
        // Read TEXT as raw bytes so the SQLite provider cannot replace invalid UTF-8 silently.
        cmd.CommandText = $"SELECT {string.Join(',', columns.Select(col => $"typeof({col}),CAST({col} AS BLOB),{col}"))} FROM {d.Name} ORDER BY {d.Order}";
        using var reader = cmd.ExecuteReader(); var rows = new List<object?[]>();
        while (reader.Read())
        {
            var row = new object?[reader.FieldCount / 3];
            for (var i = 0; i < row.Length; i++)
                row[i] = reader.GetString(i * 3) switch
                {
                    "null" => null,
                    "text" => Utf8.GetString((byte[])reader.GetValue(i * 3 + 1)),
                    "integer" => reader.GetInt64(i * 3 + 2),
                    "blob" => (byte[])reader.GetValue(i * 3 + 1),
                    _ => throw new InvalidDataException("Non-int64 numeric value: " + d.Name)
                };
            if (d.Name == "archive_blobs")
            {
                if (row[2] is not byte[] data) throw new InvalidDataException("archive_blobs.data must contain bytes.");
                row[2] = Convert.ToHexStringLower(SHA256.HashData(data));
            }
            rows.Add(row);
        }
        return rows;
    }
    private static TableProof Proof(Definition d, List<object?[]> rows, string? name = null)
    {
        var columns = d.Name == "archive_blobs" ? new[] { "hash", "size", "actual_sha256" } : Columns(d);
        return new(name ?? d.Name, columns, rows.Count, Root(d.Name, columns, rows),
            rows.Select(r => new RowProof(Hash(r.Take(d.KeyLength).ToArray()), Hash(r))).ToArray(),
            d.Ordered && rows.Count > 0 ? (string?)rows[^1][0] : null,
            d.Name == "verdicts" && rows.Count > 0 ? (string?)rows[^1][^1] : null);
    }
    private sealed record Capture(long Schema, Dictionary<string, List<object?[]>> Rows, TableProof[] Proofs);
    private Capture Snapshot(Action? snapshotReady = null)
    {
        var path = Path.Combine(Path.GetTempPath(), "mewmew-anchor-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using (var source = OpenSource())
            using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            { target.Open(); source.BackupDatabase(target); }
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()); c.Open();
            snapshotReady?.Invoke();
            using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT value FROM meta WHERE key='schema_version'";
            if (cmd.ExecuteScalar() is not string version || version is not ("18" or "19" or "20" or "21" or "22" or "23" or "24" or "25" or "26" or "27" or "28" or "29")) throw new InvalidDataException("Unsupported anchor schema version.");
            var rows = Definitions.ToDictionary(d => d.Name, d => ReadRows(c, d), StringComparer.Ordinal);
            var proofs = Definitions.Select(d => Proof(d, rows[d.Name])).ToList();
            cmd.CommandText = "SELECT CAST(ticket_id AS BLOB) FROM tickets ORDER BY ticket_id COLLATE BINARY";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var ticket = Utf8.GetString((byte[])reader.GetValue(0));
                proofs.Add(Proof(Definitions[0], rows["verdicts"].Where(r => (string?)r[1] == ticket).ToList(), "verdicts/ticket/" + ticket));
            }
            return new(long.Parse(version, CultureInfo.InvariantCulture), rows, proofs.ToArray());
        }
        finally { File.Delete(path); }
    }
    private static List<Finding> Compare(Generation previous, Capture capture)
    {
        var findings = new List<Finding>(); long added = 0;
        foreach (var old in previous.Tables)
        {
            var current = capture.Proofs.SingleOrDefault(t => t.Name == old.Name);
            var ordered = old.Name is "events" or "verdicts" || old.Name.StartsWith("verdicts/ticket/", StringComparison.Ordinal);
            var def = Definitions.SingleOrDefault(d => d.Name == old.Name) ?? (ordered ? Definitions[0] : throw new InvalidDataException("Unknown anchored table."));
            var rows = capture.Rows[def.Name];
            if (old.Name.StartsWith("verdicts/ticket/", StringComparison.Ordinal)) rows = rows.Where(r => (string?)r[1] == old.Name[16..]).ToList();
            var actual = ordered ? Proof(def, rows.Take(checked((int)old.Count)).ToList(), old.Name) : current;
            var currentKeys = current?.Keys.ToDictionary(k => k.Key, k => k.Digest, StringComparer.Ordinal);
            // A generation issued before the table gained columns signed the narrower evidence.
            // Recompute its digests from the leading columns so the old signature stays verifiable.
            if (!ordered && def.LegacyColumns is not null && previous.SchemaVersion < def.LegacySchemaBelow)
                currentKeys = LegacyKeys(def, rows, previous.SchemaVersion);
            var missing = current is null || current.Count < old.Count || old.Keys.Any(k => !currentKeys!.ContainsKey(k.Key));
            var mismatch = ordered ? actual!.Root != old.Root || actual.TailId != old.TailId || actual.TailHash != old.TailHash :
                current is null || old.Keys.Any(k => !currentKeys!.TryGetValue(k.Key, out var digest) || digest != k.Digest);
            if (mismatch || missing)
            {
                var evidence = $"seq={previous.Seq}; expected_count={old.Count}; actual_count={current?.Count ?? 0}; expected_root={old.Root}; actual_root={actual?.Root ?? "missing"}; expected_tail={old.TailId}/{old.TailHash}; actual_tail={actual?.TailId}/{actual?.TailHash}; expected_keys={Hash(old.Keys.Select(k => new object?[] { k.Key, k.Digest }).ToArray())}; actual_keys={Hash(current?.Keys.Select(k => new object?[] { k.Key, k.Digest }).ToArray())}";
                findings.Add(new("anchor-prefix-mismatch", old.Name, evidence));
                if (missing) findings.Add(new("anchor-rollback", old.Name, evidence));
            }
            if (!old.Name.StartsWith("verdicts/ticket/", StringComparison.Ordinal)) added += Math.Max(0, (current?.Count ?? 0) - old.Count);
        }
        added += capture.Proofs.Count(p => p.Name.StartsWith("verdicts/ticket/", StringComparison.Ordinal) && previous.Tables.All(t => t.Name != p.Name));
        if (findings.Count == 0 && added > 0) findings.Add(new("anchor-uncovered", "checkpoint", $"seq={previous.Seq}; added={added} (rows plus new ticket identities)", true));
        return findings;
    }
    // Row digests over the column set a legacy generation signed: the leading columns of the wider row.
    private static Dictionary<string, string> LegacyKeys(Definition definition, List<object?[]> rows, long schema)
    {
        var width = Columns(definition, schema).Length;
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var narrowed = row.Take(width).ToArray();
            keys[Hash(narrowed.Take(definition.KeyLength).ToArray())] = Hash(narrowed);
        }
        return keys;
    }
    public Generation Checkpoint(string actor, Action? snapshotReady = null)
    {
        RequireActor(actor); var config = ReadConfig();
        // Hold the file exclusively through verification, snapshot, append and high-water update.
        using var file = new FileStream(AnchorsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var chain = ReadChain(file, config);
        if (chain.Count < config.LatestSeq) throw new InvalidDataException("Anchor rollback below configured latest_seq.");
        var capture = Snapshot(snapshotReady);
        if (chain.Count > 0 && Compare(chain[^1], capture).Any(f => !f.Warning)) throw new InvalidDataException("Previous anchor prefix differs; checkpoint refused.");
        var g = new Generation("trust-anchor-generation-v1", config.ProjectId, config.Epoch, 1, chain.Count + 1L, chain.LastOrDefault()?.AnchorDigest ?? "", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture), capture.Schema, capture.Proofs, "");
        g = g with { AnchorDigest = Digest(g) };
        file.Position = file.Length; file.Write(Utf8.GetBytes(JsonSerializer.Serialize(g, Json) + "\n")); file.Flush(true);
        var temp = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { output.Write(JsonSerializer.SerializeToUtf8Bytes(config with { LatestSeq = g.Seq }, Json)); output.Flush(true); }
            File.Move(temp, ConfigPath, true);
        }
        finally { File.Delete(temp); }
        WriteProjection(g);
        return g;
    }
    private void WriteProjection(Generation head)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ProjectionPath)!);
        var temp = ProjectionPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var projection = new Projection("trust-anchor-projection-v1", head.Domain, head.ProjectId,
                head.Epoch, head.Format, head.Seq, head.AnchorDigest);
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { output.Write(JsonSerializer.SerializeToUtf8Bytes(projection, Json)); output.Flush(true); }
            File.Move(temp, ProjectionPath, true);
        }
        finally { File.Delete(temp); }
    }
    public IReadOnlyList<Finding> Inspect()
    {
        var findings = InspectLocal(out var chain).ToList();
        findings.AddRange(InspectProjection(chain));
        return findings;
    }
    private IReadOnlyList<Finding> InspectProjection(List<Generation>? chain)
    {
        Projection p;
        try
        {
            p = JsonSerializer.Deserialize<Projection>(Utf8.GetString(File.ReadAllBytes(ProjectionPath)), Json)
                ?? throw new InvalidDataException("Empty projection.");
            if (p.ProjectionFormat != "trust-anchor-projection-v1" || p.Domain != "trust-anchor-generation-v1" ||
                !Guid.TryParseExact(p.ProjectId, "D", out _) || p.Epoch != 1 || p.Format != 1 || p.Seq < 1 || !IsHash(p.AnchorDigest))
                throw new InvalidDataException("Unsupported or incomplete projection.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return [new("anchor-projection-invalid", ProjectionPath, ex.Message, true)]; }

        // The fixed projection path itself claims to be a projection. Corruption is a warning;
        // a valid witness without a verifiable local chain is an error, including total loss.
        var head = chain?.LastOrDefault();
        var local = chain?.SingleOrDefault(g => g.Seq == p.Seq);
        if (local is null || local.Domain != p.Domain || local.ProjectId != p.ProjectId ||
            local.Epoch != p.Epoch || local.Format != p.Format || local.AnchorDigest != p.AnchorDigest)
            return [new("anchor-projection-mismatch", ProjectionPath,
                $"projection_seq={p.Seq}; projection_digest={p.AnchorDigest}; local_latest_seq={head?.Seq ?? 0}; local_latest_digest={head?.AnchorDigest ?? "missing"}; local_seq={p.Seq}; local_digest={local?.AnchorDigest ?? "missing"}; projection_identity={p.Domain}/{p.ProjectId}/{p.Epoch}/{p.Format}; local_identity={(local is null ? "missing" : $"{local.Domain}/{local.ProjectId}/{local.Epoch}/{local.Format}")}")];
        return [];
    }
    private IReadOnlyList<Finding> InspectLocal(out List<Generation>? chain)
    {
        chain = null;
        if (!File.Exists(ConfigPath)) return [new("anchor-unconfigured", "checkpoint", "No .mewmew-anchor/config.json; external history verification is not configured.", true)];
        Configuration config;
        try { config = ReadConfig(); using var file = new FileStream(AnchorsPath, FileMode.Open, FileAccess.Read, FileShare.Read); chain = ReadChain(file, config); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or OverflowException)
        { return [new("anchor-invalid", "checkpoint", ex.Message)]; }
        if (chain.Count < config.LatestSeq) return [new("anchor-rollback", "checkpoint", $"expected_seq>={config.LatestSeq}; actual_seq={chain.Count}")];
        if (chain.Count == 0) return [new("anchor-uncovered", "checkpoint", "No checkpoint issued; added=all rows.", true)];
        try { return Compare(chain[^1], Snapshot()); }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or OverflowException)
        { return [new("anchor-invalid", "snapshot", ex.Message)]; }
    }
}
