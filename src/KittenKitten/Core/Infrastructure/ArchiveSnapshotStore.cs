using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

// Shared persistence validation for archive writers and read-only diagnostics. No filesystem writes.
public sealed class ArchiveSnapshotStore(Func<string, SqliteCommand> command)
{
    public sealed record Identity(string Id, string Ticket, int Seq, string Action, string Path, string Hash, string ManifestRef, DateTimeOffset Created);
    private sealed record Entry(string Path, string Hash, long Size);
    private sealed record Snapshot(string Manifest, string Zip, int Format, string Recipe, string Content);
    private SqliteCommand Query(string sql, params object[] values)
    {
        var cmd = command(sql);
        for (var i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("$p" + i, values[i]);
        return cmd;
    }
    private void Execute(string sql, params object[] values) { using var cmd = Query(sql, values); cmd.ExecuteNonQuery(); }
    public bool Exists(string id)
    {
        using var cmd = Query("SELECT 1 FROM archive_snapshots WHERE archive_id=$p0", id); return cmd.ExecuteScalar() is not null;
    }
    private static string Hash(Stream s) => Convert.ToHexStringLower(SHA256.HashData(s));
    private static bool ValidHash(string hash) => hash.Length == 64 && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool Safe(string path) => !string.IsNullOrWhiteSpace(path) && !path.Contains('\\') &&
        !path.Any(c => char.IsControl(c) || ":*?\"<>|".Contains(c)) &&
        path.Split('/').All(p => p.Length > 0 && p is not "." and not ".." && !p.EndsWith('.') && !p.EndsWith(' '));
    // content_set_hash v1: SHA-256 over concatenated records in Ordinal path order:
    // UTF8(path), NUL, ASCII(lowercase hash), NUL, ASCII(invariant decimal size), LF. No BOM.
    private static string ContentHash(IEnumerable<Entry> entries)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var e in entries) hash.AppendData(Encoding.UTF8.GetBytes(e.Path + "\0" + e.Hash + "\0" + e.Size.ToString(CultureInfo.InvariantCulture) + "\n"));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private static (List<Entry> Entries, string Recipe) Manifest(Stream stream, Identity record)
    {
        using var doc = JsonDocument.Parse(stream); var m = doc.RootElement;
        if (m.GetProperty("ticket").GetString() != record.Ticket || m.GetProperty("seq").GetInt32() != record.Seq ||
            m.GetProperty("action").GetString() != record.Action || m.GetProperty("created").GetDateTimeOffset() != record.Created ||
            record.ManifestRef != record.Path + "!/manifest.json") throw new InvalidDataException("Manifest metadata differs from archive.");
        var recipe = m.GetProperty("generator").GetString();
        if (string.IsNullOrWhiteSpace(recipe)) throw new InvalidDataException("Manifest generator is missing.");
        List<Entry> entries = [];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "manifest.json", ".zipdekure.pending" };
        foreach (var f in m.GetProperty("files").EnumerateArray())
        {
            var path = f.GetProperty("path").GetString()!; var hash = f.GetProperty("sha256").GetString()!; var size = f.GetProperty("size").GetInt64();
            if (path is null || hash is null || !Safe(path) || !names.Add(path) || !ValidHash(hash) || size < 0) throw new InvalidDataException("Invalid manifest entry.");
            entries.Add(new(path, hash, size));
        }
        foreach (var name in names)
            for (var i = name.IndexOf('/'); i >= 0; i = name.IndexOf('/', i + 1))
                if (names.Contains(name[..i])) throw new InvalidDataException("File/directory collision.");
        return (entries.OrderBy(e => e.Path, StringComparer.Ordinal).ToList(), recipe);
    }
    internal Stream Blob(string hash)
    {
        using var cmd = Query("SELECT rowid,size,length(data) FROM archive_blobs WHERE hash=$p0", hash);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) throw new InvalidDataException("Missing BLOB: " + hash);
        var rowid = reader.GetInt64(0); var size = reader.GetInt64(1);
        if (!ValidHash(hash) || size < 0 || size != reader.GetInt64(2)) throw new InvalidDataException("BLOB size mismatch: " + hash);
        reader.Close();
        var blob = new SqliteBlob(cmd.Connection!, "archive_blobs", "data", rowid, readOnly: true);
        try
        {
            if (Hash(blob) != hash) throw new InvalidDataException("BLOB hash mismatch: " + hash);
            blob.Position = 0; return blob;
        }
        catch { blob.Dispose(); throw; }
    }
    internal void Put(Stream source, string hash, long size)
    {
        if (!source.CanSeek) throw new ArgumentException("BLOB source must be seekable.");
        source.Position = 0;
        if (source.Length != size || !ValidHash(hash) || Hash(source) != hash) throw new InvalidDataException("Source BLOB hash/size mismatch.");
        source.Position = 0;
        using var exists = Query("SELECT 1 FROM archive_blobs WHERE hash=$p0", hash);
        if (exists.ExecuteScalar() is not null)
        {
            using var stored = Blob(hash);
            if (stored.Length != size) throw new InvalidDataException("Existing BLOB size differs.");
            var a = new byte[81920]; var b = new byte[81920]; int read;
            while ((read = source.Read(a)) > 0) { stored.ReadExactly(b.AsSpan(0, read)); if (!a.AsSpan(0, read).SequenceEqual(b.AsSpan(0, read))) throw new InvalidDataException("Existing BLOB bytes differ."); }
            return;
        }
        Execute("INSERT INTO archive_blobs(hash,size,data) VALUES($p0,$p1,zeroblob($p1))", hash, size);
        using var row = Query("SELECT rowid FROM archive_blobs WHERE hash=$p0", hash);
        var rowid = (long)row.ExecuteScalar()!;
        using (var blob = new SqliteBlob(row.Connection!, "archive_blobs", "data", rowid)) source.CopyTo(blob);
        using var validated = Blob(hash);
    }
    // ZIP entry streams are not seekable. Spool one entry at a time, never buffer whole evidence in RAM.
    private static FileStream Spool(Stream source)
    {
        var file = new FileStream(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N")), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        try { source.CopyTo(file); file.Position = 0; return file; } catch { file.Dispose(); throw; }
    }
    private static Dictionary<string, ZipArchiveEntry> ZipEntries(ZipArchive zip, IReadOnlyList<Entry> entries)
    {
        var expected = entries.Select(e => e.Path).Append("manifest.json").ToHashSet(StringComparer.Ordinal);
        var actual = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var e in zip.Entries)
            if (!expected.Contains(e.FullName) || !actual.TryAdd(e.FullName, e)) throw new InvalidDataException("Unexpected/duplicate ZIP entry.");
        if (actual.Count != expected.Count) throw new InvalidDataException("Missing ZIP entry.");
        return actual;
    }
    public void Preserve(Identity record, Stream zipStream, Func<string, Stream>? staged = null)
    {
        zipStream.Position = 0;
        if (Hash(zipStream) != record.Hash) throw new InvalidDataException("ZIP hash differs from archive.");
        zipStream.Position = 0;
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        using var raw = (zip.GetEntry("manifest.json") ?? throw new InvalidDataException("Missing manifest.")).Open();
        using var manifest = Spool(raw);
        var (entries, recipe) = Manifest(manifest, record); manifest.Position = 0;
        var actual = ZipEntries(zip, entries);
        var manifestHash = Hash(manifest); manifest.Position = 0;
        if (staged is not null)
        {
            using var originalManifest = staged("manifest.json");
            if (Hash(originalManifest) != manifestHash || originalManifest.Length != manifest.Length) throw new InvalidDataException("Staged manifest differs from ZIP.");
        }
        Put(manifest, manifestHash, manifest.Length);
        for (var ordinal = 0; ordinal < entries.Count; ordinal++)
        {
            var e = entries[ordinal]; using var content = actual[e.Path].Open(); using var bytes = Spool(content);
            if (bytes.Length != e.Size || Hash(bytes) != e.Hash) throw new InvalidDataException("ZIP entry differs from manifest: " + e.Path);
            bytes.Position = 0;
            if (staged is not null)
            {
                using var original = staged(e.Path);
                if (Hash(original) != e.Hash || original.Length != e.Size) throw new InvalidDataException("Staged bytes differ from ZIP: " + e.Path);
                original.Position = 0; Put(original, e.Hash, e.Size);
            }
            else Put(bytes, e.Hash, e.Size);
            Execute("INSERT INTO archive_entries(archive_id,path,ordinal,blob_hash,size) VALUES($p0,$p1,$p2,$p3,$p4)", record.Id, e.Path, ordinal, e.Hash, e.Size);
        }
        zipStream.Position = 0; Put(zipStream, record.Hash, zipStream.Length);
        Execute("INSERT INTO archive_snapshots(archive_id,manifest_blob_hash,zip_blob_hash,format_version,recipe_version,content_set_hash) VALUES($p0,$p1,$p2,1,$p3,$p4)",
            record.Id, manifestHash, record.Hash, recipe, ContentHash(entries));
        Validate(record);
    }
    public void Validate(Identity record)
    {
        Snapshot snapshot;
        using (var cmd = Query("SELECT manifest_blob_hash,zip_blob_hash,format_version,recipe_version,content_set_hash FROM archive_snapshots WHERE archive_id=$p0", record.Id))
        using (var r = cmd.ExecuteReader())
        {
            if (!r.Read()) throw new InvalidDataException("Archive is not preserved (legacy).");
            snapshot = new(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetString(4));
        }
        if (snapshot.Format != 1 || snapshot.Zip != record.Hash) throw new InvalidDataException("Unsupported snapshot format or ZIP hash mismatch.");
        using var manifest = Blob(snapshot.Manifest);
        var (entries, recipe) = Manifest(manifest, record);
        if (recipe != snapshot.Recipe || ContentHash(entries) != snapshot.Content) throw new InvalidDataException("Snapshot recipe/content set mismatch.");
        using (var cmd = Query("SELECT path,ordinal,blob_hash,size FROM archive_entries WHERE archive_id=$p0 ORDER BY ordinal", record.Id))
        using (var r = cmd.ExecuteReader())
        {
            var i = 0;
            while (r.Read())
            {
                if (i >= entries.Count || r.GetInt32(1) != i || entries[i] != new Entry(r.GetString(0), r.GetString(2), r.GetInt64(3))) throw new InvalidDataException("Entry ledger differs from manifest.");
                i++;
            }
            if (i != entries.Count) throw new InvalidDataException("Entry ledger incomplete.");
        }
        foreach (var e in entries) { using var blob = Blob(e.Hash); if (blob.Length != e.Size) throw new InvalidDataException("Entry BLOB size mismatch."); }
        using var zipBytes = Blob(snapshot.Zip); using var zip = new ZipArchive(zipBytes, ZipArchiveMode.Read);
        var actual = ZipEntries(zip, entries);
        using (var rawManifest = actual["manifest.json"].Open())
            if (Hash(rawManifest) != snapshot.Manifest || actual["manifest.json"].Length != manifest.Length) throw new InvalidDataException("ZIP manifest differs from snapshot.");
        foreach (var e in entries)
        {
            using var content = actual[e.Path].Open();
            if (actual[e.Path].Length != e.Size || Hash(content) != e.Hash) throw new InvalidDataException("ZIP content differs from snapshot.");
        }
    }
    public void CopyZip(Identity record, Stream destination)
    {
        Validate(record); using var blob = Blob(record.Hash); blob.CopyTo(destination);
    }
}
