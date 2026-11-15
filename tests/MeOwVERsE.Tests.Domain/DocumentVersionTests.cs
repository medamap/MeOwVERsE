using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Doctor.Domain;
using MeOwVERsE.KittenKitten.Doctor.Infrastructure;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.KittenKitten.Verification.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class DocumentVersionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "document-" + Guid.NewGuid().ToString("N"));
    private string Mew => Path.Combine(root, "MewMew");
    private string Db => Path.Combine(root, "project.db");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();
    private static readonly ActorId Actor = new("gemini");
    public DocumentVersionTests() => Directory.CreateDirectory(Mew);
    private ServiceProvider Provider()
    {
        var services = new ServiceCollection(); services.AddVerificationSqlite(Connection); return services.BuildServiceProvider();
    }
    private TicketId Ticket(ServiceProvider p, string? instruction = null)
    {
        var service = p.GetRequiredService<TicketingService>();
        var id = service.RegisterTicket("document", Actor, TicketKind.Survey, instructionRef: instruction).Value!.Id;
        Assert.True(service.Transition(id, TicketStatus.Ready, Actor).Success);
        Assert.True(service.Transition(id, TicketStatus.InProgress, Actor).Success); return id;
    }
    private void Sql(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
    }
    [Fact]
    public async Task ReportCapturesRawBytesAndMissingBodyRollsBackIncludingProcessedTransition()
    {
        using var p = Provider(); var id = Ticket(p); byte[] bytes = [239, 187, 191, 0, 255, 13, 10];
        File.WriteAllBytes(Path.Combine(Mew, "report.md"), bytes);
        var service = p.GetRequiredService<VerificationService>();
        await service.RegisterReport(id, Actor, "report.md", [], root);
        var documents = p.GetRequiredService<DocumentVersionStore>();
        var version = Assert.Single(documents.Versions("report.md"));
        Assert.Equal(1, version.Version); Assert.Equal("report", version.Source); Assert.Equal(Actor.Value, version.CapturedBy);
        documents.Restore("report.md", Path.Combine(root, "out")); Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(root, "out")));
        var missing = Ticket(p);
        await Assert.ThrowsAsync<FileNotFoundException>(() => service.RegisterReport(missing, Actor, "missing.md", [], root, markProcessed: true));
        Assert.Empty(p.GetRequiredService<IReportRepository>().GetByTicket(missing));
        Assert.Equal(TicketStatus.InProgress, p.GetRequiredService<ITicketRepository>().Get(missing)!.Status);
        Assert.DoesNotContain(p.GetRequiredService<ITicketEventStore>().GetAll(), e => e.TicketId == missing && e.EventKind == TicketEventKind.ReportRegistered);
    }
    [Fact]
    public void CaptureIsIdempotentPreservesOldVersionsAndRestoreNeverOverwrites()
    {
        using var p = Provider(); var store = p.GetRequiredService<DocumentVersionStore>(); var file = Path.Combine(Mew, "原文.md");
        File.WriteAllBytes(file, [0, 255]); var v1 = store.Capture("原文.md", Mew, Actor, "manual");
        Assert.Equal(v1, store.Capture("原文.md", Mew, Actor, "manual"));
        File.WriteAllBytes(file, [128, 13, 10]); var v2 = store.Capture("原文.md", Mew, Actor, "manual");
        Assert.Equal(2, v2.Version); Assert.Equal(2, store.Versions("原文.md").Count);
        File.Delete(file);
        store.Restore("原文.md", Path.Combine(root, "old"), 1); Assert.Equal(new byte[] { 0, 255 }, File.ReadAllBytes(Path.Combine(root, "old")));
        store.Restore("原文.md", Path.Combine(root, "latest")); Assert.Equal(new byte[] { 128, 13, 10 }, File.ReadAllBytes(Path.Combine(root, "latest")));
        Assert.Throws<IOException>(() => store.Restore("原文.md", Path.Combine(root, "old")));
        Assert.Equal(new byte[] { 0, 255 }, File.ReadAllBytes(Path.Combine(root, "old")));
        Assert.Throws<InvalidOperationException>(() => store.Restore("原文.md", Path.Combine(root, "absent"), 3));
        Assert.False(File.Exists(Path.Combine(root, "absent")));
    }
    [Fact]
    public void DoctorDistinguishesAllThreeFindingsAndDoesNotChangeAnyBytes()
    {
        using (var p = Provider())
        {
            Ticket(p, "uncaptured.md"); Ticket(p, "diverged.md"); Ticket(p, "invalid.md");
            var store = p.GetRequiredService<DocumentVersionStore>();
            File.WriteAllText(Path.Combine(Mew, "diverged.md"), "original"); store.Capture("diverged.md", Mew, Actor, "instruction");
            File.WriteAllText(Path.Combine(Mew, "diverged.md"), "changed");
            File.WriteAllText(Path.Combine(Mew, "invalid.md"), "invalid"); store.Capture("invalid.md", Mew, Actor, "instruction");
        }
        Sql("UPDATE archive_blobs SET data=zeroblob(size) WHERE hash=(SELECT blob_hash FROM artifact_versions WHERE ref='invalid.md')");
        var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);
        var findings = new SqliteDoctorSource(Connection, root, Mew).Diagnose(DateTimeOffset.UtcNow);
        Assert.Contains(findings, f => f.Code == "document-uncaptured" && f.Subject == "uncaptured.md");
        Assert.Contains(findings, f => f.Code == "document-diverged" && f.Subject == "diverged.md" && f.Severity == DiagnosticSeverity.Warning);
        Assert.Contains(findings, f => f.Code == "document-version-invalid" && f.Subject == "invalid.md");
        Assert.Equal(before.Keys.Order(), Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order());
        foreach (var (file, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(file));
    }
    [Fact]
    public void CorruptBlobFailsRestoreAndRecaptureWithoutCreatingOutputOrVersion()
    {
        using var p = Provider(); var store = p.GetRequiredService<DocumentVersionStore>();
        File.WriteAllBytes(Path.Combine(Mew, "r.md"), [1, 2]); store.Capture("r.md", Mew, Actor, "manual");
        Sql("UPDATE archive_blobs SET data=zeroblob(size)");
        Assert.Throws<InvalidDataException>(() => store.Restore("r.md", Path.Combine(root, "out")));
        Assert.False(File.Exists(Path.Combine(root, "out")));
        Assert.Throws<InvalidDataException>(() => store.Capture("r.md", Mew, Actor, "manual")); Assert.Single(store.Versions("r.md"));
    }
    [Fact]
    public async Task CorruptExistingBodyBlobPreventsReportRegistration()
    {
        using var p = Provider(); var id = Ticket(p); var store = p.GetRequiredService<DocumentVersionStore>();
        File.WriteAllBytes(Path.Combine(Mew, "body.md"), [1, 2, 3]); store.Capture("body.md", Mew, Actor, "manual");
        Sql("UPDATE archive_blobs SET data=zeroblob(size)");
        await Assert.ThrowsAsync<InvalidDataException>(() => p.GetRequiredService<VerificationService>()
            .RegisterReport(id, Actor, "body.md", [], root));
        Assert.Empty(p.GetRequiredService<IReportRepository>().GetByTicket(id));
        Assert.Single(store.Versions("body.md"));
    }
    [Fact]
    public void DoctorTreatsLegacySchemaAsUncapturedWithoutMigrating()
    {
        using (var p = Provider()) Ticket(p, "legacy.md");
        Sql(LegacySessionSchema.RestoreV16 + "DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='15' WHERE key='schema_version'");
        var before = File.ReadAllBytes(Db);
        Assert.Contains(new SqliteDoctorSource(Connection, root, Mew).Diagnose(DateTimeOffset.UtcNow),
            f => f.Code == "document-uncaptured" && f.Subject == "legacy.md");
        Assert.Equal(before, File.ReadAllBytes(Db));
    }
    [Fact]
    public void MigrationFrom15IsAtomicAndKeepsCapturedArchiveBlobs()
    {
        using (var p = Provider()) p.GetRequiredService<DocumentVersionStore>().Versions("r.md");
        Sql(LegacySessionSchema.RestoreV16 + "DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='15' WHERE key='schema_version'; INSERT INTO archive_blobs VALUES('e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855',0,x''); CREATE TABLE artifact_versions(conflict TEXT)");
        Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(Connection));
        using (var c = new SqliteConnection(Connection))
        {
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT value FROM meta WHERE key='schema_version'"; Assert.Equal("15", cmd.ExecuteScalar());
            cmd.CommandText = "SELECT COUNT(*) FROM meta WHERE key='migration:0016'"; Assert.Equal(0L, cmd.ExecuteScalar());
        }
        Sql("DROP TABLE artifact_versions");
        using var migrated = Provider(); Assert.Empty(migrated.GetRequiredService<DocumentVersionStore>().Versions("r.md"));
        using var connection = new SqliteConnection(Connection); connection.Open(); using var count = connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM archive_blobs"; Assert.Equal(1L, count.ExecuteScalar());
    }
    [Theory]
    [InlineData("../outside")]
    [InlineData("/absolute")]
    [InlineData("..\\outside")]
    public void UnsafeReferencesAreRejected(string reference)
    {
        using var p = Provider(); var store = p.GetRequiredService<DocumentVersionStore>();
        Assert.Throws<ArgumentException>(() => store.Capture(reference, Mew, Actor, "manual"));
        Assert.Throws<ArgumentException>(() => store.Versions(reference));
        Assert.Throws<ArgumentException>(() => store.Restore(reference, Path.Combine(root, "out")));
    }
    public void Dispose() => Directory.Delete(root, true);
}
