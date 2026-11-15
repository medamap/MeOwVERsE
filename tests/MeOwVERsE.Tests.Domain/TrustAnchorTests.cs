using System.Security.Cryptography;
using System.Text;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Infrastructure;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Archive.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Doctor.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class TrustAnchorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "anchor-" + Guid.NewGuid().ToString("N"));
    private string Connection => "Data Source=" + Path.Combine(root, "db");
    private TrustAnchorStore Store => new(Connection, root);
    public TrustAnchorTests()
    {
        Directory.CreateDirectory(root);
        using var db = new SqliteTicketingDatabase(Connection);
        Sql("INSERT INTO actors(actor_id,actor_kind,state,created_at,updated_at) VALUES('operator','human','active','now','now')");
    }
    private void Sql(string sql) { using var c = new SqliteConnection(Connection); c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
    private void Event(string id) => Sql($"INSERT INTO events VALUES('{id}','now','operator',NULL,'ProjectStarted','{{}}',0,0)");
    private string[] Codes() => new SqliteDoctorSource(Connection, root, root).Diagnose(DateTimeOffset.UtcNow).Select(d => d.Code).ToArray();
    [Fact] public void UnconfiguredIsWarningAndInitDoesNotOverwrite()
    {
        Assert.Contains("anchor-unconfigured", Codes()); Store.Initialize("operator");
        var config = File.ReadAllBytes(Path.Combine(root, ".mewmew-anchor/config.json"));
        Assert.Throws<IOException>(() => Store.Initialize("operator"));
        Assert.Equal(config, File.ReadAllBytes(Path.Combine(root, ".mewmew-anchor/config.json")));
    }
    [Fact] public void AdditionsAreUncoveredAndCheckpointClearsThem()
    {
        Event("a"); Store.Initialize("operator"); Store.Checkpoint("operator");
        Event("b"); Assert.Contains("anchor-uncovered", Codes()); Assert.DoesNotContain("anchor-prefix-mismatch", Codes());
        Store.Checkpoint("operator"); Assert.DoesNotContain("anchor-uncovered", Codes());
    }
    [Theory] [InlineData("UPDATE events SET payload_json='changed'")] [InlineData("DELETE FROM events")]
    public void AlterationRefusesCheckpoint(string sql)
    {
        Event("a"); Store.Initialize("operator"); Store.Checkpoint("operator"); Sql(sql);
        Assert.Contains("anchor-prefix-mismatch", Codes());
        var before = File.ReadAllBytes(Path.Combine(root, ".mewmew-anchor/anchors.jsonl"));
        Assert.Throws<InvalidDataException>(() => Store.Checkpoint("operator"));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(root, ".mewmew-anchor/anchors.jsonl")));
    }
    [Theory] [InlineData(false)] [InlineData(true)] public void InvalidLinesAreNotIgnored(bool partial)
    {
        Store.Initialize("operator"); Store.Checkpoint("operator");
        var path = Path.Combine(root, ".mewmew-anchor/anchors.jsonl");
        if (partial) File.AppendAllText(path, "{"); else File.WriteAllText(path, File.ReadAllText(path).Replace("trust-anchor-generation-v1", "altered"));
        Assert.Contains("anchor-invalid", Codes());
    }
    [Fact] public void MiddleGenerationTamperingInvalidatesWholeChain()
    {
        Store.Initialize("operator"); Store.Checkpoint("operator"); Store.Checkpoint("operator"); Store.Checkpoint("operator");
        var path = Path.Combine(root, ".mewmew-anchor/anchors.jsonl");
        var lines = File.ReadAllLines(path); lines[1] = lines[1].Replace("trust-anchor-generation-v1", "changed");
        File.WriteAllText(path, string.Join('\n', lines) + "\n");
        Assert.Contains("anchor-invalid", Codes());
        Assert.Throws<InvalidDataException>(() => Store.Checkpoint("operator"));
    }
    [Fact] public void RestoringActualOldBackupReportsRollback()
    {
        var backup = Path.Combine(root, "old.db");
        using (var c = new SqliteConnection(Connection))
        using (var target = new SqliteConnection("Data Source=" + backup)) { c.Open(); target.Open(); c.BackupDatabase(target); }
        Store.Initialize("operator"); Event("a"); Store.Checkpoint("operator");
        using (var old = new SqliteConnection("Data Source=" + backup))
        using (var current = new SqliteConnection(Connection)) { old.Open(); current.Open(); old.BackupDatabase(current); }
        Assert.Contains("anchor-rollback", Codes()); Assert.Contains("anchor-prefix-mismatch", Codes());
    }
    [Fact] public void OldDatabaseIsRollback()
    {
        Store.Initialize("operator"); Event("a"); Store.Checkpoint("operator"); Sql("DELETE FROM events");
        Assert.Contains("anchor-rollback", Codes());
    }
    [Fact] public void BlobActualBytesAreBound()
    {
        Sql("INSERT INTO archive_blobs VALUES('" + new string('a',64) + "',1,X'01')");
        Store.Initialize("operator"); Store.Checkpoint("operator"); Sql("UPDATE archive_blobs SET data=X'02'");
        Assert.Contains("anchor-prefix-mismatch", Codes());
    }
    [Fact] public void CalculationUsesOneBackupDespiteConcurrentSourceCommit()
    {
        Event("a"); Store.Initialize("operator");
        var first = Store.Checkpoint("operator", () => Event("b"));
        Assert.Equal(1, first.Tables.Single(t => t.Name == "events").Count);
        Assert.Contains("anchor-uncovered", Codes());
        Assert.Equal(2, Store.Checkpoint("operator").Tables.Single(t => t.Name == "events").Count);
    }
    [Fact] public void CanonicalEncodingHasIndependentGoldenVectorAndStrictTypes()
    {
        Assert.Equal("04000000000000000500010000000000000002c3a902fffffffffffffffe03000000000000000200ff040000000000000000",
            Convert.ToHexStringLower(TrustAnchorStore.Encode(new object?[] { null, "é", -2L, new byte[] { 0, 255 }, Array.Empty<object?>() })));
        Assert.Throws<EncoderFallbackException>(() => TrustAnchorStore.Encode("\ud800"));
        Assert.Throws<InvalidDataException>(() => TrustAnchorStore.Encode(ulong.MaxValue));
        Store.Initialize("operator");
        var g = Store.Checkpoint("operator");
        var table = g.Tables.Single(t => t.Name == "events");
        var input = new object?[] { "trust-anchor-table-v1", "events", table.Columns, Array.Empty<object?>() };
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(TrustAnchorStore.Encode(input))), table.Root);
    }
    [Fact] public void InvalidUtf8AndNonIntegerValuesRefuseCapture()
    {
        Store.Initialize("operator"); Event("a"); Sql("UPDATE events SET payload_json=CAST(X'80' AS TEXT)");
        Assert.Throws<DecoderFallbackException>(() => Store.Checkpoint("operator"));
        Sql("UPDATE events SET payload_json='{}'; PRAGMA ignore_check_constraints=ON; UPDATE events SET is_manual=1.5");
        Assert.Throws<InvalidDataException>(() => Store.Checkpoint("operator"));
    }
    [Fact] public void TruncatedValidChainIsRollbackAgainstConfiguredHighWater()
    {
        Store.Initialize("operator"); Store.Checkpoint("operator"); Store.Checkpoint("operator");
        var path = Path.Combine(root, ".mewmew-anchor/anchors.jsonl");
        File.WriteAllText(path, File.ReadLines(path).First() + "\n");
        Assert.Contains("anchor-rollback", Codes());
        Assert.Throws<InvalidDataException>(() => Store.Checkpoint("operator"));
    }
    [Fact] public void MissingOrUnregisteredActorCannotIssueAnchor()
    {
        Assert.Throws<UnauthorizedAccessException>(() => Store.Initialize("absent"));
        Assert.False(Directory.Exists(Path.Combine(root, ".mewmew-anchor")));
        Store.Initialize("operator");
        Assert.Throws<UnauthorizedAccessException>(() => Store.Checkpoint("system:zipdekure"));
    }
    private ServiceProvider Services()
    {
        var services = new ServiceCollection(); services.AddArchiveSqlite(Connection, root).AddJudgmentSqlite(Connection);
        return services.BuildServiceProvider();
    }
    [Theory] [InlineData(false)] [InlineData(true)] public void VerdictTailAndRecomputedChainCannotHideChanges(bool recompute)
    {
        using var provider = Services();
        var ticket = provider.GetRequiredService<TicketingService>().RegisterTicket("anchor", new("operator")).Value!.Id;
        var ledger = provider.GetRequiredService<IVerdictLedger>();
        Verdict New(string reason) => new(Guid.NewGuid(), ticket, VerdictStage.Stage1, VerdictDecision.Accept, null, reason, new("operator"), "human", "s", DateTimeOffset.UtcNow);
        var first = ledger.Append(New("first")).Verdict; var second = ledger.Append(New("second")).Verdict;
        Store.Initialize("operator"); Store.Checkpoint("operator");
        if (recompute)
        {
            // Reinsert valid recomputed verdicts, preserving IDs, order and timestamps.
            Sql("DELETE FROM verdicts");
            ledger.Append(new(first.VerdictId, ticket, first.Stage, first.Decision, null, "tampered", first.JudgeActorId, first.Model, first.SessionRef, first.DecidedAt));
            ledger.Append(second);
            Assert.DoesNotContain("verdict-chain", Codes());
        }
        else Sql($"DELETE FROM verdicts WHERE verdict_id='{second.VerdictId}'");
        Assert.Contains("anchor-prefix-mismatch", Codes());
        Assert.Throws<InvalidDataException>(() => Store.Checkpoint("operator"));
    }
    [Fact] public void ArchiveZipAndAllSnapshotDataCanBeConsistentYetDifferFromAnchor()
    {
        using var provider = Services();
        var ticket = provider.GetRequiredService<TicketingService>().RegisterTicket("anchor", new("operator")).Value!.Id;
        var file = Path.Combine(root, "source"); File.WriteAllText(file, "original");
        var zip = provider.GetRequiredService<ZipDeKure>();
        var first = zip.BuildArchive(ticket, "report", [new("data.txt", file)]);
        Store.Initialize("operator"); Store.Checkpoint("operator");
        // Build a second internally valid snapshot, then replace the original keyed records and ZIP.
        File.WriteAllText(file, "tampered"); var second = zip.BuildArchive(ticket, "report", [new("data.txt", file)]);
        Sql($"PRAGMA foreign_keys=OFF; DELETE FROM archive_entries WHERE archive_id='{first.ArchiveId}'; DELETE FROM archive_snapshots WHERE archive_id='{first.ArchiveId}'; DELETE FROM archives WHERE archive_id='{first.ArchiveId}'; UPDATE archives SET archive_id='{first.ArchiveId}' WHERE archive_id='{second.ArchiveId}'; UPDATE archive_entries SET archive_id='{first.ArchiveId}' WHERE archive_id='{second.ArchiveId}'; UPDATE archive_snapshots SET archive_id='{first.ArchiveId}' WHERE archive_id='{second.ArchiveId}'; PRAGMA foreign_keys=ON");
        File.Delete(Path.Combine(root, first.ZipPath));
        var codes = Codes();
        Assert.DoesNotContain("archive-snapshot-invalid", codes); Assert.DoesNotContain("archive-hash", codes); Assert.DoesNotContain("archive-manifest", codes);
        Assert.Contains("anchor-prefix-mismatch", codes);
        Assert.Throws<InvalidDataException>(() => Store.Checkpoint("operator"));
    }
    [Fact] public void ArchiveVerdictAndVersionAdditionsRemainValidAndOldVersionChangesAreDetected()
    {
        using var provider = Services();
        var ticket = provider.GetRequiredService<TicketingService>().RegisterTicket("anchor", new("operator")).Value!.Id;
        var ledger = provider.GetRequiredService<IVerdictLedger>();
        var file = Path.Combine(root, "source"); File.WriteAllText(file, "original");
        var zip = provider.GetRequiredService<ZipDeKure>();
        Store.Initialize("operator"); Store.Checkpoint("operator");
        ledger.Append(new(Guid.NewGuid(), ticket, VerdictStage.Stage1, VerdictDecision.Accept, null, "ok", new("operator"), "human", "s", DateTimeOffset.UtcNow));
        zip.BuildArchive(ticket, "report", [new("data.txt", file)]);
        Sql("INSERT INTO artifact_versions SELECT 'unreferenced',1,hash,size,'now','operator','manual' FROM archive_blobs LIMIT 1");
        Assert.DoesNotContain("anchor-prefix-mismatch", Codes()); Assert.Contains("anchor-uncovered", Codes());
        Store.Checkpoint("operator"); Assert.DoesNotContain("anchor-uncovered", Codes());
        Sql("UPDATE artifact_versions SET captured_by='changed'"); Assert.Contains("anchor-prefix-mismatch", Codes());
    }
    [Fact] public void DoctorKeepsAllPersistentFilesUnchanged()
    {
        Store.Initialize("operator"); Event("a"); Store.Checkpoint("operator");
        var paths = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        var bytes = paths.ToDictionary(p => p, File.ReadAllBytes);
        Codes(); Assert.Equal(paths.Order(), Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order());
        foreach (var p in paths) Assert.Equal(bytes[p], File.ReadAllBytes(p));
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
}
