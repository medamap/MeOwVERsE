using System.Text.Json;
using MessagePipe;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Doctor.Application;
using MeOwVERsE.KittenKitten.Doctor.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class ContextGcTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "context-gc-" + Guid.NewGuid().ToString("N"));
    private readonly ActorId actor = new("operator");
    private ServiceProvider provider = null!;
    private string Generations => Path.Combine(root, ".context-generations");
    private ContextGcService Gc => provider.GetRequiredService<ContextGcService>();
    private IContextStorage Storage => provider.GetRequiredService<IContextStorage>();
    private ITicketEventStore Events => provider.GetRequiredService<ITicketEventStore>();
    public Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        var services = new ServiceCollection();
        services.AddNyajestyPanels("Data Source=" + Path.Combine(root, "project.db") + ";Pooling=False", root, "MewMew");
        provider = services.BuildServiceProvider();
        provider.GetRequiredService<RegistryService>().RegisterActor(new(actor, "Operator", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active));
        return Task.CompletedTask;
    }
    private string[] Seed(int count)
    {
        var ids = new List<string>();
        for (var i = 0; i < count; i++)
        {
            using (Storage.BeginGeneration()) Storage.Publish(new Dictionary<string, string> { ["test.md"] = "complete" });
            var path = new DirectoryInfo(Path.Combine(root, "ContextFiles")).ResolveLinkTarget(true)!.FullName;
            ids.Add(Path.GetFileName(path));
            // Control storage creation order independently of random GUID names.
            Directory.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-10).AddMinutes(i));
            File.SetLastWriteTimeUtc(Path.Combine(path, "test.md"), DateTime.UtcNow.AddDays(-3));
            Directory.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-3));
        }
        return ids.ToArray();
    }
    [Fact]
    public void KeepsCurrentAndNewestFiveAndRecordsWorkspaceEvent()
    {
        var ids = Seed(8);
        // Current is deliberately the oldest: it must be protected independently of keep.
        Directory.Delete(Path.Combine(root, "ContextFiles"));
        Directory.CreateSymbolicLink(Path.Combine(root, "ContextFiles"), Path.Combine(Generations, ids[0]));
        var result = Gc.Prune(actor);
        Assert.Equal(ids.Skip(1).Take(2).Order(), result.Deleted.Order());
        Assert.Equal(ids.Take(1).Concat(ids.Skip(3)).Order(), result.Kept.Order());
        Assert.All(result.Deleted, id => Assert.False(Directory.Exists(Path.Combine(Generations, id))));
        Assert.All(result.Kept, id => Assert.True(Directory.Exists(Path.Combine(Generations, id))));
        var audit = Assert.Single(Events.GetAll(), e => e.EventKind == TicketEventKind.ContextGenerationsPruned);
        Assert.Null(audit.TicketId.Value); Assert.Equal(actor, audit.ActorId);
        var recorded = JsonSerializer.Deserialize<ContextGcResult>(audit.Reason!)!;
        Assert.Equal(result.Deleted, recorded.Deleted); Assert.Equal(result.Kept, recorded.Kept);
        Assert.Equal(result.OccurredAt, audit.OccurredAt);
    }
    [Fact]
    public void CreationTimeTiesUseOrdinalNameOrder()
    {
        var ids = Seed(4);
        var timestamp = DateTime.UtcNow.AddDays(-10);
        foreach (var id in ids) Directory.SetCreationTimeUtc(Path.Combine(Generations, id), timestamp);
        var newest = ids.OrderDescending(StringComparer.Ordinal).Take(2).Append(ids[^1]).Distinct().ToArray();
        Assert.Equal(newest.Order(), Gc.Prune(actor, keep: 2, minAgeHours: 0).Kept.Order());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SymlinksCannotBeDeletedAsGenerationsOrGenerationContents(bool inside)
    {
        var ids = Seed(3);
        var external = Path.Combine(root, "external");
        Directory.CreateDirectory(external);
        File.WriteAllText(Path.Combine(external, "preserved.md"), "preserve");
        var link = inside ? Path.Combine(Generations, ids[0], "link.md") : Path.Combine(Generations, Guid.NewGuid().ToString("N"));
        if (inside) File.CreateSymbolicLink(link, Path.Combine(external, "preserved.md"));
        else Directory.CreateSymbolicLink(link, external);
        Assert.Throws<IOException>(() => Gc.Prune(actor, keep: 1, minAgeHours: 0));
        Assert.All(ids, id => Assert.True(Directory.Exists(Path.Combine(Generations, id))));
        Assert.Equal("preserve", File.ReadAllText(Path.Combine(external, "preserved.md")));
    }
    [Fact]
    public void RecentFileModificationProtectsOldGenerationUntilAgeIsExplicitlyDisabled()
    {
        var ids = Seed(2);
        File.SetLastWriteTimeUtc(Path.Combine(Generations, ids[0], "test.md"), DateTime.UtcNow);
        Assert.Empty(Gc.Prune(actor, keep: 1).Deleted);
        Assert.Equal(ids.Take(1), Gc.Prune(actor, keep: 1, minAgeHours: 0).Deleted);
    }
    [Fact]
    public void DryRunDoesNotDeleteOrRecordIncludingTrash()
    {
        var ids = Seed(3);
        var trash = Path.Combine(Generations, $".gc-trash-{ids[0]}-123");
        Directory.Move(Path.Combine(Generations, ids[0]), trash);
        var before = Events.GetAll().Count;
        var result = Gc.Prune(actor, keep: 1, minAgeHours: 0, dryRun: true);
        Assert.Equal(ids.Skip(1).Take(1), result.Deleted);
        Assert.Single(result.RecoveredTrash);
        Assert.True(Directory.Exists(trash));
        Assert.True(Directory.Exists(Path.Combine(Generations, ids[1])));
        Assert.Equal(before, Events.GetAll().Count);
    }
    [Fact]
    public void InterruptedDeletionIsDiagnosedReadOnlyThenRecovered()
    {
        var ids = Seed(2);
        var trash = Path.Combine(Generations, $".gc-trash-{ids[0]}-123");
        Directory.Move(Path.Combine(Generations, ids[0]), trash);
        var finding = Assert.Single(provider.GetRequiredService<DoctorService>().Diagnose(), d => d.Code == "context-gc-trash-leftover");
        Assert.Equal(DiagnosticSeverity.Warning, finding.Severity);
        Assert.True(Directory.Exists(trash));
        Assert.Single(Gc.Prune(actor).RecoveredTrash);
        Assert.False(Directory.Exists(trash));
    }
    [Fact]
    public async Task GenerationLeaseBlocksGcAndGcLeaseBlocksPublication()
    {
        Seed(2);
        Task<ContextGcResult> gc;
        using (Storage.BeginGeneration())
        {
            gc = Task.Run(() => Gc.Prune(actor, keep: 1, minAgeHours: 0));
            await Task.Delay(150);
            Assert.False(gc.IsCompleted);
        }
        await gc.WaitAsync(TimeSpan.FromSeconds(10));
        // Synchronous event subscribers run before GC releases the filesystem lease.
        using var subscriber = provider.GetRequiredService<MessagePipe.ISubscriber<ProjectEventsChanged>>().Subscribe(_ =>
        {
            var publisher = Task.Run(() => { using (Storage.BeginGeneration()) Storage.Publish(new Dictionary<string, string> { ["test.md"] = "new" }); });
            Assert.False(publisher.Wait(150));
            publication = publisher;
        });
        Gc.Prune(actor);
        await publication!.WaitAsync(TimeSpan.FromSeconds(10));
    }
    private Task? publication;
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnknownEntryStopsBeforeAnyDeletion(bool directory)
    {
        var ids = Seed(4);
        var trash = Path.Combine(Generations, $".gc-trash-{ids[0]}-123");
        Directory.Move(Path.Combine(Generations, ids[0]), trash);
        ids = ids.Skip(1).ToArray();
        var unknown = Path.Combine(Generations, "user-data");
        if (directory) Directory.CreateDirectory(unknown); else File.WriteAllText(unknown, "preserve");
        Assert.Throws<IOException>(() => Gc.Prune(actor, keep: 1, minAgeHours: 0));
        Assert.All(ids, id => Assert.True(Directory.Exists(Path.Combine(Generations, id))));
        Assert.True(Directory.Exists(trash));
        Assert.Empty(Events.GetAll());
    }
    [Theory]
    [InlineData(0, 24)]
    [InlineData(1, -1)]
    [InlineData(1, double.NaN)]
    [InlineData(1, double.PositiveInfinity)]
    public void InvalidOptionsAreRejected(int keep, double age) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Gc.Prune(actor, keep, age));
    public async Task DisposeAsync() { await provider.DisposeAsync(); Directory.Delete(root, true); }
}
