using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class HandoffGateTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "handoff-gate-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();
    private ServiceProvider Provider()
    {
        Directory.CreateDirectory(root);
        var services = new ServiceCollection();
        services.AddConsultSqlite(Connection, root, "MewMew");
        return services.BuildServiceProvider();
    }
    private TicketId Seed(ServiceProvider provider, ActorId actor)
    {
        provider.GetRequiredService<RegistryService>().RegisterActor(new(actor, actor.Value, ActorKind.Human,
            DateTimeOffset.UtcNow, state: ActorState.Active, skillTags: [ConsultService.TopLevelTag], isBoss: actor.Value == "boss"));
        var ticket = provider.GetRequiredService<TicketingService>().RegisterTicket("audit target", actor).Value!.Id;
        using var db = new SqliteConnection(Connection); db.Open();
        using var command = db.CreateCommand(); command.CommandText = "UPDATE tickets SET status='in_review'"; command.ExecuteNonQuery();
        HandoffFixture.SeedInputs(Connection, Path.Combine(root, "MewMew"), ticket);
        return ticket;
    }
    // Compare every persistent table, including meta, so a rejected submission cannot hide ancillary writes.
    private string Snapshot()
    {
        using var db = new SqliteConnection(Connection); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name";
        var tables = new List<string>();
        using (var reader = command.ExecuteReader()) while (reader.Read()) tables.Add(reader.GetString(0));
        var rows = new List<string>();
        foreach (var table in tables)
        {
            command.CommandText = "SELECT * FROM \"" + table.Replace("\"", "\"\"") + "\" ORDER BY rowid";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var values = new object[reader.FieldCount]; reader.GetValues(values);
                rows.Add(table + JsonSerializer.Serialize(values));
            }
        }
        return string.Join("\n", rows);
    }

    [Theory]
    [InlineData("auditor", "no_handoff")]
    [InlineData("auditor", "not_confirmed")]
    [InlineData("auditor", "stale")]
    [InlineData("boss", "no_handoff")]
    [InlineData("boss", "not_confirmed")]
    [InlineData("boss", "stale")]
    public async Task EveryUnreadyStateRejectsWithoutAnyDatabaseWritesAndFlowUnlocks(string actorName, string state)
    {
        using var provider = Provider();
        var actor = new ActorId(actorName);
        var ticket = Seed(provider, actor);
        var handoff = provider.GetRequiredService<HandoffService>();
        if (state != "no_handoff")
        {
            var package = await HandoffFixture.Generate(provider, root, ticket, actor);
            if (state == "stale")
            {
                handoff.Confirm(package.Directory, actor, "session", "Reviewed purpose, principles and resume point.");
                provider.GetRequiredService<ITicketEventStore>().Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow,
                    actor, ticket, TicketEventKind.ReportRegistered, ReportId: Guid.NewGuid()));
                Assert.Equal("stale", handoff.GetStatus(package.Directory, actor, "session").State);
            }
        }
        Assert.Equal(state, handoff.GetStatus(ticket, actor, "session").State);
        var before = Snapshot();
        var error = Assert.Throws<HandoffNotReadyException>(() => Submit());
        Assert.Contains("Handoff " + state, error.Message);
        Assert.Equal(before, Snapshot());
        Assert.Empty(provider.GetRequiredService<IVerdictLedger>().GetAll());
        await HandoffFixture.Confirm(provider, root, ticket, actor, "session");
        var verdict = Submit();
        Assert.Equal(VerdictStage.FinalAudit, verdict.Verdict.Stage);
        Assert.Equal(TicketStatus.InReview, provider.GetRequiredService<ITicketRepository>().Get(ticket)!.Status);
        Assert.Single(provider.GetRequiredService<IVerdictLedger>().GetAll());
        RecordedVerdict Submit() => provider.GetRequiredService<ConsultService>().SubmitTopVerdict(actor, ticket,
            VerdictDecision.Accept, "evidence checked", "model", "session");
    }

    [Fact]
    public async Task ExactActorSessionTicketAndLatestPackageAreRequired()
    {
        using var provider = Provider();
        var actor = new ActorId("auditor");
        var ticket = Seed(provider, actor);
        var handoff = provider.GetRequiredService<HandoffService>();
        var package = await HandoffFixture.Generate(provider, root, ticket, actor);
        handoff.Confirm(package.Directory, new("other-actor"), "session", "understood");
        handoff.Confirm(package.Directory, actor, "other-session", "understood");
        Assert.Equal("not_confirmed", handoff.GetStatus(ticket, actor, "session").State);
        handoff.Confirm(package.Directory, actor, "session", "understood");
        Assert.True(handoff.GetStatus(ticket, actor, "session").AuditReady);
        var other = provider.GetRequiredService<TicketingService>().RegisterTicket("other ticket", actor).Value!.Id;
        Assert.Equal("no_handoff", handoff.GetStatus(other, actor, "session").State);
        // A later generation cannot inherit the previous package's confirmation.
        await HandoffFixture.Generate(provider, root, ticket, actor);
        Assert.Equal("not_confirmed", handoff.GetStatus(ticket, actor, "session").State);
        var before = Snapshot();
        Assert.Throws<HandoffNotReadyException>(() => provider.GetRequiredService<ConsultService>()
            .SubmitTopVerdict(actor, ticket, VerdictDecision.Accept, "checked", "model", "session"));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task ConfirmingAnOldPackageCannotMakeMaterialEventsCurrent()
    {
        using var provider = Provider();
        var actor = new ActorId("auditor");
        var ticket = Seed(provider, actor);
        var package = await HandoffFixture.Generate(provider, root, ticket, actor);
        var added = new TicketEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, ticket, TicketEventKind.InstructionRegistered);
        provider.GetRequiredService<ITicketEventStore>().Append(added);
        var handoff = provider.GetRequiredService<HandoffService>();
        handoff.Confirm(package.Directory, actor, "session", "understood");
        var status = handoff.GetStatus(ticket, actor, "session");
        Assert.True(status.Confirmed);
        Assert.Equal("stale", status.State);
        Assert.Equal(new[] { added.EventId }, status.MaterialEventsSinceHandoff);
        Assert.Equal(status.State, handoff.GetStatus(package.Directory, actor, "session").State);
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
}
