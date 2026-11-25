using System.IO.Compression;
using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Archive.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class ArchiveTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kkt0206-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-11T12:34:56+09:00");
    private string Root => Path.Combine(directory, "MewMew");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();
    public ArchiveTests() => Directory.CreateDirectory(directory);
    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock>(new FixedClock());
        services.AddArchiveSqlite(Connection, Root);
        return services.BuildServiceProvider();
    }
    private static TicketId Ticket(ServiceProvider provider) => provider.GetRequiredService<TicketingService>()
        .RegisterTicket("archive", new("operator")).Value!.Id;
    private ArchiveSourceFile Source(string path = "report/result.md", string body = "evidence")
    {
        var source = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        File.WriteAllText(source, body);
        return new(path, source);
    }
    private string ZipPath(ArchiveRecord record) => Path.Combine(Root, record.ZipPath);
    private void Execute(string sql)
    {
        using var connection = new SqliteConnection(Connection);
        connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private string Scalar(string sql)
    {
        using var connection = new SqliteConnection(Connection);
        connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
    }
    private void NoStaging() => Assert.Empty(Directory.Exists(Path.Combine(Root, ".staging"))
        ? Directory.GetFiles(Path.Combine(Root, ".staging"), "*", SearchOption.AllDirectories) : []);

    [Fact]
    public async Task ActionTokenIsIdempotentAcrossConcurrentBuildersAndRestartWithoutChangingManualKinds()
    {
        using var first = Provider();
        using var second = Provider();
        var ticket = Ticket(first);
        var source = Source();
        var token = "report_" + Guid.NewGuid().ToString("N");
        var built = await Task.WhenAll(new[] { first, second }.Select(provider => Task.Run(() =>
            provider.GetRequiredService<ZipDeKure>().BuildActionArchive(ticket, token, [source]))));
        Assert.Equal(built[0], built[1]);
        var bytes = File.ReadAllBytes(ZipPath(built[0]));
        File.Delete(source.SourcePath);
        using var restarted = Provider();
        var service = restarted.GetRequiredService<ZipDeKure>();
        Assert.Equal(built[0], service.BuildActionArchive(ticket, token, [source]));
        Assert.Equal(bytes, File.ReadAllBytes(ZipPath(built[0])));
        Assert.Single(restarted.GetRequiredService<IArchiveRepository>().GetByTicket(ticket));
        Assert.Single(restarted.GetRequiredService<ITicketEventStore>().GetAll(), e => e.EventKind == TicketEventKind.ArchiveBuilt);
        Assert.True(service.VerifyArchive(built[0].ArchiveId).IsMatch);
        Assert.Equal(2, service.BuildArchive(ticket, "report", []).Seq);
        Assert.Equal(3, service.BuildArchive(ticket, "report", []).Seq);
    }

    [Fact]
    public void BuildUsesSystemNamesManifestHashesSequentialActionsAndPersistsAcrossRestart()
    {
        ArchiveRecord first;
        TicketId ticket;
        using (var p = Provider())
        {
            ticket = Ticket(p);
            var service = p.GetRequiredService<ZipDeKure>();
            var sources = new[] { Source(), Source("instruction/task.md", "instruction"), Source("evidence/空.txt", "") };
            first = service.BuildArchive(ticket, "instruction", sources);
            Assert.Equal($"Archive/{ticket}/1_instruction_20261111-033456.zip", first.ZipPath);
            Assert.Equal(first.ZipPath + "!/manifest.json", first.ManifestRef);
            using (var zip = ZipFile.OpenRead(ZipPath(first)))
            {
                using var stream = zip.GetEntry("manifest.json")!.Open();
                var manifest = JsonSerializer.Deserialize<ArchiveManifest>(stream)!;
                Assert.Equal(ticket.Value, manifest.Ticket);
                Assert.Equal(1, manifest.Seq);
                Assert.Equal("instruction", manifest.Action);
                Assert.Equal(Now, manifest.Created);
                Assert.StartsWith("ZipDeKure/", manifest.Generator);
                Assert.Equal(3, manifest.Files.Count);
                foreach (var file in manifest.Files)
                {
                    var source = sources.Single(s => s.Path == file.Path);
                    Assert.Equal(Hashing.Sha256(File.ReadAllBytes(source.SourcePath)), file.Sha256);
                    Assert.Equal(new FileInfo(source.SourcePath).Length, file.Size);
                }
            }
            var second = service.BuildArchive(ticket, "report", [Source()]);
            Assert.Equal(2, second.Seq);
            Assert.True(service.VerifyArchive(first.ArchiveId).IsMatch);
            Assert.True(service.VerifyArchive(second.ArchiveId).IsMatch);
            var events = p.GetRequiredService<ITicketEventStore>().GetAll().Where(e => e.EventKind == TicketEventKind.ArchiveBuilt).ToArray();
            Assert.Equal(new[] { first.ArchiveId, second.ArchiveId }, events.Select(e => e.ArchiveId!.Value));
            Assert.All(events, e => Assert.Equal(SystemActors.ZipDeKure, e.ActorId));
            Assert.False(Directory.Exists(Path.Combine(Root, ".staging", ticket.Value, "1")));
            NoStaging();
        }
        using var restarted = Provider();
        Assert.Equal(first, restarted.GetRequiredService<IArchiveRepository>().Get(first.ArchiveId));
        Assert.Equal(3, restarted.GetRequiredService<ZipDeKure>().BuildArchive(ticket, "review", []).Seq);
        Assert.Equal(3, restarted.GetRequiredService<IArchiveRepository>().GetByTicket(ticket).Count);
    }

    [Theory]
    [InlineData("file")]
    [InlineData("database_hash")]
    [InlineData("missing_file")]
    [InlineData("extra_file")]
    [InlineData("manifest_metadata")]
    [InlineData("invalid_manifest")]
    [InlineData("duplicate")]
    [InlineData("missing_zip")]
    [InlineData("corrupt_zip")]
    [InlineData("missing_manifest")]
    public void T_REG07_DetectsTamperingWithDetailedResults(string change)
    {
        using var p = Provider();
        var service = p.GetRequiredService<ZipDeKure>();
        var record = service.BuildArchive(Ticket(p), "report", [Source()]);
        var expected = change switch
        {
            "file" => "FileHash", "database_hash" => "ZipHash", "missing_file" => "FileMissing",
            "extra_file" => "UnexpectedFile", "manifest_metadata" => "ManifestMetadata",
            "invalid_manifest" => "ZipOrManifestInvalid", "duplicate" => "DuplicatePath",
            "missing_manifest" => "ManifestMissing", "missing_zip" => "ZipUnreadable", _ => "ZipOrManifestInvalid"
        };
        if (change == "database_hash") Execute("UPDATE archives SET zip_hash='changed'");
        else if (change == "missing_zip") File.Delete(ZipPath(record));
        else if (change == "corrupt_zip") File.WriteAllText(ZipPath(record), "corrupt");
        else
        {
            using var zip = ZipFile.Open(ZipPath(record), ZipArchiveMode.Update);
            if (change is "file" or "missing_file") zip.GetEntry("report/result.md")!.Delete();
            if (change is "file" or "extra_file" or "duplicate")
            {
                using var writer = new StreamWriter(zip.CreateEntry(change == "extra_file" ? "extra.txt" : "report/result.md").Open());
                writer.Write("tampered");
            }
            if (change is "manifest_metadata" or "invalid_manifest" or "missing_manifest")
            {
                var entry = zip.GetEntry("manifest.json")!;
                string json;
                using (var reader = new StreamReader(entry.Open())) json = reader.ReadToEnd();
                entry.Delete();
                if (change != "missing_manifest")
                {
                    using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
                    writer.Write(change == "invalid_manifest" ? "{" : json.Replace("\"seq\": 1", "\"seq\": 999"));
                }
            }
        }
        var result = service.VerifyArchive(record.ArchiveId);
        Assert.False(result.IsMatch);
        Assert.Contains(result.Mismatches, m => m.Kind == expected);
        if (change is not "database_hash" and not "missing_zip") Assert.Contains(result.Mismatches, m => m.Kind == "ZipHash");
    }

    [Fact]
    public void FileTamperingIsDetectedEvenWhenStoredZipHashIsReplaced()
    {
        using var p = Provider();
        var service = p.GetRequiredService<ZipDeKure>();
        var record = service.BuildArchive(Ticket(p), "report", [Source()]);
        using (var zip = ZipFile.Open(ZipPath(record), ZipArchiveMode.Update))
        {
            zip.GetEntry("report/result.md")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("report/result.md").Open()); writer.Write("changed!");
        }
        Execute("UPDATE archives SET zip_hash='" + Hashing.Sha256(File.ReadAllBytes(ZipPath(record))) + "'");
        var result = service.VerifyArchive(record.ArchiveId);
        Assert.Contains(result.Mismatches, m => m.Kind == "FileHash");
        Assert.DoesNotContain(result.Mismatches, m => m.Kind == "ZipHash");
    }

    [Theory]
    [InlineData("events")]
    [InlineData("archives")]
    public void DatabaseFailureRollsBackRecordEventSequenceAndPublishedZip(string table)
    {
        using var p = Provider();
        var ticket = Ticket(p);
        Execute($"CREATE TRIGGER injected BEFORE INSERT ON {table} BEGIN SELECT RAISE(ABORT,'injected'); END");
        var service = p.GetRequiredService<ZipDeKure>();
        Assert.Throws<SqliteException>(() => service.BuildArchive(ticket, "report", [Source()]));
        Assert.Empty(p.GetRequiredService<IArchiveRepository>().GetByTicket(ticket));
        Assert.Single(p.GetRequiredService<ITicketEventStore>().GetAll());
        Assert.Empty(Directory.GetFiles(Root, "*.zip", SearchOption.AllDirectories));
        NoStaging();
        Execute("DROP TRIGGER injected");
        Assert.Equal(1, service.BuildArchive(ticket, "report", [Source()]).Seq);
    }

    [Fact]
    public void MissingSourceAndDestinationCollisionLeaveNoPartialOutputAndCanRetry()
    {
        using var p = Provider(); var ticket = Ticket(p); var service = p.GetRequiredService<ZipDeKure>();
        Assert.Throws<FileNotFoundException>(() => service.BuildArchive(ticket, "report", [Source(), new("missing.txt", Path.Combine(directory, "missing"))]));
        NoStaging();
        var target = Path.Combine(Root, "Archive", ticket.Value, "1_report_20261111-033456.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.WriteAllText(target, "existing");
        Assert.Throws<IOException>(() => service.BuildArchive(ticket, "report", [Source()]));
        Assert.Equal("existing", File.ReadAllText(target));
        Assert.Empty(p.GetRequiredService<IArchiveRepository>().GetByTicket(ticket));
        NoStaging();
        File.Delete(target);
        Assert.Equal(1, service.BuildArchive(ticket, "report", []).Seq);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("/absolute")]
    [InlineData("a/../../escape")]
    [InlineData("a\\escape")]
    [InlineData("manifest.json")]
    [InlineData("MANIFEST.JSON")]
    [InlineData("a//b")]
    [InlineData("C:/escape")]
    [InlineData(".zipdekure.pending")]
    public void UnsafeAndReservedPathsAreRejected(string path)
    {
        using var p = Provider(); var ticket = Ticket(p);
        Assert.Throws<ArgumentException>(() => p.GetRequiredService<ZipDeKure>().BuildArchive(ticket, "report", [Source(path)]));
        Assert.Empty(p.GetRequiredService<IArchiveRepository>().GetByTicket(ticket));
        NoStaging();
    }

    [Theory]
    [InlineData("a", "a/b")]
    [InlineData("a/b", "A/B")]
    [InlineData("a", "a")]
    public void ConflictingPathsAreRejected(string first, string second)
    {
        using var p = Provider(); var ticket = Ticket(p);
        Assert.Throws<ArgumentException>(() => p.GetRequiredService<ZipDeKure>().BuildArchive(ticket, "report", [Source(first), Source(second)]));
    }

    [Theory]
    [InlineData("../report")]
    [InlineData("")]
    [InlineData("Report")]
    public void InvalidActionIsRejected(string action)
    {
        using var p = Provider(); var ticket = Ticket(p);
        Assert.Throws<ArgumentException>(() => p.GetRequiredService<ZipDeKure>().BuildArchive(ticket, action, []));
    }

    [Fact]
    public async Task IndependentConnectionsSerializeBuildsAndSequenceIsPerTicket()
    {
        using var one = Provider(); using var two = Provider();
        var ticket = Ticket(one); var other = Ticket(one); var source = Source();
        var results = await Task.WhenAll(new[] { one, two }.Select(p => Task.Run(() =>
            p.GetRequiredService<ZipDeKure>().BuildArchive(ticket, "report", [source]))));
        Assert.Equal(new[] { 1, 2 }, results.Select(r => r.Seq).Order());
        Assert.All(results, r => Assert.True(one.GetRequiredService<ZipDeKure>().VerifyArchive(r.ArchiveId).IsMatch));
        Assert.Equal(1, one.GetRequiredService<ZipDeKure>().BuildArchive(other, "report", [source]).Seq);
        NoStaging();
    }

    [Fact]
    public void MissingTicketAndArchiveAreReported()
    {
        using var p = Provider(); var service = p.GetRequiredService<ZipDeKure>();
        Assert.Throws<InvalidOperationException>(() => service.BuildArchive(new("KKT-9999"), "report", []));
        Assert.Contains(service.VerifyArchive(Guid.NewGuid()).Mismatches, m => m.Kind == "ArchiveMissing");
    }

    [Fact]
    public void MewMewSymlinkDoesNotAllowWritesOutsideRoot()
    {
        using var p = Provider(); var ticket = Ticket(p);
        Directory.CreateDirectory(Root);
        var outside = Path.Combine(directory, "outside"); Directory.CreateDirectory(outside);
        Directory.CreateSymbolicLink(Path.Combine(Root, "Archive"), outside);
        Assert.Throws<IOException>(() => p.GetRequiredService<ZipDeKure>().BuildArchive(ticket, "report", [Source()]));
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        NoStaging();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V5UpgradePreservesDataAndFailureRollsBackAndCanRetry(bool fail)
    {
        using (var p = Provider()) { _ = Ticket(p); }
        Execute(LegacySessionSchema.RestoreV16 + "DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE active_prompt_templates; DROP TABLE prompt_templates; DROP TABLE branch_strategy; DROP TABLE dev_milestones; DELETE FROM meta WHERE key IN ('migration:0013','migration:0014'); DROP TABLE vcs_authorizations; DROP TABLE vcs_links; DELETE FROM meta WHERE key='migration:0012'; DROP TRIGGER manual_operation_note_after_event; DROP TABLE manual_operation_notes; DELETE FROM meta WHERE key='migration:0011'; DROP TABLE generated_prompts; DROP TABLE instruction_proposals; DROP TABLE memory_items; DELETE FROM meta WHERE key='migration:0010'; DROP INDEX tickets_milestone; ALTER TABLE tickets DROP COLUMN milestone_id; DELETE FROM meta WHERE key IN ('migration:0007','migration:0008','migration:0009'); DROP TABLE archives; DELETE FROM meta WHERE key='migration:0006'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='5' WHERE key='schema_version'");
        var tickets = Scalar("SELECT group_concat(ticket_id || ':' || title) FROM tickets");
        var events = Scalar("SELECT group_concat(payload_json) FROM events");
        var metadata = Scalar("SELECT group_concat(key || '=' || value) FROM meta");
        if (fail)
        {
            Execute("CREATE TABLE archives(existing TEXT)");
            Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(Connection));
            Assert.Equal(metadata, Scalar("SELECT group_concat(key || '=' || value) FROM meta"));
            Execute("DROP TABLE archives");
        }
        using (var p = Provider()) Assert.Empty(p.GetRequiredService<IArchiveRepository>().GetByTicket(new("KKT-0001")));
        Assert.Equal("25", Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.EndsWith("Z", Scalar("SELECT value FROM meta WHERE key='migration:0006'"));
        Assert.Equal(tickets, Scalar("SELECT group_concat(ticket_id || ':' || title) FROM tickets"));
        Assert.Equal(events, Scalar("SELECT group_concat(payload_json) FROM events"));
        metadata = Scalar("SELECT group_concat(key || '=' || value) FROM meta");
        using (var p = Provider()) { _ = p.GetRequiredService<IArchiveRepository>().Get(Guid.NewGuid()); }
        Assert.Equal(metadata, Scalar("SELECT group_concat(key || '=' || value) FROM meta"));
    }

    [Fact]
    public void ExistingStagingRequiresRecoveryAndIsNotOverwritten()
    {
        using var p = Provider(); var ticket = Ticket(p);
        var stage = Path.Combine(Root, ".staging", ticket.Value, "1");
        Directory.CreateDirectory(stage);
        var evidence = Path.Combine(stage, "original.txt"); File.WriteAllText(evidence, "retain");
        Assert.Throws<IOException>(() => p.GetRequiredService<ZipDeKure>().BuildArchive(ticket, "report", [Source()]));
        Assert.Equal("retain", File.ReadAllText(evidence));
        Assert.Empty(p.GetRequiredService<IArchiveRepository>().GetByTicket(ticket));
        Directory.Delete(stage, recursive: true);
        Assert.Equal(1, p.GetRequiredService<ZipDeKure>().BuildArchive(ticket, "report", []).Seq);
    }

    [Fact]
    public void RepositoryIsAppendOnlyAndEnforcesTicketSequenceAndPathConstraints()
    {
        using var p = Provider(); var ticket = Ticket(p);
        var repository = p.GetRequiredService<IArchiveRepository>();
        var record = p.GetRequiredService<ZipDeKure>().BuildArchive(ticket, "report", []);
        Assert.Throws<SqliteException>(() => repository.Save(record with { ZipHash = "overwritten" }));
        Assert.Equal(record, repository.Get(record.ArchiveId));
        Assert.Throws<SqliteException>(() => repository.Save(record with { ArchiveId = Guid.NewGuid(), ZipPath = "different.zip" }));
        Assert.Throws<SqliteException>(() => repository.Save(record with { ArchiveId = Guid.NewGuid(), Seq = 2 }));
        Assert.Throws<SqliteException>(() => repository.Save(record with { ArchiveId = Guid.NewGuid(), TicketId = new("KKT-9999"), ZipPath = "different.zip" }));
        Assert.Throws<SqliteException>(() => repository.Save(record with { ArchiveId = Guid.NewGuid(), Seq = 0, ZipPath = "different.zip" }));
        repository.Save(record with { ArchiveId = Guid.NewGuid(), Seq = 10, ZipPath = "imported.zip" });
        Assert.Equal(11, repository.NextSequence(ticket));
        Assert.Equal(12, repository.NextSequence(ticket));
    }

    [Fact]
    public void InvalidDatabasePathIsReportedWithoutOpeningOutsideMewMew()
    {
        using var p = Provider(); var service = p.GetRequiredService<ZipDeKure>();
        var record = service.BuildArchive(Ticket(p), "report", []);
        Execute("UPDATE archives SET zip_path='../outside.zip'");
        Assert.Contains(service.VerifyArchive(record.ArchiveId).Mismatches, m => m.Kind == "ZipUnreadable");
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
    private sealed class FixedClock : IClock { public DateTimeOffset UtcNow => Now; public long UnixTimeSeconds => Now.ToUnixTimeSeconds(); }
}
