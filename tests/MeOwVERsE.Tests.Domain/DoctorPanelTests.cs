using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Doctor.Application;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Common.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class DoctorPanelTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0405-" + Guid.NewGuid().ToString("N"));
    private string Connection => "Data Source=" + Path.Combine(root, "project.db");
    private ServiceProvider provider = null!;
    private readonly ActorId actor = new("operator");
    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(root, "MewMew", "Instructions"));
        var services = new ServiceCollection();
        services.AddNyajestyPanels(Connection, root, "MewMew");
        provider = services.BuildServiceProvider();
        provider.GetRequiredService<RegistryService>().RegisterActor(new(actor, "Operator", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active));
        return Task.CompletedTask;
    }
    public async Task DisposeAsync() { await provider.DisposeAsync(); Directory.Delete(root, true); }
    private void Sql(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    [Fact]
    public async Task DiagnoseFixturesAreReadOnlyAndStalledDetectionIsExplicit()
    {
        var ticket = provider.GetRequiredService<TicketingService>().RegisterTicket("diagnose", actor, instructionRef: "Instructions/missing.md").Value!;
        var doctor = provider.GetRequiredService<DoctorService>();
        Assert.Equal(6, doctor.Diagnose().Count(d => d.Code == "context-missing"));
        var context = provider.GetRequiredService<ContextService>(); await context.RegenerateAsync();
        File.WriteAllText(Path.Combine(root, "MewMew", "Instructions", "orphan.md"), "orphan");
        Sql("INSERT INTO actors(actor_id,actor_kind,cli_kind,state,created_at,updated_at) VALUES('cli','cli','codex','active','2026-01-01','2026-01-01');");
        var findings = doctor.Diagnose();
        Assert.Contains(findings, d => d.Code == "artifact-missing");
        Assert.Contains(findings, d => d.Code == "orphan-document");
        Assert.Contains(findings, d => d.Code == "cli-version-warning");
        Assert.DoesNotContain(findings, d => d.Code.StartsWith("context-"));
        var statusPath = Path.Combine(root, "ContextFiles", "10_status.md");
        var original = File.ReadAllText(statusPath);
        File.WriteAllText(statusPath, original.Replace("[new]", "[accepted]"));
        Assert.Contains(doctor.Diagnose(), d => d.Code == "context-status");
        Assert.Equal(original.Replace("[new]", "[accepted]"), File.ReadAllText(statusPath));
        provider.GetRequiredService<TicketingService>().RegisterTicket("later event", actor);
        Assert.Contains(doctor.Diagnose(), d => d.Code == "context-stale");
        File.WriteAllText(statusPath, "<!-- inconsistent stamp -->\n" + original);
        Assert.Contains(doctor.Diagnose(), d => d.Code == "context-inconsistent");
        var openPath = Path.Combine(root, "ContextFiles", "30_open_items.md");
        File.WriteAllText(openPath, File.ReadAllText(openPath).Replace("未確認の手動操作の有無: なし", "未確認の手動操作の有無: あり"));
        Assert.Contains(doctor.Diagnose(), d => d.Code == "context-manual");
        File.Delete(statusPath);
        Assert.Contains(doctor.Diagnose(), d => d.Code == "context-missing");
        Sql($"UPDATE tickets SET status='in_progress' WHERE ticket_id='{ticket.Id.Value}'");
        Assert.Contains(doctor.ListStalled(), t => t.TicketId == ticket.Id.Value && t.Reason.Contains("session"));
        Sql("UPDATE tickets SET status='ready',updated_at='2000-01-01T00:00:00Z'");
        Assert.Equal(2, doctor.ListStalled().Count);
    }
    [Fact]
    public async Task MemoryPanelAndHandoffUseExistingServicesAndEventsRemainComprehensionAuthority()
    {
        File.WriteAllText(Path.Combine(root, "MewMew", "Instructions", "work.md"), "instruction");
        File.WriteAllText(Path.Combine(root, "MewMew", "archive.zip"), "archive fixture");
        var ticket = provider.GetRequiredService<TicketingService>().RegisterTicket("handoff", actor, instructionRef: "Instructions/work.md").Value!;
        Sql($"INSERT INTO archives(archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at) VALUES('archive','{ticket.Id.Value}',1,'fixture','archive.zip','hash','manifest','2026-11-13')");
        var events = provider.GetRequiredService<ITicketEventStore>(); var id = Guid.NewGuid();
        events.Append(new(id, DateTimeOffset.UtcNow, actor, ticket.Id, TicketEventKind.StatusChanged, IsManual: true));
        var api = provider.GetRequiredService<INyajestyPanelApi>();
        await api.ExecuteAsync("consultation", new Dictionary<string, string> { ["action"] = "regenerate" });
        Assert.Contains(api.Read("consultation").Sections, s => s.Content.Contains("generated_at:") && s.Content.Contains("last_event_id:"));
        foreach (var importance in new[] { "Low", "Critical", "High", "Normal" })
            await api.ExecuteAsync("consultation", new Dictionary<string, string> { ["action"] = "append_note", ["actor"] = actor.Value, ["body"] = importance + " note", ["importance"] = importance });
        var memory = provider.GetRequiredService<MemoryService>().ListMemory();
        Assert.Equal(new[] { MemoryImportance.Critical, MemoryImportance.High, MemoryImportance.Normal, MemoryImportance.Low }, memory.Select(m => m.Importance));
        Assert.Contains("Critical note", api.Read("consultation").Sections.Single(s => s.Title.StartsWith("MemoryItem")).Content);
        var doctor = provider.GetRequiredService<DoctorService>();
        Assert.Throws<UnauthorizedAccessException>(() => doctor.AcknowledgeManualOp(id, new("missing")));
        Assert.Throws<ArgumentException>(() => doctor.AcknowledgeManualOp(Guid.NewGuid(), actor));
        Assert.Single(doctor.ListUnacknowledgedManualOps());
        using (provider.GetRequiredService<ITicketingTransaction>().Begin())
            doctor.AcknowledgeManualOp(id, actor);
        Assert.Single(doctor.ListUnacknowledgedManualOps());
        Assert.DoesNotContain(events.GetAll(), e => e.EventKind == TicketEventKind.ManualOperationAcknowledged);
        await api.ExecuteAsync("doctor", new Dictionary<string, string> { ["action"] = "acknowledge", ["actor"] = actor.Value, ["event"] = id.ToString() });
        Assert.Empty(doctor.ListUnacknowledgedManualOps());
        Assert.Contains("未確認の手動操作の有無: なし", provider.GetRequiredService<ContextService>().GetContext()["30_open_items.md"]);
        var count = events.GetAll().Count; doctor.AcknowledgeManualOp(id, actor); Assert.Equal(count, events.GetAll().Count);
        var generated = await api.ExecuteAsync("handoff", new Dictionary<string, string> { ["action"] = "generate", ["actor"] = actor.Value, ["ticket"] = ticket.Id.Value });
        Assert.Contains("フォルダ:", generated);
        Assert.Contains("Critical note", generated);
        var directory = Directory.GetDirectories(Path.Combine(root, "MewMew", "Handoffs")).Single();
        Assert.Empty(provider.GetRequiredService<IHandoffSource>().Read(ticket.Id).UnconfirmedManualEventIds);
        var confirmed = await api.ExecuteAsync("handoff", new Dictionary<string, string> { ["action"] = "confirm", ["actor"] = actor.Value, ["directory"] = directory, ["session"] = "new-session", ["purpose"] = "purpose", ["principles"] = "principles", ["resume"] = "resume" });
        Assert.Contains("new-session", confirmed);
        Assert.Single(events.GetAll(), e => e.EventKind == TicketEventKind.HandoffConfirmed);
        Assert.Equal(4, provider.GetRequiredService<MemoryService>().ListMemory().Count);
        Assert.True(provider.GetRequiredService<HandoffService>().GetStatus(directory, actor, "new-session").AuditReady);
    }
}
