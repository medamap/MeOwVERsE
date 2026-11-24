using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;
using System.Reflection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class GuidanceTests
{
    private static ServiceProvider Provider(string connection = "Data Source=:memory:", IClock? clock = null)
    {
        var services = new ServiceCollection();
        if (clock is not null) services.AddSingleton(clock);
        services.AddTicketingSqlite(connection).AddRegistrySqlite(connection);
        var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<RegistryService>();
        if (registry.GetActor(new("boss")) is null)
        {
            registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
            registry.RegisterActor(new(new("worker"), "Worker", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active));
        }
        return provider;
    }
    private sealed class TestClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.Parse("2026-11-20T01:02:03Z");
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }
    private static GuidanceService CreateMilestone(ServiceProvider provider)
    {
        var guidance = provider.GetRequiredService<GuidanceService>();
        guidance.DefineStrategy(new(), new("boss"));
        var milestone = guidance.Create("D1", "Development", "/tmp", new("boss"));
        Assert.Null(milestone.ProgressNote);
        Assert.Null(milestone.ProgressNoteAt);
        Assert.Null(milestone.ProgressNoteBy);
        return guidance;
    }
    [Fact]
    public void ProgressNoteIsTrimmedAndPersistsWithTimestampActorAndOneEvent()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var connection = $"Data Source={file};Pooling=False";
        var clock = new TestClock();
        try
        {
            DevelopmentMilestone updated;
            TicketEvent[] history;
            using (var p = Provider(connection, clock))
            {
                var guidance = CreateMilestone(p);
                var events = p.GetRequiredService<ITicketEventStore>();
                var before = events.GetAll().Count;
                updated = guidance.UpdateProgressNote("D1", " \n 表示の実装はほぼ完了。 \t", new("worker"));
                Assert.Equal("表示の実装はほぼ完了。", updated.ProgressNote);
                Assert.Equal(clock.UtcNow, updated.ProgressNoteAt);
                Assert.Equal("worker", updated.ProgressNoteBy);
                Assert.Equal(updated, Assert.Single(guidance.Milestones()));
                history = events.GetAll().ToArray();
                Assert.Equal(before + 1, history.Length);
                var entry = Assert.Single(history, e => e.EventKind == TicketEventKind.MilestoneProgressNoteUpdated);
                Assert.Equal("D1", entry.Guidance!.MilestoneId);
                Assert.Equal(updated.ProgressNote, entry.Guidance.Body);
                Assert.Equal(new("worker"), entry.ActorId);
                Assert.Equal(clock.UtcNow, entry.OccurredAt);
            }
            using var reopened = Provider(connection);
            Assert.Equal(updated, Assert.Single(reopened.GetRequiredService<GuidanceService>().Milestones()));
            Assert.Equal(history, reopened.GetRequiredService<ITicketEventStore>().GetAll());
        }
        finally { File.Delete(file); }
    }
    [Fact]
    public void ProgressNoteOverwriteReplacesMetadataAndPreservesEventHistory()
    {
        var clock = new TestClock();
        using var p = Provider(clock: clock);
        var guidance = CreateMilestone(p);
        guidance.UpdateProgressNote("D1", "First", new("boss"));
        var firstAt = clock.UtcNow;
        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        var note = new string('x', 2000);
        var updated = guidance.UpdateProgressNote("D1", " " + note + " ", new("worker"));
        Assert.Equal(note, updated.ProgressNote);
        Assert.Equal(clock.UtcNow, updated.ProgressNoteAt);
        Assert.Equal("worker", updated.ProgressNoteBy);
        Assert.Equal(updated, Assert.Single(guidance.Milestones()));
        var history = p.GetRequiredService<ITicketEventStore>().GetAll()
            .Where(e => e.EventKind == TicketEventKind.MilestoneProgressNoteUpdated).ToArray();
        Assert.Equal(new[] { "First", note }, history.Select(e => e.Guidance!.Body));
        Assert.Equal(firstAt, history[0].OccurredAt);
        Assert.Equal(clock.UtcNow, history[1].OccurredAt);
    }
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\n ")]
    [InlineData("overlength")]
    public void InvalidProgressNoteLeavesMilestoneAndEventsUnchanged(string? note)
    {
        using var p = Provider();
        var guidance = CreateMilestone(p);
        var before = guidance.UpdateProgressNote("D1", "Existing", new("boss"));
        var events = p.GetRequiredService<ITicketEventStore>();
        var history = events.GetAll().ToArray();
        if (note == "overlength") note = " " + new string('x', 2001) + " ";
        Assert.ThrowsAny<ArgumentException>(() => guidance.UpdateProgressNote("D1", note!, new("worker")));
        Assert.Equal(before, Assert.Single(guidance.Milestones()));
        Assert.Equal(history, events.GetAll());
    }
    [Fact]
    public void ClosedMilestoneRejectsProgressNoteWithoutChangingMilestoneOrEvents()
    {
        using var p = Provider();
        var guidance = CreateMilestone(p);
        guidance.UpdateProgressNote("D1", "Existing", new("boss"));
        var before = guidance.Close("D1", new("boss"));
        var events = p.GetRequiredService<ITicketEventStore>();
        var history = events.GetAll().ToArray();
        var error = Assert.Throws<InvalidOperationException>(() => guidance.UpdateProgressNote("D1", "New", new("worker")));
        Assert.Equal("Milestone is closed.", error.Message);
        Assert.Equal(before, Assert.Single(guidance.Milestones()));
        Assert.Equal(history, events.GetAll());
    }
    [Fact]
    public void MissingMilestoneRejectsProgressNoteWithoutChangingMilestonesOrEvents()
    {
        using var p = Provider();
        var guidance = CreateMilestone(p);
        var before = guidance.Milestones().ToArray();
        var events = p.GetRequiredService<ITicketEventStore>();
        var history = events.GetAll().ToArray();
        Assert.Throws<ArgumentException>(() => guidance.UpdateProgressNote("missing", "New", new("boss")));
        Assert.Equal(before, guidance.Milestones());
        Assert.Equal(history, events.GetAll());
    }
    [Fact]
    public void MilestoneStoreInsertPersistsProgressNoteFields()
    {
        using var p = Provider();
        var store = p.GetRequiredService<IGuidanceStore>();
        var at = DateTimeOffset.Parse("2026-11-20T01:02:03Z");
        var milestone = new DevelopmentMilestone("D1", "Development", "/tmp", "milestone/D1", "active", at,
            ProgressNote: "Already started", ProgressNoteAt: at, ProgressNoteBy: "worker");
        store.SaveMilestone(milestone);
        Assert.Equal(milestone, Assert.Single(store.Milestones()));
    }
    [Fact]
    public void V19MigrationPreservesMilestoneAndAddsNullableProgressNoteColumns()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var connection = $"Data Source={file};Pooling=False";
        try
        {
            using (var c = new SqliteConnection(connection))
            {
                c.Open();
                using var command = c.CreateCommand();
                var migrations = (string[])typeof(SqliteTicketingDatabase).GetField("Migrations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
                command.CommandText = "CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL);" + string.Join("\n", migrations.Take(19)) + """
                    INSERT INTO meta VALUES('schema_version','19');
                    INSERT INTO dev_milestones VALUES('D1','Development','/tmp','milestone/D1','active','2026-11-20T01:02:03Z',NULL);
                    """;
                command.ExecuteNonQuery();
            }
            using (var db = new SqliteTicketingDatabase(connection))
            {
                var milestone = Assert.Single(new SqliteGuidanceStore(db).Milestones());
                Assert.Equal(new DevelopmentMilestone("D1", "Development", "/tmp", "milestone/D1", "active",
                    DateTimeOffset.Parse("2026-11-20T01:02:03Z")), milestone);
            }
            using var c2 = new SqliteConnection(connection);
            c2.Open();
            using var check = c2.CreateCommand();
            check.CommandText = "SELECT value FROM meta WHERE key='schema_version'";
            Assert.Equal("24", check.ExecuteScalar());
            check.CommandText = "SELECT COUNT(*) FROM dev_milestones WHERE progress_note IS NULL AND progress_note_at IS NULL AND progress_note_by IS NULL";
            Assert.Equal(1L, check.ExecuteScalar());
            check.CommandText = "SELECT COUNT(*) FROM meta WHERE key='migration:0020'";
            Assert.Equal(1L, check.ExecuteScalar());
            check.CommandText = "SELECT value FROM meta WHERE key='selection_model'";
            Assert.Equal("root-identity-v21", check.ExecuteScalar());
            check.CommandText = "SELECT COUNT(*) FROM meta WHERE key='migration:0021'";
            Assert.Equal(1L, check.ExecuteScalar());
            using var reopened = new SqliteTicketingDatabase(connection);
            Assert.Null(Assert.Single(new SqliteGuidanceStore(reopened).Milestones()).ProgressNote);
        }
        finally { File.Delete(file); }
    }
    [Fact]
    public void MilestonesStrategyAndMembershipAreProjectScopedAndPersistAcrossRestart()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var connection = $"Data Source={file};Pooling=False";
        try
        {
            TicketId id;
            using (var p = Provider(connection))
            {
                var g = p.GetRequiredService<GuidanceService>();
                id = p.GetRequiredService<TicketingService>().RegisterTicket("work", new("boss"), TicketKind.Chore).Value!.Id;
                Assert.Throws<InvalidOperationException>(() => g.ValidateBranch(id, "/tmp", "ticket/" + id, "develop"));
                Assert.Throws<InvalidOperationException>(() => g.DefineStrategy(new(), new("worker")));
                Assert.Throws<ArgumentException>(() => g.DefineStrategy(new(MilestonePattern: "oops"), new("boss")));
                g.DefineStrategy(new("trunk", "integration", "release/<id>", "work/<ticket-id>"), new("boss"));
                g.Create("D1", "Development", "/tmp", new("boss"));
                g.Assign("D1", id, new("boss"));
                g.ValidateBranch(id, "/tmp", "work/" + id, "release/D1");
                Assert.Throws<InvalidOperationException>(() => g.ValidateBranch(id, "/tmp", "ticket/" + id, "release/D1"));
                Assert.Throws<InvalidOperationException>(() => g.ValidateBranch(id, "/other", "work/" + id, "release/D1"));
                Assert.Single(g.Members("D1"));
                g.SetTemplate(new("custom", JunctureKind.MilestoneStart, "v1", "First"), new("boss"));
                var presentation = g.Present(g.Detect().Single(j => j.Kind == JunctureKind.MilestoneStart).Id, new("worker"));
                g.SetTemplate(new("custom", JunctureKind.MilestoneStart, "v2", "Second"), new("boss"));
                Assert.Throws<InvalidOperationException>(() => g.SetTemplate(new("custom", JunctureKind.MilestoneStart, "v1", "changed"), new("boss")));
                Assert.Throws<InvalidOperationException>(() => g.Complete(presentation.EventId, new("worker"), "done", "approve"));
                var completed = g.Complete(presentation.EventId, new("boss"), "checked", "approved");
                Assert.Equal("v1", completed.Guidance!.TemplateVersion);
                Assert.Equal("First", completed.Guidance.Body);
                Assert.Equal("approved", completed.Guidance.BossDecision);
                Assert.Throws<InvalidOperationException>(() => g.Complete(presentation.EventId, new("boss"), "done", "approve"));
                g.Close("D1", new("boss"));
                Assert.Throws<InvalidOperationException>(() => g.Assign("D1", id, new("boss")));
                Assert.Throws<InvalidOperationException>(() => g.ValidateBranch(id, "/tmp", "work/" + id, "release/D1"));
            }
            using var reopened = Provider(connection);
            var guidance = reopened.GetRequiredService<GuidanceService>();
            Assert.Equal("closed", Assert.Single(guidance.Milestones()).State);
            Assert.Equal(id, Assert.Single(guidance.Members("D1")).Id);
            Assert.Equal("v2", guidance.Template(JunctureKind.MilestoneStart).Version);
            Assert.True(guidance.Detect().Single(j => j.Kind == JunctureKind.MilestoneStart).Completed);
        }
        finally { File.Delete(file); }
    }
    [Fact]
    public void ProjectStartIsDetectedBeforeStrategyAndKeepsItsIdentityWhenStrategyIsDefined()
    {
        using var p = Provider();
        var g = p.GetRequiredService<GuidanceService>();
        var boss = new ActorId("boss");
        p.GetRequiredService<TicketingService>().RegisterTicket("Initial ticket", boss);
        var start = Assert.Single(g.Detect(true));
        Assert.Equal(JunctureKind.ProjectStart, start.Kind);
        g.Present(start.Id, boss);
        g.DefineStrategy(new(), boss);
        Assert.Equal(start.Id, Assert.Single(g.Detect()).Id);
        Assert.Empty(g.Detect(true));
        Assert.Throws<ArgumentException>(() => g.SetTemplate(new("builtin/ProjectStart", JunctureKind.ProjectStart, "1", "replace"), boss));
    }

    [Fact]
    public void EveryJunctureCanBeReconciledPresentedAndCompletedWithoutLosingMissingEvidence()
    {
        using var p = Provider();
        var g = p.GetRequiredService<GuidanceService>();
        var events = p.GetRequiredService<ITicketEventStore>();
        var boss = new ActorId("boss");
        g.DefineStrategy(new(), boss);
        g.Create("D1", "Development", "/tmp", boss);
        var ticket = p.GetRequiredService<TicketingService>().RegisterTicket("work", boss, TicketKind.Chore).Value!;
        g.Assign("D1", ticket.Id, boss);
        void Append(TicketEventKind kind, TicketStatus? to = null, VcsEvidence? vcs = null) =>
            events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, boss, ticket.Id, kind, To: to, Vcs: vcs));
        Append(TicketEventKind.StatusChanged, TicketStatus.InProgress);
        Append(TicketEventKind.ForceApplied, TicketStatus.Accepted);
        var link = Guid.NewGuid();
        var vcs = new VcsEvidence(Guid.NewGuid(), link, "create", "/tmp", "github", "ticket/" + ticket.Id, "milestone/D1", "https://example.invalid/pr/1", "open", null);
        Append(TicketEventKind.VcsOperationCompleted, vcs: vcs);
        g.Close("D1", boss);
        g.PrepareDelivery(boss, "Publish v1");
        var missing = g.Detect(true);
        Assert.Equal(Enum.GetValues<JunctureKind>().Order(), missing.Select(j => j.Kind).Order());
        Assert.All(missing, j => Assert.False(j.Presented));
        Assert.False(missing.Single(j => j.Kind == JunctureKind.BeforeMerge).Passed);
        Append(TicketEventKind.VcsOperationStarted, vcs: vcs with { Operation = "merge", OperationId = Guid.NewGuid() });
        Assert.True(g.Detect(true).Single(j => j.Kind == JunctureKind.BeforeMerge).Passed);
        Assert.Equal(7, g.Detect().Count);
        foreach (var juncture in missing)
        {
            var presented = g.Present(juncture.Id, boss);
            Assert.Equal("1", presented.Guidance!.TemplateVersion);
            Assert.False(string.IsNullOrWhiteSpace(presented.Guidance.Body));
            g.Complete(presented.EventId, boss, "Checks performed", "Approved with recorded reasoning");
        }
        Assert.Empty(g.Detect(true));
        Assert.All(g.Detect(), j => { Assert.True(j.Presented); Assert.True(j.Completed); });
        var history = events.GetAll();
        Assert.Equal(7, history.Count(e => e.EventKind == TicketEventKind.WizardPresented));
        Assert.Equal(7, history.Count(e => e.EventKind == TicketEventKind.WizardCompleted && e.ApprovedBy == boss));
    }
}
