using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class HandoffTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0402-" + Guid.NewGuid().ToString("N"));
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "project.db"), Pooling = false }.ToString();
    private string Output => Path.Combine(root, "handoff");
    public HandoffTests() => Directory.CreateDirectory(root);
    private ServiceProvider Provider(bool seed = true)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock>(new FixedClock());
        services.AddTicketingSqlite(Connection).AddContextFiles(Connection, root, "MewMew");
        var p = services.BuildServiceProvider();
        var ticketing = p.GetRequiredService<TicketingService>();
        if (seed)
        {
            ticketing.RegisterTicket("handoff target", new("operator"), instructionRef: "Instructions/target.md");
            Directory.CreateDirectory(Path.Combine(root, "MewMew", "Instructions"));
            File.WriteAllText(Path.Combine(root, "MewMew", "Instructions", "target.md"), "Implement target, preserving the invariants.");
            File.WriteAllText(Path.Combine(root, "MewMew", "latest.zip"), "archive bytes");
            Sql("INSERT INTO archives(archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at) VALUES('archive','KKT-0001',1,'accept','latest.zip','hash','manifest.json','2026-11-13T00:00:00Z')");
        }
        return p;
    }
    private void Sql(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var command = c.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private static ITicketEventStore Events(ServiceProvider p) => p.GetRequiredService<ITicketEventStore>();
    private static HandoffService Service(ServiceProvider p) => p.GetRequiredService<HandoffService>();
    private Task<GeneratedHandoff> Generate(ServiceProvider p) => Service(p).GenerateAsync(new("KKT-0001"), new("operator"), Output);

    [Theory]
    [InlineData("instruction_ref")]
    [InlineData("instruction_missing")]
    [InlineData("instruction_empty")]
    [InlineData("archive_row")]
    [InlineData("archive_file")]
    public async Task MissingRequiredInputsFailWithoutPublishing(string missing)
    {
        await using var p = Provider();
        switch (missing)
        {
            case "instruction_ref": Sql("UPDATE tickets SET instruction_ref=NULL"); break;
            case "instruction_missing": File.Delete(Path.Combine(root, "MewMew", "Instructions", "target.md")); break;
            case "instruction_empty": File.WriteAllText(Path.Combine(root, "MewMew", "Instructions", "target.md"), "  "); break;
            case "archive_row": Sql("DELETE FROM archives"); break;
            case "archive_file": File.Delete(Path.Combine(root, "MewMew", "latest.zip")); break;
        }
        if (missing == "instruction_missing") await Assert.ThrowsAsync<FileNotFoundException>(() => Generate(p));
        else await Assert.ThrowsAsync<InvalidDataException>(() => Generate(p));
        Assert.False(Directory.Exists(Output));
        Assert.DoesNotContain(Events(p).GetAll(), e => e.EventKind == TicketEventKind.HandoffGenerated);
        Assert.Empty(Directory.GetDirectories(root, ".handoff-stage-*"));
    }

    [Fact]
    public async Task PackageContainsSummaryEvidenceAndManualOperations_T_REG02_T_E2E03()
    {
        await using var p = Provider();
        var manual = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        Events(p).Append(new(manual, DateTimeOffset.UtcNow, new("boss"), new("KKT-0001"), TicketEventKind.ForceApplied,
            Reason: "manual recovery", IsManual: true));
        Sql("""
            INSERT INTO actors(actor_id,actor_kind,state,created_at,updated_at) VALUES('auditor','human','active','2026-11-13','2026-11-13');
            INSERT INTO verdicts VALUES('signed','KKT-0001','final_audit','accept',NULL,'evidence',NULL,'auditor','model','audit-session','2026-11-13T00:00:00Z',NULL,'','signature');
            UPDATE tickets SET status='ready',previous_status='interrupted';
            """);
        var result = await Generate(p);
        Assert.Equal(manual.ToString("D"), result.Manifest.Stamp.LastEventId);
        Assert.Equal(2, result.Manifest.Stamp.LastEventSequence);
        Assert.Equal(DateTimeOffset.Parse("2026-11-13T00:00:00Z"), result.Manifest.Stamp.GeneratedAt);
        Assert.Equal(new[] { manual.ToString("D") }, result.Manifest.UnconfirmedManualEventIds);
        var files = Directory.GetFiles(Output, "*", SearchOption.AllDirectories);
        Assert.Equal(10, files.Length);
        string Read(string name) => File.ReadAllText(Path.Combine(Output, name));
        Assert.Contains("目的と原則", Read("ContextFiles/00_purpose.md"));
        Assert.Contains("handoff target", Read("ContextFiles/10_status.md"));
        Assert.Contains("judge=auditor; model=model; session=audit-session", Read("ContextFiles/20_decisions.md"));
        Assert.Contains("entry_hash=signature", Read("ContextFiles/20_decisions.md"));
        Assert.Contains("resume_status=interrupted", Read("ContextFiles/30_open_items.md"));
        Assert.Contains("manual recovery", Read("ContextFiles/30_open_items.md"));
        Assert.Contains("未確認の手動操作の有無: あり", Read("handoff.md"));
        Assert.Contains("KKT-0001", Read("ContextFiles/40_next.md"));
        Assert.Contains("Implement target", Read("instruction.md"));
        Assert.Equal(Path.Combine(root, "MewMew", "latest.zip") + "\n", Read("archive-reference.txt"));
        foreach (var file in files.Where(f => f.EndsWith(".md") && !f.EndsWith("instruction.md")))
            Assert.Contains("last_event_sequence: 2", File.ReadAllText(file));
        await Assert.ThrowsAsync<IOException>(() => Generate(p));
        Assert.Equal(result.Manifest.HandoffId, Service(p).Confirm(Output, new("auditor"), "new-session", "I understand the recovery and resume point.").Handoff!.HandoffId);
    }

    [Fact]
    public async Task ConfirmationRoundTripsExactStampActorSessionAndManualEvidenceAndDetectsUnconfirmedAudit()
    {
        await using (var p = Provider())
        {
            Events(p).Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, new("boss"), new("KKT-0001"), TicketEventKind.ForceApplied, IsManual: true));
            await Generate(p);
            Assert.False(Service(p).GetStatus(Output, new("auditor"), "new-session").AuditReady);
            var audit = new TicketEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, new("auditor"), new("KKT-0001"), TicketEventKind.VerdictRegistered, SessionRef: "new-session");
            Events(p).Append(audit);
            Assert.Equal(new[] { audit.EventId }, Service(p).GetStatus(Output, new("auditor"), "new-session").AuditEventsWithoutConfirmation);
            Assert.Throws<ArgumentException>(() => Service(p).Confirm(Output, new("auditor"), "new-session", " "));
            var confirmation = Service(p).Confirm(Output, new("auditor"), "new-session", "Reviewed the target, decisions, recovery and manual operations.");
            Assert.Equal(new ActorId("auditor"), confirmation.ActorId);
            Assert.Equal(DateTimeOffset.Parse("2026-11-13T00:00:00Z"), confirmation.OccurredAt);
            Assert.Equal(JsonSerializer.Serialize(Events(p).GetAll().Single(e => e.EventKind == TicketEventKind.HandoffGenerated).Handoff), JsonSerializer.Serialize(confirmation.Handoff));
        }
        await using var reopened = Provider(false);
        var status = Service(reopened).GetStatus(Output, new("auditor"), "new-session");
        Assert.True(status.Confirmed); Assert.False(status.AuditReady);
        Assert.Equal("stale", status.State);
        Assert.Single(status.MaterialEventsSinceHandoff); // The audit arrived after the package snapshot.
        Assert.Single(status.UnconfirmedManualEventIds);
        Assert.Single(status.AuditEventsWithoutConfirmation); // Later confirmation cannot erase the earlier violation.
        Assert.False(Service(reopened).GetStatus(Output, new("other-actor"), "new-session").Confirmed);
        Assert.False(Service(reopened).GetStatus(Output, new("auditor"), "other-session").Confirmed);
        Events(reopened).Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, new("boss"), new("KKT-0001"), TicketEventKind.ForceApplied, IsManual: true));
        var stale = Service(reopened).GetStatus(Output, new("auditor"), "new-session");
        Assert.True(stale.Confirmed); Assert.False(stale.AuditReady); Assert.Single(stale.ManualEventsSinceHandoff);
        await reopened.GetRequiredService<ContextService>().RegenerateAsync();
        Assert.Contains("未確認の手動操作の有無: あり", File.ReadAllText(Path.Combine(root, "ContextFiles", "30_open_items.md")));
        using var c = new SqliteConnection(Connection); c.Open();
        using var command = c.CreateCommand(); command.CommandText = "SELECT value FROM meta WHERE key='schema_version'";
        Assert.Equal("27", command.ExecuteScalar());
    }

    [Fact]
    public async Task DifferentGenerationDoesNotInheritConfirmationEvenWhenUuidMaximumDoesNotAdvance()
    {
        await using var p = Provider();
        Events(p).Append(new(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"), DateTimeOffset.UtcNow, new("boss"), new("KKT-0001"), TicketEventKind.ForceApplied, IsManual: true));
        var first = await Generate(p);
        Service(p).Confirm(Output, new("auditor"), "session", "understood");
        var secondPath = Path.Combine(root, "second-handoff");
        var second = await Service(p).GenerateAsync(new("KKT-0001"), new("operator"), secondPath);
        Assert.Equal(first.Manifest.Stamp.LastEventId, second.Manifest.Stamp.LastEventId);
        Assert.True(second.Manifest.Stamp.LastEventSequence > first.Manifest.Stamp.LastEventSequence);
        Assert.False(Service(p).GetStatus(secondPath, new("auditor"), "session").Confirmed);
        Assert.True(Service(p).GetStatus(Output, new("auditor"), "session").Confirmed);
    }

    [Fact]
    public async Task MaterialEventDuringPackageWritingIsStaleEvenBeforeGenerationEvent()
    {
        await using var p = Provider();
        var ticket = new TicketId("KKT-0001");
        var added = new TicketEvent(Guid.Parse("00000000-0000-0000-0000-000000000001"),
            DateTimeOffset.Parse("2026-11-13T00:00:00Z"), new("operator"), ticket,
            TicketEventKind.ReportRegistered, ReportId: Guid.NewGuid());
        var service = new HandoffService(p.GetRequiredService<ContextService>(),
            new AppendAfterSnapshot(p.GetRequiredService<IHandoffSource>(), Events(p), added), Events(p), new FixedClock());
        await service.GenerateAsync(ticket, new("operator"), Output);
        service.Confirm(Output, new("auditor"), "session", "understood");
        var status = service.GetStatus(Output, new("auditor"), "session");
        Assert.True(status.Confirmed);
        Assert.Equal("stale", status.State);
        Assert.Equal(new[] { added.EventId }, status.MaterialEventsSinceHandoff);
        Assert.Equal(status.State, service.GetStatus(ticket, new("auditor"), "session").State);
    }

    private sealed class AppendAfterSnapshot(IHandoffSource source, ITicketEventStore events, TicketEvent added) : IHandoffSource
    {
        public HandoffInputs Read(TicketId ticket)
        {
            var inputs = source.Read(ticket);
            events.Append(added);
            return inputs;
        }
        public IReadOnlySet<Guid> EventsAfter(long sequence) => source.EventsAfter(sequence);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InconsistentSnapshotOrMissingManualEvidenceFails(bool changedSequence)
    {
        await using var p = Provider();
        var inputs = p.GetRequiredService<IHandoffSource>().Read(new("KKT-0001"));
        inputs = changedSequence ? inputs with { LastEventSequence = inputs.LastEventSequence + 1 }
            : inputs with { UnconfirmedManualEventIds = [Guid.NewGuid().ToString("D")] };
        var service = new HandoffService(p.GetRequiredService<ContextService>(), new FixedInputs(inputs), Events(p), new FixedClock());
        if (changedSequence) await Assert.ThrowsAsync<InvalidOperationException>(() => service.GenerateAsync(new("KKT-0001"), new("operator"), Output));
        else await Assert.ThrowsAsync<InvalidDataException>(() => service.GenerateAsync(new("KKT-0001"), new("operator"), Output));
        Assert.False(Directory.Exists(Output));
    }

    private sealed class FixedInputs(HandoffInputs inputs) : IHandoffSource
    {
        public HandoffInputs Read(TicketId ticket) => inputs;
        public IReadOnlySet<Guid> EventsAfter(long sequence) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("ContextFiles/00_purpose.md")]
    [InlineData("ContextFiles/20_decisions.md")]
    [InlineData("instruction.md")]
    [InlineData("archive-reference.txt")]
    [InlineData("manifest.json")]
    public async Task ModifiedOrMissingPackageCannotBeConfirmed(string name)
    {
        await using var p = Provider();
        await Generate(p);
        File.AppendAllText(Path.Combine(Output, name), "modified");
        Assert.Throws<InvalidDataException>(() => Service(p).Confirm(Output, new("auditor"), "new-session", "understood"));
        Assert.DoesNotContain(Events(p).GetAll(), e => e.EventKind == TicketEventKind.HandoffConfirmed);
    }

    public void Dispose() => Directory.Delete(root, true);
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-11-13T00:00:00Z");
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }
}
