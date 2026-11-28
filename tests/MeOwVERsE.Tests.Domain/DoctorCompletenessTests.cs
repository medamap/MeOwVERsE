using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Archive.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Doctor.Application;
using MeOwVERsE.KittenKitten.Doctor.Domain;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Common.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class DoctorCompletenessTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0601-" + Guid.NewGuid().ToString("N"));
    private string Mew => Path.Combine(root, "MewMew");
    private string Connection => "Data Source=" + Path.Combine(root, "project.db");
    private ServiceProvider provider = null!;
    private readonly ActorId actor = new("operator");
    private DoctorService Doctor => provider.GetRequiredService<DoctorService>();
    private ITicketEventStore Events => provider.GetRequiredService<ITicketEventStore>();
    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Mew);
        var services = new ServiceCollection();
        services.AddNyajestyPanels(Connection, root, "MewMew");
        provider = services.BuildServiceProvider();
        provider.GetRequiredService<RegistryService>().RegisterActor(new(actor, "Operator", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
        await provider.GetRequiredService<ContextService>().RegenerateAsync();
    }
    public async Task DisposeAsync() { await provider.DisposeAsync(); Directory.Delete(root, true); }
    private void Sql(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var command = c.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private Ticket Ticket() => provider.GetRequiredService<TicketingService>().RegisterTicket("fixture", actor).Value!;
    private IReadOnlyList<Diagnostic> Findings() => Doctor.Diagnose();
    [Fact]
    public async Task EmptyHealthyProjectHasNoFindingsAndPanelsExposeTheSameResults()
    {
        Assert.Equal("anchor-unconfigured", Assert.Single(Findings()).Code);
        File.WriteAllText(Path.Combine(Mew, "untracked.md"), "orphan");
        var before = File.ReadAllBytes(Path.Combine(root, "project.db"));
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(p => p, File.ReadAllBytes);
        var result = Findings();
        var panel = provider.GetRequiredService<INyajestyPanelApi>().Read("doctor");
        Assert.Contains(panel.Sections, s => s.Content.Contains(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })));
        Assert.All(result, d => Assert.False(string.IsNullOrWhiteSpace(d.Evidence)));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(root, "project.db")));
        foreach (var file in files) Assert.Equal(file.Value, File.ReadAllBytes(file.Key));
        Assert.Equal(files.Keys.Order(), Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order());
        await Task.CompletedTask;
    }
    [Fact(DisplayName = "SI-15: doctor keeps stalled semantics and diagnoses corrupt attempt ownership and numbers")]
    public void SessionIdentityDiagnosticsAreReadOnly()
    {
        var id = Ticket().Id.Value;
        Sql($"UPDATE tickets SET status='in_progress' WHERE ticket_id='{id}'");
        Assert.Contains(Doctor.ListStalled(), t => t.TicketId == id && t.Reason.StartsWith("in_progress", StringComparison.Ordinal));
        Sql($"""
            INSERT INTO external_sessions(external_session_pk,external_session_id,ticket_id,owner_actor_id,cli_kind,first_observed_at,recorded_at)
                VALUES('body','external','{id}','operator','fake','now','now');
            INSERT INTO session_attempts(attempt_id,external_session_pk,attempt_no,ticket_id,worker_actor_id,cli_kind,model,started_at,capture_provenance,operation,outcome,recorded_order)
                VALUES('first','body',1,'{id}','operator','fake','model','now','original','spawn','unknown',1);
            """);
        Assert.DoesNotContain(Doctor.ListStalled(), t => t.TicketId == id);
        // Simulate offline corruption by removing the protective constraints, not weakening production DDL.
        Sql($"""
            PRAGMA foreign_keys=OFF;
            CREATE TABLE corrupt_attempts AS SELECT * FROM session_attempts;
            DROP VIEW sessions;
            DROP TABLE session_attempts;
            ALTER TABLE corrupt_attempts RENAME TO session_attempts;
            INSERT INTO session_attempts SELECT 'duplicate',external_session_pk,attempt_no,ticket_id,worker_actor_id,cli_kind,model,started_at,ended_at,exit_code,error_kind,capture_provenance,operation,outcome,legacy_order,2,worker_pid FROM session_attempts;
            UPDATE session_attempts SET worker_actor_id='wrong' WHERE attempt_id='first';
            INSERT INTO session_attempts SELECT 'orphan','missing',3,ticket_id,worker_actor_id,cli_kind,model,started_at,ended_at,exit_code,error_kind,capture_provenance,operation,outcome,legacy_order,3,worker_pid FROM session_attempts WHERE attempt_id='first';
            """);
        var before = File.ReadAllBytes(Path.Combine(root, "project.db"));
        var findings = Findings();
        Assert.Contains(findings, d => d.Code == "session-parent-mismatch" && d.Subject == "first");
        Assert.Contains(findings, d => d.Code == "session-parent-mismatch" && d.Subject == "orphan");
        Assert.Contains(findings, d => d.Code == "session-attempt-number");
        Assert.Contains(findings, d => d.Code == "session-active-duplicate");
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(root, "project.db")));
    }

    [Fact(DisplayName = "T-REG07: doctor checks zip ledger, manifest and content without repair")]
    public void ArchivesAreCheckedAndOrphansAndMissingRecordsDetected()
    {
        var ticket = Ticket();
        var source = Path.Combine(root, "source.txt"); File.WriteAllText(source, "original");
        var storage = new ZipDeKureFileStorage(Mew);
        var time = DateTimeOffset.UtcNow;
        using var stage = storage.Stage(ticket.Id, 1, "completed", time, [new("data.txt", source)]);
        stage.Publish(); stage.Accept();
        var id = Guid.NewGuid();
        Sql($"INSERT INTO archives(archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at) VALUES('{id}','{ticket.Id.Value}',1,'completed','{stage.ZipPath}','{stage.ZipHash}','{stage.ManifestRef}','{time:O}')");
        Assert.Contains(Findings(), d => d.Code == "archive-legacy");
        Assert.DoesNotContain(Findings(), d => (d.Code.StartsWith("archive-", StringComparison.Ordinal) && d.Code != "archive-legacy") || d.Code == "orphan-zip");
        var zipPath = Path.Combine(Mew, stage.ZipPath);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update))
        {
            zip.GetEntry("data.txt")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("data.txt").Open()); writer.Write("modified");
        }
        Assert.Contains(Findings(), d => d.Code == "archive-hash");
        Assert.Contains(Findings(), d => d.Code == "archive-content");
        // Even when the ledger hash is changed to match, the manifest detects altered content.
        using (var stream = File.OpenRead(zipPath)) Sql($"UPDATE archives SET zip_hash='{Convert.ToHexStringLower(SHA256.HashData(stream))}'");
        Assert.DoesNotContain(Findings(), d => d.Code == "archive-hash");
        Assert.Contains(Findings(), d => d.Code == "archive-content");
        File.Copy(zipPath, Path.Combine(Mew, "orphan.zip"));
        Assert.Contains(Findings(), d => d.Code == "orphan-zip");
        File.Delete(zipPath);
        Assert.Contains(Findings(), d => d.Code == "archive-missing" && d.Subject == id.ToString());
        Assert.Contains(Findings(), d => d.Code == "artifact-missing");
    }
    [Fact]
    public void VerdictChainDetectsTamperingAndInvalidReversalAndAcceptsValidLedger()
    {
        var ticket = Ticket();
        var ledger = provider.GetRequiredService<IVerdictLedger>();
        var first = ledger.Append(new(Guid.NewGuid(), ticket.Id, VerdictStage.Stage1, VerdictDecision.Accept, "", "ok", actor, "human", "session", DateTimeOffset.UtcNow, reasonLocation: "")).Verdict;
        var second = ledger.Append(new(Guid.NewGuid(), ticket.Id, VerdictStage.FinalAudit, VerdictDecision.Reverse, null, "reverse", actor, "human", "session", DateTimeOffset.UtcNow, first.VerdictId)).Verdict;
        Assert.DoesNotContain(Findings(), d => d.Code == "verdict-chain");
        Sql($"UPDATE verdicts SET reason='tampered' WHERE verdict_id='{first.VerdictId}'");
        Assert.Contains(Findings(), d => d.Code == "verdict-chain" && d.Subject == first.VerdictId.ToString());
        Sql($"UPDATE verdicts SET prev_hash='broken',reverses_verdict_id=NULL WHERE verdict_id='{second.VerdictId}'");
        Assert.Contains(Findings(), d => d.Code == "verdict-chain" && d.Subject == second.VerdictId.ToString());
    }
    [Theory]
    [InlineData(TicketEventKind.ProjectStarted, JunctureKind.ProjectStart, true)]
    [InlineData(TicketEventKind.MilestoneStarted, JunctureKind.MilestoneStart, true)]
    [InlineData(TicketEventKind.MilestoneClosed, JunctureKind.MilestoneEnd, true)]
    [InlineData(TicketEventKind.StatusChanged, JunctureKind.TicketStart, false)]
    [InlineData(TicketEventKind.ForceApplied, JunctureKind.TicketComplete, false)]
    [InlineData(TicketEventKind.VcsOperationStarted, JunctureKind.BeforeMerge, false)]
    [InlineData(TicketEventKind.ArchiveBuilt, JunctureKind.BeforeDelivery, false)]
    public void OnlyBossPresentationKindsRequirePresentation(TicketEventKind kind, JunctureKind juncture, bool requiresPresentation)
    {
        var entry = new TicketEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, default, kind,
            To: juncture == JunctureKind.TicketStart ? TicketStatus.InProgress : TicketStatus.Accepted,
            Vcs: new(Guid.NewGuid(), Guid.NewGuid(), "merge", root, "github", "branch", "main", null, null, null));
        Events.Append(entry);
        var detected = Assert.Single(GuidanceService.Detect(Events.GetAll()));
        Assert.Equal(juncture, detected.Kind);
        Assert.True(detected.Passed);
        var id = detected.Id;
        Assert.Equal(requiresPresentation, Findings().Any(d => d.Code == "juncture-unpresented" && d.Subject == id));
        Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, default, TicketEventKind.WizardCompleted, Guidance: new(JunctureId: id)));
        Assert.Equal(requiresPresentation, Findings().Any(d => d.Code == "juncture-unpresented"));
        Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, default, TicketEventKind.WizardPresented, Guidance: new(JunctureId: id)));
        Assert.DoesNotContain(Findings(), d => d.Code == "juncture-unpresented");
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoutineTicketHistoryOnlyReportsUnpresentedProjectAndMilestoneBoundaries(bool closeMilestone)
    {
        var guidance = provider.GetRequiredService<GuidanceService>();
        guidance.DefineStrategy(new(), actor);
        guidance.Create("M1", "M1", root, actor);
        for (var i = 0; i < 5; i++)
        {
            var ticket = Ticket();
            guidance.Assign("M1", ticket.Id, actor);
            Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, ticket.Id,
                TicketEventKind.StatusChanged, To: TicketStatus.InProgress));
            Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, ticket.Id,
                TicketEventKind.StatusChanged, To: TicketStatus.Accepted));
            Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, ticket.Id, TicketEventKind.ArchiveBuilt));
            var vcs = new VcsEvidence(Guid.NewGuid(), Guid.NewGuid(), "merge", root, "github", "ticket/" + ticket.Id,
                "milestone/M1", null, null, null);
            Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, ticket.Id, TicketEventKind.VcsOperationStarted, Vcs: vcs));
            Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, ticket.Id, TicketEventKind.VcsOperationCompleted,
                Vcs: vcs with { MergedAt = DateTimeOffset.UtcNow }));
        }
        guidance.PrepareDelivery(actor, "Deliver M1");
        if (closeMilestone) guidance.Close("M1", actor);

        var history = Events.GetAll();
        Assert.DoesNotContain(history, e => e.EventKind == TicketEventKind.WizardPresented);
        var detected = guidance.Detect();
        var expectedKinds = new[] { JunctureKind.ProjectStart, JunctureKind.MilestoneStart }
            .Concat(closeMilestone ? new[] { JunctureKind.MilestoneEnd } : []).ToArray();
        var boundaries = detected.Where(j => expectedKinds.Contains(j.Kind)).ToArray();
        Assert.Equal(expectedKinds.Order(), boundaries.Select(j => j.Kind).Order());
        foreach (var kind in new[] { JunctureKind.TicketStart, JunctureKind.TicketComplete, JunctureKind.BeforeMerge, JunctureKind.BeforeDelivery })
            Assert.Equal(5, detected.Count(j => j.Kind == kind && j.Passed));
        Assert.Single(detected, j => j.Kind == JunctureKind.BeforeDelivery && !j.Passed);
        var findings = Findings().Where(d => d.Code == "juncture-unpresented").ToArray();
        Assert.Equal(boundaries.Select(j => j.Id).Order(), findings.Select(d => d.Subject).Order());
    }
    [Fact]
    public void BeforeMergeAndDeliveryDoNotWarnBeforePassingAndUnrelatedPresentationDoesNotHideMissingOne()
    {
        Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, default, TicketEventKind.DeliveryPrepared));
        Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, default, TicketEventKind.VcsOperationCompleted,
            Vcs: new(Guid.NewGuid(), Guid.NewGuid(), "create", root, "github", "b", "main", null, null, null)));
        Assert.DoesNotContain(Findings(), d => d.Code == "juncture-unpresented");
        Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, default, TicketEventKind.MilestoneClosed));
        Events.Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, default, TicketEventKind.WizardPresented, Guidance: new(JunctureId: "unrelated")));
        Assert.Single(Findings(), d => d.Code == "juncture-unpresented");
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PendingIntentsRemainUntilMatchingSuccessOrFailure(bool failed)
    {
        var vcs = new VcsEvidence(Guid.NewGuid(), Guid.NewGuid(), "push", root, "github", "b", "main", null, null, null);
        var delegation = new DelegationEvidence(new("grant", new(root, null, [DelegatedOperation.Rollback]), actor, DateTimeOffset.UtcNow, null, "reason"), RollbackId: "rollback");
        var start = new TicketEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, default, TicketEventKind.VcsOperationStarted, Vcs: vcs);
        Events.Append(start); Events.Append(start with { EventId = Guid.NewGuid(), EventKind = TicketEventKind.RollbackStarted, Delegation = delegation });
        Events.Append(start with { EventId = Guid.NewGuid(), EventKind = TicketEventKind.VcsOperationCompleted, Vcs = vcs with { OperationId = Guid.NewGuid() } });
        Assert.Contains(Findings(), d => d.Code == "vcs-intent-pending");
        Assert.Contains(Findings(), d => d.Code == "rollback-intent-pending");
        Events.Append(start with { EventId = Guid.NewGuid(), EventKind = failed ? TicketEventKind.VcsOperationFailed : TicketEventKind.VcsOperationCompleted });
        Events.Append(start with { EventId = Guid.NewGuid(), EventKind = failed ? TicketEventKind.RollbackFailed : TicketEventKind.RollbackCompleted, Delegation = delegation });
        Assert.DoesNotContain(Findings(), d => d.Code is "vcs-intent-pending" or "rollback-intent-pending");
    }
    [Fact(DisplayName = "T-DOM09: stalled and manual operations appear in common diagnostics")]
    public void StalledAndUnacknowledgedManualOperationsAreListed()
    {
        var ticket = Ticket();
        Assert.DoesNotContain(Findings(), d => d.Code is "ticket-stalled" or "manual-unacknowledged");
        Sql($"UPDATE tickets SET status='in_progress' WHERE ticket_id='{ticket.Id.Value}'");
        var manual = new TicketEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, actor, ticket.Id, TicketEventKind.StatusChanged, IsManual: true);
        Events.Append(manual);
        Assert.Contains(Findings(), d => d.Code == "ticket-stalled");
        Assert.Contains(Findings(), d => d.Code == "manual-unacknowledged");
        Doctor.AcknowledgeManualOp(manual.EventId, actor);
        Sql($"UPDATE tickets SET status='accepted' WHERE ticket_id='{ticket.Id.Value}'");
        Assert.DoesNotContain(Findings(), d => d.Code is "ticket-stalled" or "manual-unacknowledged");
    }
    [Fact(DisplayName = "T-DOM10: project-owned names detect contamination in code and design documents")]
    public async Task ProjectConfigurationAndGenerationRemnantsAreReadOnly()
    {
        Directory.CreateDirectory(Path.Combine(root, "src")); Directory.CreateDirectory(Path.Combine(root, "docs"));
        Directory.CreateDirectory(Path.Combine(root, ".mewmew"));
        File.WriteAllText(Path.Combine(root, ".mewmew", "doctor.json"), """{"forbiddenNames":["FixtureConcept"],"scanRoots":["src","docs"]}""");
        var code = Path.Combine(root, "src", "code.cs"); var doc = Path.Combine(root, "docs", "design.md");
        File.WriteAllText(code, "generic code"); File.WriteAllText(doc, "generic design");
        Assert.DoesNotContain(Findings(), d => d.Code is "project-name-contamination" or "context-generation-remnant");
        File.WriteAllText(code, "generic\nFixtureConcept"); File.WriteAllText(doc, "FixtureConcept");
        Assert.Equal(2, Findings().Count(d => d.Code == "project-name-contamination"));
        Assert.Contains(Findings(), d => d.Code == "project-name-contamination" && d.Evidence!.Contains("line=2"));
        await provider.GetRequiredService<ContextService>().RegenerateAsync();
        var count = Directory.GetDirectories(Path.Combine(root, ".context-generations")).Length;
        Assert.Equal(count - 1, Findings().Count(d => d.Code == "context-generation-remnant"));
        Assert.Equal(count, Directory.GetDirectories(Path.Combine(root, ".context-generations")).Length);
        File.WriteAllText(Path.Combine(root, ".mewmew", "doctor.json"), "invalid json");
        Assert.Contains(Findings(), d => d.Code == "project-inspection-invalid");
    }
    [Fact]
    public void KnownCurrentCliVersionDoesNotWarnButOldOrMalformedProbesDo()
    {
        var probe = JsonSerializer.Serialize(new { version = "1.2.3", probedAt = DateTimeOffset.UtcNow });
        Sql($"INSERT INTO actors(actor_id,actor_kind,cli_kind,state,probe_snapshot_json,created_at,updated_at) VALUES('cli','cli','codex','active','{probe}','2026-01-01','2026-01-01')");
        Assert.DoesNotContain(Findings(), d => d.Code == "cli-version-warning");
        Sql("UPDATE actors SET probe_snapshot_json='{\"version\":\"1.2.3\",\"probedAt\":\"2000-01-01T00:00:00Z\"}' WHERE actor_id='cli'");
        Assert.Contains(Findings(), d => d.Code == "cli-version-warning" && d.Severity == DiagnosticSeverity.Warning);
        Sql("UPDATE actors SET probe_snapshot_json='[]' WHERE actor_id='cli'");
        Assert.Contains(Findings(), d => d.Code == "cli-version-warning");
    }
}
