using System.IO.Compression;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Doctor.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class ArchiveRebuildTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "archive-rebuild-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(dir, "MewMew");
    private string Db => Path.Combine(dir, "project.db");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();
    public ArchiveRebuildTests() => Directory.CreateDirectory(dir);
    private ServiceProvider Provider(string? connection = null, string? root = null)
    {
        var services = new ServiceCollection();
        services.AddArchiveSqlite(connection ?? Connection, root ?? Root);
        return services.BuildServiceProvider();
    }
    private ArchiveRecord Build(ServiceProvider p)
    {
        var ticket = p.GetRequiredService<TicketingService>().RegisterTicket("snapshot", new("operator")).Value!.Id;
        var binary = Path.Combine(dir, "binary"); File.WriteAllBytes(binary, [0, 255, 128, 1]);
        var empty = Path.Combine(dir, "empty"); File.WriteAllBytes(empty, []);
        return p.GetRequiredService<ZipDeKure>().BuildArchive(ticket, "report", [new("証拠/猫.bin", binary), new("empty", empty)]);
    }
    private void Sql(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = "PRAGMA foreign_keys=OFF; " + sql; cmd.ExecuteNonQuery();
    }
    private long Count(string table)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT count(*) FROM " + table; return (long)cmd.ExecuteScalar()!;
    }
    private string PathFor(ArchiveRecord r) => Path.Combine(Root, r.ZipPath);
    [Fact]
    public void R01_SnapshotContainsOriginalEntryManifestAndZipBytes()
    {
        using var p = Provider(); var record = Build(p);
        using var c = new SqliteConnection(Connection); c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT path,blob_hash,e.size,b.size,b.data,ordinal FROM archive_entries e JOIN archive_blobs b ON b.hash=e.blob_hash ORDER BY ordinal";
        using (var reader = cmd.ExecuteReader())
        {
            using var zip = ZipFile.OpenRead(PathFor(record)); var ordinal = 0;
            while (reader.Read())
            {
                using var s = zip.GetEntry(reader.GetString(0))!.Open(); using var bytes = new MemoryStream(); s.CopyTo(bytes);
                Assert.Equal(reader.GetString(0) == "empty" ? [] : new byte[] { 0, 255, 128, 1 }, bytes.ToArray());
                Assert.Equal(bytes.ToArray(), (byte[])reader[4]); Assert.Equal(Hashing.Sha256(bytes.ToArray()), reader.GetString(1));
                Assert.Equal(bytes.Length, reader.GetInt64(2)); Assert.Equal(bytes.Length, reader.GetInt64(3)); Assert.Equal(ordinal++, reader.GetInt32(5));
            }
            Assert.Equal(2, ordinal);
        }
        cmd.CommandText = "SELECT content_set_hash FROM archive_snapshots";
        var expectedSet = "empty\0" + Hashing.Sha256([]) + "\00\n" + "証拠/猫.bin\0" + Hashing.Sha256(new byte[] { 0, 255, 128, 1 }) + "\04\n";
        Assert.Equal(Hashing.Sha256(System.Text.Encoding.UTF8.GetBytes(expectedSet)), cmd.ExecuteScalar());
        cmd.CommandText = "SELECT b.data,z.data,s.format_version,s.recipe_version FROM archive_snapshots s JOIN archive_blobs b ON b.hash=s.manifest_blob_hash JOIN archive_blobs z ON z.hash=s.zip_blob_hash";
        using var r = cmd.ExecuteReader(); Assert.True(r.Read());
        using var original = ZipFile.OpenRead(PathFor(record)); using var manifest = original.GetEntry("manifest.json")!.Open(); using var m = new MemoryStream(); manifest.CopyTo(m);
        Assert.Equal(m.ToArray(), (byte[])r[0]); Assert.Equal(File.ReadAllBytes(PathFor(record)), (byte[])r[1]); Assert.Equal(record.ZipHash, Hashing.Sha256((byte[])r[1])); Assert.Equal(1, r.GetInt32(2)); Assert.StartsWith("ZipDeKure/", r.GetString(3));
    }
    [Fact]
    public void R02_R05_ConsistentWalBackupAloneRestoresExactBytesAndHistory()
    {
        ArchiveRecord record; byte[] bytes;
        using (var p = Provider()) { record = Build(p); bytes = File.ReadAllBytes(PathFor(record)); }
        var backup = Path.Combine(dir, "backup.db");
        using (var source = new SqliteConnection(Connection))
        using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backup, Pooling = false }.ToString()))
        {
            source.Open(); using var cmd = source.CreateCommand(); cmd.CommandText = "PRAGMA journal_mode=WAL"; cmd.ExecuteScalar();
            cmd.CommandText = "INSERT INTO meta(key,value) VALUES('backup-test','committed-in-wal')"; cmd.ExecuteNonQuery();
            Assert.True(new FileInfo(Db + "-wal").Length > 0);
            target.Open(); source.BackupDatabase(target);
        }
        File.Delete(Db); Directory.Delete(Root, true); File.Delete(Path.Combine(dir, "binary")); File.Delete(Path.Combine(dir, "empty"));
        var isolated = Path.Combine(dir, "isolated", "MewMew");
        using var restored = Provider(new SqliteConnectionStringBuilder { DataSource = backup, Pooling = false }.ToString(), isolated);
        var service = restored.GetRequiredService<ZipDeKure>();
        Assert.Equal(record, service.RestoreArchive(record.ArchiveId, new("restorer")));
        var path = Path.Combine(isolated, record.ZipPath); Assert.Equal(bytes, File.ReadAllBytes(path));
        var modified = File.GetLastWriteTimeUtc(path);
        service.RestoreArchive(record.ArchiveId, new("restorer")); Assert.Equal(bytes, File.ReadAllBytes(path)); Assert.Equal(modified, File.GetLastWriteTimeUtc(path));
        var events = restored.GetRequiredService<ITicketEventStore>().GetAll();
        Assert.Single(events, e => e.EventKind == TicketEventKind.ArchiveBuilt);
        Assert.Equal(2, events.Count(e => e.EventKind == TicketEventKind.ArchiveRestored && e.ActorId.Value == "restorer"));
        Assert.Equal(record, restored.GetRequiredService<IArchiveRepository>().Get(record.ArchiveId));
        File.WriteAllText(path, "conflict"); Assert.ThrowsAny<Exception>(() => service.RestoreArchive(record.ArchiveId, new("restorer"))); Assert.Equal("conflict", File.ReadAllText(path));
    }
    [Theory]
    [InlineData("entry", false)] [InlineData("entry", true)]
    [InlineData("manifest", false)] [InlineData("manifest", true)]
    [InlineData("zip", false)] [InlineData("zip", true)]
    public void R06_R11_CorruptOrMissingBlobsFailRestoreAndReadOnlyDoctor(string kind, bool missing)
    {
        using var p = Provider(); var record = Build(p); File.Delete(PathFor(record));
        var hash = kind switch { "entry" => "SELECT blob_hash FROM archive_entries WHERE size>0", "manifest" => "SELECT manifest_blob_hash FROM archive_snapshots", _ => "SELECT zip_blob_hash FROM archive_snapshots" };
        Sql(missing ? $"DELETE FROM archive_blobs WHERE hash=({hash})" : $"UPDATE archive_blobs SET data=zeroblob(size) WHERE hash=({hash})");
        var before = File.ReadAllBytes(Db); var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order().ToArray();
        var hashes = files.Select(f => Hashing.Sha256(File.ReadAllBytes(f))).ToArray();
        Assert.ThrowsAny<Exception>(() => p.GetRequiredService<ZipDeKure>().RestoreArchive(record.ArchiveId, new("operator")));
        var findings = new SqliteDoctorSource(Connection, dir, Root).Diagnose(DateTimeOffset.UtcNow);
        Assert.Contains(findings, f => f.Code == "archive-snapshot-invalid"); Assert.Equal(before, File.ReadAllBytes(Db)); Assert.Equal(files, Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order()); Assert.Equal(hashes, files.Select(f => Hashing.Sha256(File.ReadAllBytes(f))));
        Assert.False(File.Exists(PathFor(record)));
    }
    [Fact]
    public void R07_R11_PreserveLegacyIsValidatedIdempotentAndDoctorDistinguishesStates()
    {
        using var p = Provider(); var record = Build(p); var service = p.GetRequiredService<ZipDeKure>();
        Sql("DELETE FROM archive_snapshots; DELETE FROM archive_entries; DELETE FROM archive_blobs");
        Assert.ThrowsAny<Exception>(() => service.RestoreArchive(record.ArchiveId, new("operator")));
        Assert.Contains(new SqliteDoctorSource(Connection, dir, Root).Diagnose(DateTimeOffset.UtcNow), f => f.Code == "archive-legacy");
        var bytes = File.ReadAllBytes(PathFor(record)); File.Delete(PathFor(record));
        Assert.ThrowsAny<Exception>(() => service.PreserveArchive(record.ArchiveId, new("operator"))); Assert.Equal(0, Count("archive_snapshots"));
        File.WriteAllBytes(PathFor(record), bytes); service.PreserveArchive(record.ArchiveId, new("operator")); var count = Count("archive_blobs");
        service.PreserveArchive(record.ArchiveId, new("operator")); Assert.Equal(count, Count("archive_blobs")); Assert.Equal(1, Count("archive_snapshots"));
        File.Delete(PathFor(record)); var before = File.ReadAllBytes(Db);
        Assert.Contains(new SqliteDoctorSource(Connection, dir, Root).Diagnose(DateTimeOffset.UtcNow), f => f.Code == "archive-missing-recoverable"); Assert.Equal(before, File.ReadAllBytes(Db));
    }
    [Theory]
    [InlineData("archive_blobs")] [InlineData("archive_entries")] [InlineData("archive_snapshots")]
    public void R08_IngestionFailureRollsBackEverything(string table)
    {
        using var p = Provider(); p.GetRequiredService<IArchiveRepository>();
        var condition = table switch { "archive_blobs" => " WHEN (SELECT count(*) FROM archive_blobs)>=2", "archive_entries" => " WHEN NEW.ordinal=1", _ => "" };
        Sql($"CREATE TRIGGER injected BEFORE INSERT ON {table}{condition} BEGIN SELECT RAISE(ABORT,'injected'); END");
        Assert.Throws<SqliteException>(() => Build(p));
        foreach (var name in new[] { "archives", "archive_blobs", "archive_entries", "archive_snapshots" }) Assert.Equal(0, Count(name));
        Assert.Empty(Directory.GetFiles(Root, "*.zip", SearchOption.AllDirectories));
    }
    [Fact]
    public void R09_OldGeneratorManifestAndZipAreRestoredWithoutCurrentWriter()
    {
        using var p = Provider(); var record = Build(p); var service = p.GetRequiredService<ZipDeKure>();
        Sql("DELETE FROM archive_snapshots; DELETE FROM archive_entries; DELETE FROM archive_blobs");
        using (var zip = ZipFile.Open(PathFor(record), ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("manifest.json")!; string json;
            using (var reader = new StreamReader(entry.Open())) json = reader.ReadToEnd();
            var manifest = System.Text.Json.JsonSerializer.Deserialize<ArchiveManifest>(json)!;
            json = json.Replace(manifest.Generator, "ZipDeKure/historical-0.0.1"); entry.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()); writer.Write(json);
        }
        var bytes = File.ReadAllBytes(PathFor(record)); var hash = Hashing.Sha256(bytes);
        Sql("UPDATE archives SET zip_hash='" + hash + "'");
        service.PreserveArchive(record.ArchiveId, new("operator")); File.Delete(PathFor(record));
        service.RestoreArchive(record.ArchiveId, new("operator")); Assert.Equal(bytes, File.ReadAllBytes(PathFor(record)));
        using var restored = ZipFile.OpenRead(PathFor(record)); using var text = new StreamReader(restored.GetEntry("manifest.json")!.Open());
        Assert.Contains("ZipDeKure/historical-0.0.1", text.ReadToEnd());
    }
    [Theory]
    [InlineData("UPDATE archive_entries SET size=size+1")]
    [InlineData("UPDATE archive_entries SET ordinal=ordinal+10")]
    [InlineData("UPDATE archive_snapshots SET format_version=2")]
    [InlineData("UPDATE archive_snapshots SET recipe_version='changed'")]
    [InlineData("UPDATE archive_snapshots SET content_set_hash='changed'")]
    [InlineData("PRAGMA ignore_check_constraints=ON; UPDATE archive_blobs SET size=size+1")]
    public void SnapshotMetadataCorruptionFailsRestoreAndDoctor(string sql)
    {
        using var p = Provider(); var record = Build(p); File.Delete(PathFor(record)); Sql(sql);
        Assert.ThrowsAny<Exception>(() => p.GetRequiredService<ZipDeKure>().RestoreArchive(record.ArchiveId, new("operator")));
        Assert.Contains(new SqliteDoctorSource(Connection, dir, Root).Diagnose(DateTimeOffset.UtcNow), f => f.Code == "archive-snapshot-invalid");
        Assert.False(File.Exists(PathFor(record)));
    }
    [Theory]
    [InlineData("../outside.zip")]
    [InlineData("/absolute.zip")]
    [InlineData("C:/outside.zip")]
    public void RestoreAndPreserveRejectUnsafeLedgerPaths(string path)
    {
        using var p = Provider(); var record = Build(p); File.Delete(PathFor(record));
        Sql("UPDATE archives SET zip_path='" + path + "',manifest_ref='" + path + "!/manifest.json'");
        var service = p.GetRequiredService<ZipDeKure>();
        Assert.ThrowsAny<Exception>(() => service.RestoreArchive(record.ArchiveId, new("operator")));
        Assert.ThrowsAny<Exception>(() => service.PreserveArchive(record.ArchiveId, new("operator")));
    }
    [Fact]
    public void RestoreRejectsSymlinkAndLeavesOutsideUntouched()
    {
        using var p = Provider(); var record = Build(p); Directory.Delete(Root, true); Directory.CreateDirectory(Root);
        var outside = Path.Combine(dir, "outside"); Directory.CreateDirectory(outside);
        Directory.CreateSymbolicLink(Path.Combine(Root, "Archive"), outside);
        Assert.Throws<IOException>(() => p.GetRequiredService<ZipDeKure>().RestoreArchive(record.ArchiveId, new("operator")));
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }
    [Fact]
    public void PreserveRejectsDamagedZipWithoutPartialSnapshot()
    {
        using var p = Provider(); var record = Build(p);
        Sql("DELETE FROM archive_snapshots; DELETE FROM archive_entries; DELETE FROM archive_blobs");
        File.WriteAllText(PathFor(record), "broken");
        Assert.Throws<InvalidDataException>(() => p.GetRequiredService<ZipDeKure>().PreserveArchive(record.ArchiveId, new("operator")));
        Assert.Equal(0, Count("archive_snapshots")); Assert.Equal(0, Count("archive_blobs"));
    }
    [Fact]
    public void SharedBlobsAreReusedAndCorruptExistingBytesAreNeverOverwritten()
    {
        using var p = Provider(); var first = Build(p); var before = Count("archive_blobs"); var service = p.GetRequiredService<ZipDeKure>();
        var second = service.BuildArchive(first.TicketId, "report", [new("証拠/猫.bin", Path.Combine(dir, "binary")), new("empty", Path.Combine(dir, "empty"))]);
        Assert.Equal(before + 2, Count("archive_blobs")); // Only each new manifest and ZIP are new.
        Sql("UPDATE archive_blobs SET data=zeroblob(size) WHERE hash=(SELECT blob_hash FROM archive_entries WHERE size>0 LIMIT 1)");
        Assert.Throws<InvalidDataException>(() => service.BuildArchive(first.TicketId, "report", [new("証拠/猫.bin", Path.Combine(dir, "binary"))]));
        Assert.Equal(2, Count("archives")); Assert.Equal(2, Count("archive_snapshots"));
        Assert.True(File.Exists(PathFor(second)));
    }
    [Fact]
    public void V14MigrationAddsOnlyNewTablesAndRollsBackOnFailure()
    {
        using (var p = Provider()) { _ = Build(p); }
        Sql(LegacySessionSchema.RestoreV16 + "DELETE FROM archive_snapshots; DELETE FROM archive_entries; DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='14' WHERE key='schema_version'; CREATE TABLE archive_entries(conflict TEXT)");
        var before = File.ReadAllBytes(Db);
        Assert.Throws<SqliteException>(() => new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(Connection));
        Assert.Equal(before, File.ReadAllBytes(Db));
        Sql("DROP TABLE archive_entries"); using var restarted = Provider();
        var service = restarted.GetRequiredService<ZipDeKure>();
        using var c = new SqliteConnection(Connection); c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT archive_id FROM archives";
        var id = Guid.Parse((string)cmd.ExecuteScalar()!);
        Assert.Throws<InvalidDataException>(() => service.RestoreArchive(id, new("operator")));
        service.PreserveArchive(id, new("operator")); Assert.Equal(1, Count("archive_snapshots"));
    }
    public void Dispose() => Directory.Delete(dir, true);
}
