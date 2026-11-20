using System.Security.Cryptography;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using Microsoft.Data.Sqlite;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed record DocumentVersion(string Ref, int Version, string Hash, long Size,
    DateTimeOffset CapturedAt, string CapturedBy, string Source);

// Shared with read-only doctor connections; all BLOB validation is inherited from A-core.
public sealed class DocumentSnapshotStore(Func<string, SqliteCommand> command)
{
    public static void ValidateRef(string reference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        if (Path.IsPathRooted(reference) || reference.Contains(':') || reference.Any(char.IsControl) ||
            reference.Replace('\\', '/').Split('/').Any(p => p is "" or "." or ".."))
            throw new ArgumentException("Document ref must be a MewMew relative path.", nameof(reference));
    }
    public static string FilePath(string root, string reference)
    {
        ValidateRef(reference);
        var basePath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var path = basePath;
        // Reject links below the configured root so a relative ref cannot escape MewMew.
        foreach (var part in reference.Replace('\\', '/').Split('/'))
        {
            path = Path.Combine(path, part);
            if (new FileInfo(path).LinkTarget is not null || new DirectoryInfo(path).LinkTarget is not null)
                throw new ArgumentException("Document ref must not traverse symbolic links.", nameof(reference));
        }
        return path;
    }
    public IReadOnlyList<DocumentVersion> Versions(string reference)
    {
        ValidateRef(reference);
        using var cmd = command("SELECT version,blob_hash,size,captured_at,captured_by,source FROM artifact_versions WHERE ref=$ref ORDER BY version");
        cmd.Parameters.AddWithValue("$ref", reference);
        using var r = cmd.ExecuteReader(); var result = new List<DocumentVersion>();
        while (r.Read()) result.Add(new(reference, r.GetInt32(0), r.GetString(1), r.GetInt64(2), SqliteTicketingDatabase.Time(r.GetString(3)), r.GetString(4), r.GetString(5)));
        return result;
    }
    public Stream Open(DocumentVersion version)
    {
        var stream = new ArchiveSnapshotStore(command).Blob(version.Hash);
        if (stream.Length == version.Size) return stream;
        stream.Dispose(); throw new InvalidDataException("Document version size differs from BLOB.");
    }
    public DocumentVersion Capture(string reference, Stream content, ActorId actor, string source, DateTimeOffset now)
    {
        ValidateRef(reference); _ = new ActorId(actor.Value);
        if (source is not ("report" or "instruction" or "manual")) throw new ArgumentException("Invalid document source.", nameof(source));
        content.Position = 0; var hash = Convert.ToHexStringLower(SHA256.HashData(content)); content.Position = 0;
        var blobs = new ArchiveSnapshotStore(command); blobs.Put(content, hash, content.Length);
        var latest = Versions(reference).LastOrDefault();
        if (latest?.Hash == hash)
        {
            using var verified = Open(latest); return latest;
        }
        var version = new DocumentVersion(reference, checked((latest?.Version ?? 0) + 1), hash, content.Length, now, actor.Value, source);
        using var cmd = command("INSERT INTO artifact_versions(ref,version,blob_hash,size,captured_at,captured_by,source) VALUES($ref,$version,$hash,$size,$at,$by,$source)");
        cmd.Parameters.AddWithValue("$ref", reference); cmd.Parameters.AddWithValue("$version", version.Version);
        cmd.Parameters.AddWithValue("$hash", hash); cmd.Parameters.AddWithValue("$size", version.Size);
        cmd.Parameters.AddWithValue("$at", SqliteTicketingDatabase.Utc(now)); cmd.Parameters.AddWithValue("$by", actor.Value); cmd.Parameters.AddWithValue("$source", source);
        cmd.ExecuteNonQuery(); return version;
    }
}

public sealed class DocumentVersionStore(SqliteTicketingDatabase database, IClock clock)
{
    private DocumentSnapshotStore Store => new(sql => database.Command(sql));
    public IReadOnlyList<DocumentVersion> Versions(string reference) => database.Run(() => Store.Versions(reference));
    public DocumentVersion Capture(string reference, string mewMewRoot, ActorId actor, string source)
    {
        var path = DocumentSnapshotStore.FilePath(mewMewRoot, reference);
        using var content = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return database.Run(() => Store.Capture(reference, content, actor, source, clock.UtcNow));
    }
    public DocumentVersion Restore(string reference, string output, int? version = null)
    {
        DocumentSnapshotStore.ValidateRef(reference);
        return database.Run(() =>
        {
            var selected = Store.Versions(reference).LastOrDefault(v => version is null || v.Version == version)
                ?? throw new InvalidOperationException("Document version does not exist.");
            using var content = Store.Open(selected); // Validate before creating any output.
            var target = Path.GetFullPath(output);
            var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) content.CopyTo(file);
                File.Move(temporary, target, overwrite: false);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return selected;
        });
    }
}
