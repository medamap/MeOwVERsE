using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class MemoryRollupTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "memory-rollup-" + Guid.NewGuid().ToString("N"));
    private static readonly ActorId Actor = new("operator");
    private sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.Parse("2026-11-20T00:00:00Z");
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }
    private readonly Clock clock = new();
    private readonly ServiceProvider provider;
    private readonly string connection;
    public MemoryRollupTests()
    {
        Directory.CreateDirectory(root);
        connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "test.db"), Pooling = false }.ToString();
        var services = new ServiceCollection();
        services.AddConsultSqlite(connection, root, "MewMew");
        services.AddSingleton<IClock>(clock);
        provider = services.BuildServiceProvider();
        provider.GetRequiredService<RegistryService>().RegisterActor(new(Actor, "operator", ActorKind.Manual, clock.UtcNow,
            state: ActorState.Active, skillTags: [ConsultService.TopLevelTag]));
    }
    private MemoryItem Add(string id, MemoryImportance importance = MemoryImportance.Normal, string kind = "note",
        int days = 31, TicketId? ticket = null, string? body = null)
    {
        var item = new MemoryItem(id, importance, kind, body ?? "full body " + id, "ref:" + id, clock.UtcNow.AddDays(-days));
        provider.GetRequiredService<IConsultStore>().AppendMemory(item, Actor, ticket);
        return item;
    }
    private void Sql(string text)
    {
        using var c = new SqliteConnection(connection); c.Open();
        using var command = c.CreateCommand(); command.CommandText = text; command.ExecuteNonQuery();
    }
    [Fact]
    public async Task DigestIsStableBoundedTraceableAndContextUsesSummary()
    {
        var low = Add("low", MemoryImportance.Low, days: 40);
        var high = Add("high", MemoryImportance.High, "fact", body: new string('x', 250) + "TAIL");
        Add("high-earlier", MemoryImportance.High, "decision", days: 50);
        Add("critical", MemoryImportance.Critical);
        Add("existing-summary", kind: "summary");
        Add("fresh", days: 0);
        var memory = provider.GetRequiredService<MemoryService>();
        var summary = Assert.IsType<MemoryItem>(memory.RollupMemory(Actor));
        Assert.Equal("summary", summary.Kind);
        Assert.Equal(MemoryImportance.High, summary.Importance);
        Assert.StartsWith(MemoryService.MechanicalHeader + "\n", summary.Body);
        Assert.Equal(4, summary.Body.Split('\n').Length);
        Assert.True(summary.Body.IndexOf("high-earlier", StringComparison.Ordinal) < summary.Body.IndexOf("id=\"high\"", StringComparison.Ordinal));
        Assert.True(summary.Body.IndexOf("id=\"high\"", StringComparison.Ordinal) < summary.Body.IndexOf("id=\"low\"", StringComparison.Ordinal));
        Assert.Contains("importance=high; kind=fact; created_at=2026-10-20T00:00:00.0000000+00:00", summary.Body);
        Assert.Contains("source_ref=\"ref:high\"", summary.Body);
        Assert.DoesNotContain("TAIL", summary.Body);
        Assert.Equal(high.Body, memory.GetMemory(high.ItemId).Body);
        Assert.Equal(summary.ItemId, memory.GetMemory(low.ItemId).SupersededBy);
        Assert.Null(memory.GetMemory("critical").SupersededBy);
        Assert.Null(memory.GetMemory("existing-summary").SupersededBy);
        Assert.Null(memory.RollupMemory(Actor));
        Assert.DoesNotContain(memory.ListMemory(), m => m.ItemId == low.ItemId);
        var context = await provider.GetRequiredService<ContextService>().RegenerateAsync();
        Assert.Contains(summary.Body, context.Files["50_memory.md"]);
        Assert.DoesNotContain("TAIL", context.Files["50_memory.md"]);
        Assert.Contains("full body critical", context.Files["50_memory.md"]);
        Assert.Equal(high.Body, provider.GetRequiredService<ConsultService>().GetMemory(Actor, high.ItemId).Body);
    }
    [Fact]
    public void AgeBoundaryIsStrictAndCountBoundaryRetainsNewestCandidates()
    {
        Add("exact", days: 30); Add("older", days: 31); Add("fresh", days: 0);
        Add("critical", MemoryImportance.Critical, days: 100); Add("summary", kind: "summary", days: 100);
        var memory = provider.GetRequiredService<MemoryService>();
        var summary = memory.RollupMemory(Actor, keepCount: 3)!;
        Assert.Equal(summary.ItemId, memory.GetMemory("older").SupersededBy);
        Assert.Null(memory.GetMemory("exact").SupersededBy);
        Assert.Null(memory.RollupMemory(Actor, keepCount: 2));
        Assert.NotNull(memory.RollupMemory(Actor, keepCount: 1));
        Assert.Null(memory.GetMemory("fresh").SupersededBy);
        Assert.NotNull(memory.RollupMemory(Actor, keepCount: 0));
        Assert.Null(memory.RollupMemory(Actor, keepCount: 0));
    }
    [Fact]
    public void ScopeUsesAppendEventsAndNeverMixesTicketsWithProject()
    {
        var ticketing = provider.GetRequiredService<TicketingService>();
        var a = ticketing.RegisterTicket("a", Actor).Value!.Id;
        var b = ticketing.RegisterTicket("b", Actor).Value!.Id;
        Add("a", ticket: a); Add("b", ticket: b); Add("project");
        var memory = provider.GetRequiredService<MemoryService>();
        Assert.Contains("id=\"a\"", memory.RollupMemory(Actor, a)!.Body);
        Assert.Null(memory.GetMemory("b").SupersededBy);
        Assert.Null(memory.GetMemory("project").SupersededBy);
        Assert.Contains("id=\"project\"", memory.RollupMemory(Actor)!.Body);
        Assert.Null(memory.GetMemory("b").SupersededBy);
        Assert.Null(memory.RollupMemory(Actor, a));
        Assert.NotNull(memory.RollupMemory(Actor, b));
        Assert.Throws<KeyNotFoundException>(() => memory.RollupMemory(Actor, new TicketId("KKT-9999")));
    }
    [Fact]
    public void CountTiesAreOrdinalAndIdempotenceSurvivesReopen()
    {
        Add("z", days: 0); Add("a", days: 0); Add("m", days: 0);
        var memory = provider.GetRequiredService<MemoryService>();
        var summary = memory.RollupMemory(Actor, keepCount: 1)!;
        Assert.Null(memory.GetMemory("a").SupersededBy);
        Assert.Equal(summary.ItemId, memory.GetMemory("m").SupersededBy);
        Assert.Equal(summary.ItemId, memory.GetMemory("z").SupersededBy);
        var services = new ServiceCollection();
        services.AddConsultSqlite(connection, root, "MewMew"); services.AddSingleton<IClock>(clock);
        using var reopened = services.BuildServiceProvider();
        var persisted = reopened.GetRequiredService<MemoryService>();
        Assert.Null(persisted.RollupMemory(Actor, keepCount: 1));
        Assert.Equal("full body z", persisted.GetMemory("z").Body);
        Assert.Equal(summary, persisted.GetMemory(summary.ItemId));
    }

    [Fact]
    public void FailureRollsBackSummaryLinksAndEventsAndCanRetry()
    {
        Add("source");
        var events = provider.GetRequiredService<ITicketEventStore>().GetAll().Count;
        Sql("CREATE TRIGGER fail_link BEFORE UPDATE ON memory_items BEGIN SELECT RAISE(ABORT,'test'); END");
        var memory = provider.GetRequiredService<MemoryService>();
        Assert.Throws<SqliteException>(() => memory.RollupMemory(Actor));
        Assert.Single(memory.ListMemory());
        Assert.Null(memory.GetMemory("source").SupersededBy);
        Assert.Equal(events, provider.GetRequiredService<ITicketEventStore>().GetAll().Count);
        Sql("DROP TRIGGER fail_link");
        Assert.NotNull(memory.RollupMemory(Actor));
    }
    [Fact]
    public void InvalidParametersAndActorsCannotMutateMemory()
    {
        var memory = provider.GetRequiredService<MemoryService>();
        Assert.Throws<ArgumentOutOfRangeException>(() => memory.RollupMemory(Actor, maxAgeDays: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => memory.RollupMemory(Actor, keepCount: -1));
        Assert.Throws<UnauthorizedAccessException>(() => memory.RollupMemory(SystemActors.ZipDeKure));
        Assert.Throws<UnauthorizedAccessException>(() => memory.RollupMemory(new ActorId("missing")));
        Assert.Throws<KeyNotFoundException>(() => memory.GetMemory("missing"));
        Assert.Empty(memory.ListMemory());
    }
    public void Dispose() { provider.Dispose(); Directory.Delete(root, true); }
}
