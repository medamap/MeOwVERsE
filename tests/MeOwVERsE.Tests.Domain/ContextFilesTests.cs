using MessagePipe;
using MeOwVERsE.Common.Application;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class ContextFilesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0401-" + Guid.NewGuid().ToString("N"));
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "project.db"), Pooling = false }.ToString();
    public ContextFilesTests() => Directory.CreateDirectory(root);
    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock>(new FixedClock());
        services.AddTicketingSqlite(Connection).AddContextFiles(Connection, root, "CustomMewMew");
        var provider = services.BuildServiceProvider();
        _ = provider.GetRequiredService<TicketingService>();
        return provider;
    }
    private void Sql(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private string FileAt(string file) => Path.Combine(root, "ContextFiles", file);
    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }

    [Fact]
    public async Task EmptyDatabaseAndManualEditsAreRegeneratedWithoutRuntimeDocs_T_REG09()
    {
        await using var p = Provider();
        var service = p.GetRequiredService<ContextService>();
        var initial = await service.RegenerateAsync();
        Assert.Null(initial.Stamp.LastEventId);
        Assert.Equal(0, initial.Stamp.LastEventSequence);
        Assert.Equal(6, initial.Files.Count);
        Assert.All(initial.Files.Values, text => Assert.StartsWith("<!-- generated_at: 2026-11-13T00:00:00.0000000+00:00; last_event_id: none; last_event_sequence: 0 -->", text));
        Assert.Contains("../docs/MeOwVERsE_MV1_概要.md", initial.Files["00_purpose.md"]);
        Assert.False(Directory.Exists(Path.Combine(root, "docs")));
        foreach (var file in initial.Files.Keys) File.WriteAllText(FileAt(file), "manual edit");
        var regenerated = await service.RegenerateAsync();
        foreach (var (name, text) in initial.Files) Assert.Equal(text, regenerated.Files[name]);
        foreach (var (name, text) in service.GetContext()) Assert.Equal(initial.Files[name], text);
        Assert.Contains("未確認の手動操作の有無: なし", regenerated.Files["30_open_items.md"]);
    }

    [Fact]
    public async Task CommitSchedulesRegenerationRollbackDoesNotAndBurstConverges()
    {
        await using var p = Provider();
        var node = p.GetRequiredService<ContextRegenerationNode>();
        var hub = new CentralHub(); hub.Register(node); await hub.InitializeAsync();
        var ticket = p.GetRequiredService<TicketingService>().RegisterTicket("first", new("operator")).Value!;
        await Until(() => File.ReadAllText(FileAt("10_status.md")).Contains("first"));
        var before = p.GetRequiredService<IContextSource>().Read();
        Assert.NotNull(before.LastEventId);
        var notifications = 0;
        using var subscription = p.GetRequiredService<ISubscriber<ProjectEventsChanged>>().Subscribe(_ => notifications++);
        using (p.GetRequiredService<ITicketingTransaction>().Begin())
            p.GetRequiredService<ITicketEventStore>().Append(new(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"), DateTimeOffset.UtcNow,
                new("operator"), ticket.Id, TicketEventKind.StatusChanged));
        Assert.Equal(0, notifications);
        Assert.Equal(before.LastEventId, p.GetRequiredService<IContextSource>().Read().LastEventId);
        using (var transaction = p.GetRequiredService<ITicketingTransaction>().Begin())
        {
            p.GetRequiredService<ITicketEventStore>().Append(new(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"), DateTimeOffset.UtcNow,
                new("boss"), ticket.Id, TicketEventKind.ForceApplied, IsManual: true, Reason: "manual"));
            Assert.Equal(0, notifications);
            transaction.Commit();
        }
        Assert.Equal(1, notifications);
        for (var i = 0; i < 10; i++) p.GetRequiredService<TicketingService>().RegisterTicket($"burst{i}", new("operator"));
        await Until(() => File.ReadAllText(FileAt("10_status.md")).Contains("burst9"));
        var final = File.ReadAllText(FileAt("30_open_items.md"));
        Assert.Contains("last_event_id: ffffffff-ffff-ffff-ffff-ffffffffffff", final);
        Assert.Contains("未確認の手動操作の有無: あり", final);
        Assert.Null(node.LastFailure);
        Assert.Equal(12, p.GetRequiredService<IContextSource>().Read().LastEventSequence);
    }

    [Fact]
    public async Task CrossProviderChangesAreReconciledAndAcknowledgementsAreRespected()
    {
        await using var p = Provider();
        var node = p.GetRequiredService<ContextRegenerationNode>(); await node.InitializeAsync();
        await using var other = Provider();
        var ticket = other.GetRequiredService<TicketingService>().RegisterTicket("external", new("operator")).Value!;
        other.GetRequiredService<ITicketEventStore>().Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, new("boss"),
            ticket.Id, TicketEventKind.ForceApplied, IsManual: true));
        await Until(() => File.ReadAllText(FileAt("30_open_items.md")).Contains("未確認の手動操作の有無: あり"));
        Sql("CREATE TABLE manual_operation_notes(event_id TEXT, acknowledged_by TEXT, acknowledged_at TEXT); INSERT INTO manual_operation_notes SELECT event_id,'auditor','2026-11-13T00:00:00Z' FROM events WHERE is_manual=1;");
        var result = await p.GetRequiredService<ContextService>().RegenerateAsync();
        Assert.False(result.HasUnacknowledgedManualOperations);
    }

    [Fact]
    public async Task StagingFailurePreservesEveryOldFileAndConcurrentReadersSeeCompleteGeneration()
    {
        await using var p = Provider();
        var service = p.GetRequiredService<ContextService>();
        var initial = await service.RegenerateAsync();
        var storage = p.GetRequiredService<IContextStorage>();
        var broken = new Dictionary<string, string>(initial.Files) { ["00_purpose.md"] = "new content", ["../invalid"] = "fail after writes" };
        using (storage.BeginGeneration())
            Assert.Throws<IOException>(() => storage.Publish(broken));
        foreach (var (name, text) in initial.Files) Assert.Equal(text, File.ReadAllText(FileAt(name)));
        Assert.Empty(Directory.GetFileSystemEntries(root, ".context-link-*"));
        var writers = Enumerable.Range(0, 10).Select(_ => Task.Run(async () => await service.RegenerateAsync()));
        var reader = Task.Run(() => { for (var i = 0; i < 20; i++) Assert.Equal(6, storage.Read().Count); });
        await Task.WhenAll(writers.Append(reader));
    }

    [Fact]
    public async Task ConcurrentProvidersSerializeSnapshotAndPublication()
    {
        await using var first = Provider();
        await using var second = Provider();
        var writer = Task.Run(async () =>
        {
            for (var i = 0; i < 8; i++)
            {
                first.GetRequiredService<TicketingService>().RegisterTicket($"ordered{i}", new("operator"));
                await first.GetRequiredService<ContextService>().RegenerateAsync();
            }
        });
        var competing = Task.Run(async () =>
        {
            for (var i = 0; i < 8; i++) await second.GetRequiredService<ContextService>().RegenerateAsync();
        });
        await Task.WhenAll(writer, competing);
        Assert.Contains("ordered7", File.ReadAllText(FileAt("10_status.md")));
        Assert.Contains("last_event_sequence: 8", File.ReadAllText(FileAt("10_status.md")));
    }

    [Fact]
    public async Task DecisionsNewestFirstMemoryImportanceLimitAndMewMewReferences()
    {
        await using var p = Provider();
        p.GetRequiredService<TicketingService>().RegisterTicket("context", new("operator"), instructionRef: "Instructions/test.md");
        Sql("""
            INSERT INTO actors(actor_id,actor_kind,state,created_at,updated_at) VALUES('judge','human','active','2026-11-13','2026-11-13');
            INSERT INTO verdicts VALUES('older','KKT-0001','stage1','accept',NULL,'old',NULL,'judge','model','session-old','2026-11-12T00:00:00Z',NULL,'','hash-old');
            INSERT INTO verdicts VALUES('newer','KKT-0001','final_audit','accept',NULL,'new',NULL,'judge','model','session-new','2026-11-13T00:00:00Z',NULL,'hash-old','hash-new');
            CREATE TABLE memory_items(item_id TEXT,importance TEXT,kind TEXT,body TEXT,source_ref TEXT,created_at TEXT,superseded_by TEXT);
            INSERT INTO memory_items VALUES('critical','critical','fact','critical-body','source','2026-11-01T00:00:00Z',NULL);
            INSERT INTO memory_items VALUES('high','high','fact','high-body','source','2026-11-01T00:00:00Z',NULL);
            INSERT INTO memory_items VALUES('low','low','fact','low-body','source','2026-11-13T00:00:00Z',NULL);
            INSERT INTO memory_items VALUES('superseded','critical','fact','superseded-body','source','2026-11-13T00:00:00Z','critical');
            """);
        for (var i = 0; i < 55; i++) Sql($"INSERT INTO memory_items VALUES('normal{i:D2}','normal','note','normal-body-{i:D2}',NULL,'2026-11-13T00:00:00Z',NULL)");
        Directory.CreateDirectory(Path.Combine(root, "CustomMewMew", "Reports"));
        File.WriteAllText(Path.Combine(root, "CustomMewMew", "Reports", "last.md"), "resume evidence from MewMew");
        Sql("INSERT INTO reports VALUES('report','KKT-0001',1,'Reports/last.md','[]','judge','2026-11-13T00:00:00Z')");
        var result = await p.GetRequiredService<ContextService>().RegenerateAsync();
        Assert.Contains("resume evidence from MewMew", result.Files["30_open_items.md"]);
        var decisions = result.Files["20_decisions.md"];
        Assert.True(decisions.IndexOf("session-new", StringComparison.Ordinal) < decisions.IndexOf("session-old", StringComparison.Ordinal));
        Assert.Contains("judge=judge; model=model; session=session-new", decisions);
        Assert.Contains("entry_hash=hash-new", decisions);
        var memory = result.Files["50_memory.md"];
        Assert.Contains("上限 50 件", memory);
        Assert.Equal(50, memory.Split('\n').Count(line => line.StartsWith("- ")));
        Assert.True(memory.IndexOf("critical-body", StringComparison.Ordinal) < memory.IndexOf("high-body", StringComparison.Ordinal));
        Assert.True(memory.IndexOf("high-body", StringComparison.Ordinal) < memory.IndexOf("normal-body", StringComparison.Ordinal));
        Assert.DoesNotContain("low-body", memory); Assert.DoesNotContain("superseded-body", memory);
        Assert.Contains(Path.Combine(root, "CustomMewMew", "Instructions", "test.md"), result.Files["30_open_items.md"]);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-11-13T00:00:00Z");
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }
}
