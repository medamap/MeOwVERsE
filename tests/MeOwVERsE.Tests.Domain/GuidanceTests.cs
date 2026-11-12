using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class GuidanceTests
{
    private static ServiceProvider Provider(string connection = "Data Source=:memory:")
    {
        var services = new ServiceCollection();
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
