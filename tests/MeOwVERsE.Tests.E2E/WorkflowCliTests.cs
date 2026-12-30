using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using MeOwVERsE.Cli;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.KittenKitten.Verification.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed partial class WorkflowCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0208-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db }.ToString();

    /// <summary>The staging section the CLI appends to the spawn prompt: the place the worker
    /// writes its deliverables. It rides at the end of the prompt, so the assertions read the
    /// prompt as a prefix and the staging section as its suffix.</summary>
    private string StagingTail(string id) =>
        "\n\n# Staging directory\n" + Path.Combine(root, "MewMew", "Staging", id) +
        "\nWrite your deliverables under this directory. It is prepared for this run and is the only place outside the working directory you may write to.";

    public WorkflowCliTests()
    {
        Directory.CreateDirectory(root);
        Git("init");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "--allow-empty", "-m", "baseline");
        using var p = Provider();
        var registry = p.GetRequiredService<RegistryService>();
        var now = DateTimeOffset.UtcNow;
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, now, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Manual, now, state: ActorState.Active));
        registry.RegisterActor(new(new("disabled"), "Disabled", ActorKind.Manual, now));
        var probe = ProbeFake().GetAwaiter().GetResult();
        registry.RegisterActor(new(new("worker"), "Worker", ActorKind.Cli, now, CliKind.Fake,
            Path.Combine(AppContext.BaseDirectory, "fake-cli/fake-cli.sh"), "probe", probe, state: ActorState.Active));
        File.WriteAllText(Path.Combine(root, "instruction.md"), "Implement the ticket.");
        Directory.CreateDirectory(MewMew);
        File.WriteAllText(Path.Combine(MewMew, "instruction.md"), "Implement the ticket.");
        File.WriteAllText(Path.Combine(root, "report.md"), "Work completed.\n");
        File.WriteAllText(Path.Combine(root, "result.txt"), "first\nsecond\n");
        File.WriteAllText(Path.Combine(root, "claims.json"), """[{"kind":"line_count","path":"result.txt","expected":2}]""");
    }

    [Fact]
    public void ContextCommandUsesWorkspaceAndMewMewAndAutomaticEventsRefresh()
    {
        Directory.CreateDirectory(Path.Combine(MewMew, "Instructions"));
        File.WriteAllText(Path.Combine(MewMew, "Instructions/context.md"), "Refresh context.");
        Ok("operator", "register", "--title", "context-cli", "--instruction", "Instructions/context.md");
        var contextDirectory = Path.Combine(root, "ContextFiles");
        Assert.Contains("context-cli", File.ReadAllText(Path.Combine(contextDirectory, "10_status.md")));
        File.WriteAllText(Path.Combine(contextDirectory, "00_purpose.md"), "manual edit");
        var context = Ok("operator", "context");
        Assert.Equal(6, context.GetProperty("files").EnumerateObject().Count());
        Assert.Contains("MV1", File.ReadAllText(Path.Combine(contextDirectory, "00_purpose.md")));
        Assert.Contains(Path.Combine(MewMew, "Instructions", "context.md"),
            File.ReadAllText(Path.Combine(contextDirectory, "30_open_items.md")));
    }

    [Fact]
    public void ContextGcCliHonorsDefaultsDryRunAndExplicitZeroAge()
    {
        for (var i = 0; i < 7; i++) Ok("operator", "context");
        var generations = Path.Combine(root, ".context-generations");
        Assert.Equal(7, Directory.GetDirectories(generations).Length);
        Assert.Empty(Ok("operator", "context", "gc").GetProperty("deleted").EnumerateArray());
        var dry = Ok("operator", "context", "gc", "--keep", "1", "--min-age-hours", "0", "--dry-run");
        Assert.True(dry.GetProperty("dry_run").GetBoolean());
        Assert.Equal(6, dry.GetProperty("deleted").GetArrayLength());
        Assert.Equal(7, Directory.GetDirectories(generations).Length);
        var result = Ok("operator", "context", "gc", "--keep", "1", "--min-age-hours", "0");
        Assert.Equal(6, result.GetProperty("deleted").GetArrayLength());
        Assert.Single(Directory.GetDirectories(generations));
        Assert.True(File.Exists(Path.Combine(root, "ContextFiles", "00_purpose.md")));
        Fails("operator", "context", "gc", "--keep", "0");
        Fails("operator", "context", "gc", "--min-age-hours", "-1");
        Fails("unregistered", "context", "gc");
    }

    [Fact]
    public void HandoffCliPackagesConfirmsAndChecksActorSessionEvidence()
    {
        var id = Ok("operator", "register", "--title", "handoff-cli", "--instruction", "instruction.md")
            .GetProperty("id").GetString()!;
        Directory.CreateDirectory(MewMew);
        File.WriteAllText(Path.Combine(MewMew, "latest.zip"), "archived evidence");
        using (var p = Provider())
            p.GetRequiredService<IArchiveRepository>().Save(new(Guid.NewGuid(), new(id), 1, "accept", "latest.zip", "hash", "manifest.json", DateTimeOffset.UtcNow));
        Fails("unknown-actor", "handoff", id, "--output", "handoff-cli");
        var generated = Ok("operator", "handoff", id, "--output", "handoff-cli");
        var package = generated.GetProperty("directory").GetString()!;
        Assert.Equal(Path.Combine(root, "handoff-cli"), package);
        Assert.False(Ok("operator", "handoff-status", package, "--session", "fresh-session").GetProperty("audit_ready").GetBoolean());
        Fails("operator", "handoff-confirm", package, "--session", "fresh-session");
        var confirmation = Ok("operator", "handoff-confirm", package, "--session", "fresh-session", "--summary", "I have reviewed the package and understand the resume point.");
        Assert.Equal("operator", confirmation.GetProperty("actor_id").GetProperty("value").GetString());
        Assert.Equal(generated.GetProperty("manifest").GetProperty("stamp").GetProperty("last_event_sequence").GetInt64(),
            confirmation.GetProperty("handoff").GetProperty("last_event_sequence").GetInt64());
        Assert.True(Ok("operator", "handoff-status", package, "--session", "fresh-session").GetProperty("audit_ready").GetBoolean());
        Assert.False(Ok("boss", "handoff-status", package, "--session", "fresh-session").GetProperty("confirmed").GetBoolean());
        Assert.False(Ok("operator", "handoff-status", package, "--session", "another-session").GetProperty("confirmed").GetBoolean());
        Fails("operator", "handoff", id, "--output", "handoff-cli");
        File.Delete(Path.Combine(package, "instruction.md"));
        Fails("operator", "handoff-confirm", package, "--session", "fresh-session", "--summary", "reviewed");
    }

    private static async Task<ProbeResult> ProbeFake()
    {
        await using var adapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli/fake-cli.sh")));
        var probe = await adapter.ProbeAsync();
        Assert.True(probe.IsAuthenticated);
        Assert.Null(probe.Error);
        return probe;
    }

    [Fact]
    public void ActorOnboardingPersistsProbeActivatesAndPassesSpawnAdmission()
    {
        var registered = Ok("boss", "actor", "register", "new-worker", "--kind", "cli", "--cli", "fake",
            "--display-name", "New worker");
        Assert.Equal("new-worker", registered.GetProperty("id").GetString());
        Assert.Equal("disabled", registered.GetProperty("state").GetString());
        Assert.Equal("cli", registered.GetProperty("kind").GetString());
        Assert.Equal("fake", registered.GetProperty("cli_kind").GetString());
        Assert.False(registered.GetProperty("has_authenticated_probe").GetBoolean());
        JsonElement Listed() => Ok("operator", "actor", "list").EnumerateArray()
            .Single(a => a.GetProperty("id").GetString() == "new-worker");
        Assert.Equal("New worker", Listed().GetProperty("display_name").GetString());
        Assert.False(Listed().GetProperty("has_authenticated_probe").GetBoolean());
        var probe = Ok("boss", "actor", "probe", "new-worker");
        Assert.True(probe.GetProperty("is_authenticated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, probe.GetProperty("error").ValueKind);
        Assert.Equal("valid", probe.GetProperty("snapshot").GetProperty("authStatus").GetString());
        using (var p = Provider())
        {
            var stored = p.GetRequiredService<RegistryService>().GetActor(new("new-worker"))!;
            Assert.Equal(probe.GetProperty("snapshot").GetProperty("probedAt").GetDateTimeOffset(), stored.ProbeSnapshot!.ProbedAt);
            Assert.Equal("fake-model", stored.AllowedModels[0]);
            Assert.Equal(ActorState.Active, stored.State);
        }
        Assert.True(Listed().GetProperty("has_authenticated_probe").GetBoolean());
        Assert.Equal("active", Listed().GetProperty("state").GetString());
        var id = Ok("operator", "register", "--title", "Onboarded worker", "--instruction", "instruction.md",
            "--assignee", "new-worker").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        var spawned = Ok("new-worker", "spawn", id);
        Assert.Equal("new-worker", spawned.GetProperty("worker_actor_id").GetProperty("value").GetString());
        Status(id, "in_progress"); // Real SpawnAsync traverses CheckAdmission, including the probe gate.
    }

    [Theory]
    [InlineData("auth-error", "auth")]
    [InlineData("network-error", "network")]
    public void ActorProbeFailuresAreDiagnosticsAndPersistWithoutActivating(string scenario, string kind)
    {
        Ok("boss", "actor", "register", "unready", "--kind", "cli", "--cli", "fake");
        var result = Ok("boss", "actor", "probe", "unready", "--fake-scenario", scenario);
        Assert.False(result.GetProperty("is_authenticated").GetBoolean());
        Assert.Equal(kind, result.GetProperty("error").GetProperty("kind").GetString());
        var listed = Ok("boss", "actor", "list").EnumerateArray().Single(a => a.GetProperty("id").GetString() == "unready");
        Assert.Equal("disabled", listed.GetProperty("state").GetString());
        Assert.False(listed.GetProperty("has_authenticated_probe").GetBoolean());
        using var p = Provider();
        var stored = p.GetRequiredService<RegistryService>().GetActor(new("unready"))!;
        Assert.NotNull(stored.ProbeSnapshot);
        Assert.False(stored.ProbeSnapshot.IsAuthenticated);
        Assert.Equal(result.GetProperty("snapshot").GetProperty("probedAt").GetDateTimeOffset(), stored.ProbeSnapshot.ProbedAt);
    }

    [Fact]
    public void ActorCommandsEnforceAuthorityKindsAndRegistryProtections()
    {
        Assert.Contains("boss", Fails("operator", "actor", "register", "denied", "--kind", "manual").GetProperty("message").GetString());
        Fails("unregistered", "actor", "list");
        Fails("operator", "actor", "probe", "worker");
        Assert.Contains("not registered", Fails("boss", "actor", "probe", "missing").GetProperty("message").GetString());
        Assert.Contains("migrations", Fails("boss", "actor", "register", "new-system", "--kind", "system").GetProperty("message").GetString());
        Fails("boss", "actor", "register", "bad-kind", "--kind", "worker");
        Fails("boss", "actor", "register", "bad-cli", "--kind", "cli", "--cli", "999");
        Fails("boss", "actor", "register", "missing-cli", "--kind", "cli");
        Fails("boss", "actor", "register", "wrong-cli", "--kind", "human", "--cli", "fake");
        var human = Ok("boss", "actor", "register", "human", "--kind", "human");
        Assert.False(human.GetProperty("is_boss").GetBoolean());
        Assert.Equal(JsonValueKind.Null, human.GetProperty("cli_kind").ValueKind);
        Assert.Equal("active", human.GetProperty("state").GetString());
        Fails("boss", "actor", "register", "human", "--kind", "human");
        Fails("boss", "actor", "register", "second-boss", "--kind", "human", "--is-boss");
        using var p = Provider();
        var registry = p.GetRequiredService<RegistryService>();
        Assert.Throws<InvalidOperationException>(() => registry.RegisterActor(new(new("second-boss"), "Second boss",
            ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true)));
        Assert.Single(registry.ListActors(), a => a.IsBoss);
        Assert.Null(registry.GetActor(new("denied")));
        Assert.Null(registry.GetActor(new("new-system")));
    }

    [Fact]
    public void ParticipantCommandsRegisterListShowAndBindThroughCli()
    {
        var registered = Ok("operator", "participant", "register", "entry-one", "--name", "Entry One", "--kind", "persona",
            "--affiliation", "Muse", "--notes", "first");
        Assert.Equal("entry-one", registered.GetProperty("id").GetString());
        Assert.Equal("Entry One", registered.GetProperty("display_name").GetString());
        Assert.Equal("Muse", registered.GetProperty("affiliation").GetString());
        Assert.Equal("persona", registered.GetProperty("kind").GetString());
        Assert.Equal("first", registered.GetProperty("notes").GetString());

        var repeated = Ok("operator", "participant", "register", "entry-one", "--name", "Changed", "--kind", "human");
        Assert.Equal("Entry One", repeated.GetProperty("display_name").GetString());
        Assert.Equal("persona", repeated.GetProperty("kind").GetString());

        var listed = Ok("operator", "participant", "list").EnumerateArray()
            .Single(p => p.GetProperty("id").GetString() == "entry-one");
        Assert.Equal("Entry One", listed.GetProperty("display_name").GetString());
        Assert.Equal("persona", listed.GetProperty("kind").GetString());

        var shown = Ok("operator", "participant", "show", "entry-one");
        Assert.Empty(shown.GetProperty("actors").EnumerateArray());

        var bound = Ok("operator", "participant", "bind", "entry-one", "--actor-id", "worker");
        Assert.Equal(new[] { "worker" }, bound.GetProperty("actors").EnumerateArray().Select(a => a.GetString()).ToArray());

        var shownAgain = Ok("operator", "participant", "show", "entry-one");
        Assert.Equal(new[] { "worker" }, shownAgain.GetProperty("actors").EnumerateArray().Select(a => a.GetString()).ToArray());
        Assert.Equal("Entry One", shownAgain.GetProperty("participant").GetProperty("display_name").GetString());
    }

    [Fact]
    public void ParticipantSlotsAreAssignedAtCreationAndChangedByAssign()
    {
        Ok("operator", "participant", "register", "entry-one", "--name", "Entry One", "--kind", "persona");
        Ok("operator", "participant", "register", "entry-two", "--name", "Entry Two", "--kind", "human");

        var created = Ok("operator", "register", "--title", "slotted", "--implementer", "entry-one");
        var id = created.GetProperty("id").GetString()!;
        Assert.Equal("entry-one", created.GetProperty("implementer_participant_id").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("auditor_participant_id").ValueKind);
        // The actor assignee keeps its own meaning and is untouched by the participant slots.
        Assert.Equal(JsonValueKind.Null, created.GetProperty("assignee").ValueKind);

        var shown = Ok("operator", "show", id).GetProperty("ticket");
        Assert.Equal("entry-one", shown.GetProperty("implementer_participant_id").GetString());
        Assert.Equal(JsonValueKind.Null, shown.GetProperty("auditor_participant_id").ValueKind);

        var listed = Ok("operator", "list").EnumerateArray().Single(t => t.GetProperty("id").GetString() == id);
        Assert.Equal("entry-one", listed.GetProperty("implementer_participant_id").GetString());

        // assign changes only the named slot and leaves the other one alone.
        var assigned = Ok("operator", "assign", id, "--auditor", "entry-two");
        Assert.Equal("entry-one", assigned.GetProperty("implementer_participant_id").GetString());
        Assert.Equal("entry-two", assigned.GetProperty("auditor_participant_id").GetString());

        var cleared = Ok("operator", "assign", id, "--clear-auditor");
        Assert.Equal("entry-one", cleared.GetProperty("implementer_participant_id").GetString());
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("auditor_participant_id").ValueKind);

        var failure = Fails("operator", "assign", id, "--implementer", "not-registered");
        Assert.Contains("not-registered", failure.GetProperty("message").GetString());
        Fails("operator", "assign", "KKT-9999", "--implementer", "entry-one");
        Assert.Contains("not-registered",
            Fails("operator", "register", "--title", "unregistered", "--implementer", "not-registered")
                .GetProperty("message").GetString());
        Assert.Contains("not-registered",
            Fails("operator", "register", "--title", "unregistered", "--auditor", "not-registered")
                .GetProperty("message").GetString());

        // The failed assignments left the stored slots untouched.
        var unchanged = Ok("operator", "show", id).GetProperty("ticket");
        Assert.Equal("entry-one", unchanged.GetProperty("implementer_participant_id").GetString());
        Assert.Equal(JsonValueKind.Null, unchanged.GetProperty("auditor_participant_id").ValueKind);
        // A failed registration consumes no ticket number.
        var next = Ok("operator", "register", "--title", "next");
        Assert.Equal("KKT-0002", next.GetProperty("id").GetString());
    }

    [Fact]
    public void ParticipantSlotsAreDocumentedInTheHelpText()
    {
        var help = Ok("operator", "--help").GetProperty("help").GetString()!;
        Assert.Contains("--implementer", help);
        Assert.Contains("--auditor", help);
        Assert.Contains("--clear-implementer", help);
        Assert.Contains("--clear-auditor", help);
    }

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddTicketingSqlite(Connection).AddRegistrySqlite(Connection).AddVerificationSqlite(Connection).AddJudgmentSqlite(Connection).AddArchiveSqlite(Connection, MewMew);
        services.AddContextFiles(Connection, root, MewMew);
        return services.BuildServiceProvider();
    }

    private void Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, stderr.GetAwaiter().GetResult());
        stdout.GetAwaiter().GetResult();
    }

    private (int Code, JsonElement Json) Call(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--actor", actor, "--json", .. args], output, error);
        Assert.Equal("", error.ToString());
        using var document = JsonDocument.Parse(output.ToString());
        return (code, document.RootElement.Clone());
    }

    private JsonElement Ok(string actor, params string[] args)
    {
        var result = Call(actor, args);
        Assert.True(result.Code == 0, result.Json.ToString());
        return result.Json;
    }

    private JsonElement Fails(string actor, params string[] args)
    {
        var result = Call(actor, args);
        Assert.Equal(1, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Json.GetProperty("message").GetString()));
        return result.Json;
    }

    private string New(string kind = "implement")
    {
        var batch = Path.Combine(root, "batch.json");
        File.WriteAllText(batch, $$"""{"tickets":[{"key":"work","title":"work","kind":"{{kind}}","assignee":"worker","instruction_ref":"instruction.md"}]}""");
        var id = Ok("operator", "register-batch", batch)[0].GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        return id;
    }

    [Fact]
    public async Task FailedSpawnRetainsAdapterCodeKindMessageAndEvidence()
    {
        var id = New();
        // The CLI composes the prompt with the staging section, so the reference spawn uses the
        // same prompt: the two runs must fail with the same evidence.
        var prompt = "instruction.md" + StagingTail(id);
        await using var adapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh"),
            "auth-error"));
        var original = await adapter.SpawnAsync(new(id, "instruction.md", root, "workspace-write", "fake-model", prompt));
        Assert.NotNull(original.Error);
        var error = Fails("worker", "spawn", id, "--fake-scenario", "auth-error");
        Assert.Equal(new[] { "code", "kind", "message", "details" }, error.EnumerateObject().Select(p => p.Name));
        Assert.Equal(original.Error.Code, error.GetProperty("code").GetString());
        Assert.Equal(original.Error.Kind.ToString(), error.GetProperty("kind").GetString());
        Assert.Equal(original.Error.Message, error.GetProperty("message").GetString());
        Assert.Equal(Assert.IsType<string>(original.Error.Details), error.GetProperty("details").GetString());
        Status(id, "ready");
    }

    private int ArchiveCount(string id)
    {
        using var provider = Provider();
        return provider.GetRequiredService<IArchiveRepository>().GetByTicket(new(id)).Count;
    }

    private JsonElement Show(string id) => Ok("operator", "show", id);
    private void Status(string id, string status) => Assert.Equal(status, Show(id).GetProperty("ticket").GetProperty("status").GetString());
    private JsonElement Report(string id, bool claims = true) => Ok("worker", ["report", id, "--file", Path.Combine(root, "report.md"),
        .. (claims ? new[] { "--claims", Path.Combine(root, "claims.json") } : Array.Empty<string>())]);
    private void ConfirmAudit(string id, string actor = "operator", string session = "audit-session")
    {
        using var provider = Provider();
        if (provider.GetRequiredService<HandoffService>().GetStatus(new TicketId(id), new(actor), session).AuditReady) return;
        HandoffFixture.SeedInputs(Connection, MewMew, new(id));
        HandoffFixture.Confirm(provider, root, new(id), new(actor), session).GetAwaiter().GetResult();
    }
    private JsonElement Verdict(string id, string result, params string[] extra)
    {
        ConfirmAudit(id);
        return Ok("operator", ["verdict", id, "--result", result, "--reason", "Audited result",
            "--model", "auditor-model", "--session", "audit-session", .. extra]);
    }

    [Theory]
    [InlineData("operator", "no_handoff")]
    [InlineData("operator", "not_confirmed")]
    [InlineData("operator", "stale")]
    [InlineData("boss", "no_handoff")]
    [InlineData("boss", "not_confirmed")]
    [InlineData("boss", "stale")]
    public void FinalVerdictCliEnforcesHandoffBeforeRecordingOrArchiving(string actor, string state)
    {
        var id = New();
        Ok("worker", "spawn", id);
        Report(id);
        Ok("operator", "review", id); // Stage1 remains the existing report/verification flow.
        if (state != "no_handoff")
        {
            var package = Ok(actor, "handoff", id, "--output", "gate-package").GetProperty("directory").GetString()!;
            if (state == "stale")
            {
                Ok(actor, "handoff-confirm", package, "--session", "session", "--summary", "Reviewed purpose, principles and resume point.");
                using var provider = Provider();
                provider.GetRequiredService<ITicketEventStore>().Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow,
                    new("worker"), new(id), TicketEventKind.ReportRegistered, ReportId: Guid.NewGuid()));
            }
        }
        var before = Show(id).ToString();
        var archives = ArchiveCount(id);
        var files = Directory.GetFiles(MewMew, "*", SearchOption.AllDirectories).Order().ToArray();
        var error = Fails(actor, "verdict", id, "--result", "accept", "--reason", "checked", "--model", "model", "--session", "session");
        Assert.Contains("Handoff " + state, error.GetProperty("message").GetString());
        Assert.Equal(before, Show(id).ToString());
        Assert.Equal(archives, ArchiveCount(id));
        Assert.Equal(files, Directory.GetFiles(MewMew, "*", SearchOption.AllDirectories).Order());
        ConfirmAudit(id, actor, "session");
        Ok(actor, "verdict", id, "--result", "accept", "--reason", "checked", "--model", "model", "--session", "session");
        Status(id, "in_review");
        Assert.Equal(2, Show(id).GetProperty("verdicts").GetArrayLength());
    }

    [Fact]
    public void ExecutionRecoveryCommandsRequireEvidenceAndPreserveUnknownResult()
    {
        var id = New("implement"); _ = Ok("worker", "spawn", id);
        string key; int version;
        using (var c = new SqliteConnection(Connection))
        {
            c.Open(); using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE session_attempts SET ended_at=NULL,exit_code=NULL,outcome='unknown'; UPDATE execution_intents SET state='uncertain',version=version+1; SELECT intent_id,version FROM execution_intents";
            using var reader = cmd.ExecuteReader(); Assert.True(reader.Read()); key = reader.GetString(0); version = reader.GetInt32(1);
        }
        var shown = Ok("operator", "execution", "show", key);
        Assert.Equal("uncertain", shown.GetProperty("state").GetString());
        Fails("operator", "execution", "resolve", key, "--version", version.ToString(), "--kind", "result_unknown", "--reason", "checked", "--evidence", "fixture stopped");
        var result = Ok("operator", "execution", "resolve", key, "--version", version.ToString(), "--kind", "result_unknown", "--reason", "checked", "--evidence", "fixture completed and is absent", "--execution-absent");
        Assert.Equal("finished", result.GetProperty("state").GetString());
        Status(id, "interrupted");
        Assert.False(Ok("operator", "execution", "reconcile").GetProperty("recovery_required").GetBoolean());
        using var db = new SqliteConnection(Connection); db.Open(); using var query = db.CreateCommand();
        query.CommandText = "SELECT outcome FROM session_attempts"; Assert.Equal("unknown", query.ExecuteScalar());
        query.CommandText = "SELECT actor_id FROM execution_intent_events WHERE reason='recovery_execution_absent_result_unknown'";
        Assert.Equal("operator", query.ExecuteScalar());
    }

    [Theory]
    [InlineData("implement")]
    [InlineData("survey")]
    public void T_E2E01_FullLoopRecordsAndVerifiesArchive(string kind)
    {
        var id = New(kind);
        var session = Ok("worker", "spawn", id);
        Status(id, "in_progress");
        Assert.False(string.IsNullOrWhiteSpace(Show(id).GetProperty("ticket").GetProperty("baseline_json").GetString()));
        Assert.True(Report(id, kind == "implement").GetProperty("verified").GetBoolean());
        Status(id, "processed");
        Ok("operator", "review", id);
        Status(id, "in_review");
        Verdict(id, "accept");
        Status(id, "in_review");
        Fails("operator", "accept", id);
        Fails("disabled", "accept", id);
        Ok("boss", "accept", id);
        Status(id, "accepted");
        Directory.CreateDirectory(Path.Combine(root, "deliverables"));
        File.Copy(Path.Combine(root, "result.txt"), Path.Combine(root, "deliverables/result.txt"));
        var archive = Ok("operator", "archive", id, "--action", "accept", "--files", "deliverables", "report.md");
        var archiveId = archive.GetProperty("archive_id").GetGuid();
        using var p = Provider();
        Assert.True(p.GetRequiredService<ZipDeKure>().VerifyArchive(archiveId).IsMatch);
        Assert.Equal(3, p.GetRequiredService<JudgmentService>().VerifyChain(new(id)).CheckedCount);
        Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain(new(id)).IsValid);
        using var zip = ZipFile.OpenRead(Path.Combine(MewMew, archive.GetProperty("zip_path").GetString()!));
        using var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open());
        var manifest = JsonSerializer.Deserialize<ArchiveManifest>(reader.ReadToEnd())!;
        Assert.Equal(new[] { "deliverables/result.txt", "report.md" }, manifest.Files.Select(f => f.Path));
        Assert.Equal("first\nsecond\n", Read(zip.GetEntry("deliverables/result.txt")!));
        var show = Show(id);
        Assert.Single(show.GetProperty("sessions").EnumerateArray());
        Assert.Single(show.GetProperty("reports").EnumerateArray());
        Assert.Equal(3, show.GetProperty("verdicts").GetArrayLength());
        var events = show.GetProperty("events").EnumerateArray().ToArray();
        Assert.Contains(events, e => e.GetProperty("event_kind").GetString() == "verification_completed");
        Assert.Contains(events, e => e.GetProperty("event_kind").GetString() == "archive_built");
        Assert.Equal(new[] { "new", "ready", "in_progress", "processed", "in_review", "accepted" },
            events.Where(e => e.GetProperty("to").ValueKind != JsonValueKind.Null).Select(e => e.GetProperty("to").GetString()));
        Assert.Equal(session.GetProperty("external_session_id").GetString(), show.GetProperty("sessions")[0].GetProperty("external_session_id").GetString());
    }

    [Fact]
    public void SnapshotV2ExportsCapturedInstructionAndEntireRealWorkflowInRecordedOrder()
    {
        var id = New("implement"); // register captures instruction.md before ready.
        var captured = Ok("boss", "document", "versions", "instruction.md");
        Assert.Single(captured.EnumerateArray());
        Ok("worker", "spawn", id);
        Ok("worker", "progress", id, "--percent", "42", "--note", "Building timeline");
        Report(id);
        Ok("operator", "review", id);
        Verdict(id, "accept");
        Ok("boss", "accept", id);
        using var provider = Provider();
        var history = provider.GetRequiredService<ITicketEventStore>().GetAll().Where(e => e.TicketId.Value == id).ToArray();
        var output = root + "-viewer.json";
        try
        {
            new MeOwVERsE.Cli.Infrastructure.SnapshotExporter(Connection, root, MewMew).Export(output);
            using var json = JsonDocument.Parse(File.ReadAllText(output));
            var ticket = Assert.Single(json.RootElement.GetProperty("tickets").EnumerateArray());
            Assert.Equal(File.ReadAllText(Path.Combine(MewMew, "instruction.md")), ticket.GetProperty("instruction").GetString());
            Assert.False(ticket.GetProperty("instruction_truncated").GetBoolean());
            Assert.Equal("accepted", ticket.GetProperty("status").GetString());
            var timeline = ticket.GetProperty("timeline").EnumerateArray().ToArray();
            Assert.Equal(history.Length, timeline.Length);
            Assert.Equal(history.Select(e => e.ActorId.Value), timeline.Select(e => e.GetProperty("actor").GetString()));
            Assert.Equal(history.Select(e => e.OccurredAt), timeline.Select(e => e.GetProperty("at").GetDateTimeOffset()));
            Assert.All(timeline, e => Assert.Equal(TimeSpan.Zero, e.GetProperty("at").GetDateTimeOffset().Offset));
            using var connection = new SqliteConnection(Connection); connection.Open(); using var query = connection.CreateCommand();
            query.CommandText = "SELECT rowid,event_kind FROM events WHERE ticket_id=$id ORDER BY rowid";
            query.Parameters.AddWithValue("$id", id);
            using var rows = query.ExecuteReader();
            foreach (var entry in timeline)
            {
                Assert.True(rows.Read());
                Assert.Equal(rows.GetInt64(0), entry.GetProperty("sequence").GetInt64());
                Assert.Equal(rows.GetString(1), entry.GetProperty("kind").GetString());
            }
            Assert.False(rows.Read());
            Assert.Contains(timeline, e => e.GetProperty("kind").GetString() == "registered");
            Assert.Contains(timeline, e => e.GetProperty("summary").GetString() == "ready -> in_progress");
            Assert.Contains(timeline, e => e.GetProperty("summary").GetString() == "42% Building timeline");
            Assert.Contains(timeline, e => e.GetProperty("kind").GetString() == "report_registered" && e.GetProperty("summary").GetString()!.StartsWith("ReportId: "));
            Assert.Contains(timeline, e => e.GetProperty("summary").GetString() == "accept: Audited result");
            Assert.Contains(timeline, e => e.GetProperty("kind").GetString() == "status_changed" && e.GetProperty("summary").GetString()!.StartsWith("in_review -> accepted"));
        }
        finally { File.Delete(output); }
    }

    private (string Id, Func<JsonElement> Complete) PrepareAutoArchive(string command)
    {
        var id = New();
        Ok("worker", "spawn", id);
        if (command == "report") return (id, () => Report(id));
        Report(id);
        if (command == "review") return (id, () => Ok("operator", "review", id));
        Ok("operator", "review", id);
        if (command == "verdict")
        {
            ConfirmAudit(id);
            return (id, () => Verdict(id, "accept"));
        }
        Verdict(id, "accept");
        return (id, () => Ok("boss", "accept", id));
    }

    [Theory]
    [InlineData("report", "processed")]
    [InlineData("review", "in_review")]
    [InlineData("verdict", "in_review")]
    [InlineData("accept", "accepted")]
    public void AutoArchiveCapturesExactActionFilesAndExplicitRetryIsIdempotent(string command, string status)
    {
        var (id, complete) = PrepareAutoArchive(command);
        var result = complete();
        Status(id, status);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("archive_warning").ValueKind);
        var actionId = command == "report" ? result.GetProperty("report").GetProperty("report_id").GetGuid()
            : result.GetProperty("verdict").GetProperty("verdict_id").GetGuid();
        var token = $"{command}_{actionId:N}";
        Assert.Equal(token, result.GetProperty("action_token").GetString());
        var archive = result.GetProperty("archive");
        Assert.Equal(token, archive.GetProperty("action_kind").GetString());
        var report = Show(id).GetProperty("reports")[0].GetProperty("report");
        var document = Path.Combine(MewMew, report.GetProperty("body_ref").GetString()!);
        var record = Path.Combine(MewMew, "Actions", id, token + ".json");
        var zipPath = Path.Combine(MewMew, archive.GetProperty("zip_path").GetString()!);
        var before = File.ReadAllBytes(zipPath);
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            var manifest = JsonSerializer.Deserialize<ArchiveManifest>(Read(zip.GetEntry("manifest.json")!))!;
            Assert.Equal(new[] { record, document }.Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Order(StringComparer.Ordinal),
                manifest.Files.Select(f => f.Path));
            Assert.Equal("Work completed.\n", Read(zip.GetEntry(Path.GetRelativePath(root, document))!));
            using var action = JsonDocument.Parse(Read(zip.GetEntry(Path.GetRelativePath(root, record))!));
            if (command == "report")
            {
                Assert.Equal(actionId, action.RootElement.GetProperty("report").GetProperty("ReportId").GetGuid());
                Assert.Single(action.RootElement.GetProperty("verifications").EnumerateArray());
                Assert.True(action.RootElement.GetProperty("verified").GetBoolean());
            }
            else Assert.Equal(actionId, action.RootElement.GetProperty("Verdict").GetProperty("VerdictId").GetGuid());
        }
        var count = ArchiveCount(id);
        // Even unavailable input files do not matter once this action has a preserved archive.
        for (var i = 0; i < 2; i++)
        {
            var retry = Ok("operator", "archive", id, "--action", token, "--files", "missing.json");
            Assert.Equal(archive.GetProperty("archive_id").GetGuid(), retry.GetProperty("archive_id").GetGuid());
        }
        Assert.Equal(count, ArchiveCount(id));
        Assert.Equal(before, File.ReadAllBytes(zipPath));
        if (command != "verdict")
        {
            var repeat = command == "report"
                ? Call("worker", "report", id, "--file", Path.Combine(root, "report.md"), "--claims", Path.Combine(root, "claims.json"))
                : Call(command == "accept" ? "boss" : "operator", command, id);
            Assert.Equal(1, repeat.Code);
            Assert.Equal(count, ArchiveCount(id));
        }
        using var provider = Provider();
        Assert.True(provider.GetRequiredService<ZipDeKure>().VerifyArchive(archive.GetProperty("archive_id").GetGuid()).IsMatch);
        Assert.Single(Show(id).GetProperty("events").EnumerateArray(), e =>
            e.GetProperty("event_kind").GetString() == "archive_built" &&
            e.GetProperty("archive_id").GetGuid() == archive.GetProperty("archive_id").GetGuid());
    }

    [Theory]
    [InlineData("report", "processed")]
    [InlineData("review", "in_review")]
    [InlineData("verdict", "in_review")]
    [InlineData("accept", "accepted")]
    public void AutoArchiveFailureWarnsWithoutUndoingActionAndExplicitArchiveRetries(string command, string status)
    {
        var (id, complete) = PrepareAutoArchive(command);
        // A file at the per-ticket archive directory forces a deterministic failure even as root.
        var archiveDirectory = Path.Combine(MewMew, "Archive", id);
        var saved = archiveDirectory + ".saved";
        Directory.CreateDirectory(Path.GetDirectoryName(archiveDirectory)!);
        if (Directory.Exists(archiveDirectory)) Directory.Move(archiveDirectory, saved);
        File.WriteAllText(archiveDirectory, "blocked archive output");
        var result = complete();
        Status(id, status);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("archive").ValueKind);
        var warning = result.GetProperty("archive_warning");
        Assert.Contains("Archive warning: action completed", warning.GetProperty("message").GetString());
        Assert.False(result.TryGetProperty("error", out _));
        var token = result.GetProperty("action_token").GetString()!;
        Assert.Equal(token, warning.GetProperty("action_token").GetString());
        File.Delete(archiveDirectory);
        if (Directory.Exists(saved)) Directory.Move(saved, archiveDirectory);
        var files = warning.GetProperty("files").EnumerateArray().Select(f => f.GetString()!).ToArray();
        Assert.All(files, f => Assert.True(File.Exists(f)));
        var retry = Ok("operator", ["archive", id, "--action", token, "--files", .. files]);
        Assert.Equal(token, retry.GetProperty("action_kind").GetString());
        var again = Ok("operator", ["archive", id, "--action", token, "--files", .. files]);
        Assert.Equal(retry.GetProperty("archive_id").GetGuid(), again.GetProperty("archive_id").GetGuid());
        Status(id, status);
        using var provider = Provider();
        Assert.True(provider.GetRequiredService<ZipDeKure>().VerifyArchive(retry.GetProperty("archive_id").GetGuid()).IsMatch);
    }

    [Fact]
    public void AutoArchiveRecordWriteFailureKeepsActionAndWarnsInHumanOutput()
    {
        var (id, _) = PrepareAutoArchive("review");
        var actions = Path.Combine(MewMew, "Actions", id);
        Directory.Move(actions, actions + ".saved");
        File.WriteAllText(actions, "blocked record directory");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var count = ArchiveCount(id);
        Assert.Equal(0, Program.Run(["--db", Db, "--workspace", root, "--actor", "operator", "review", id], output, error));
        Assert.Equal("", error.ToString());
        using var result = JsonDocument.Parse(output.ToString());
        Assert.Equal(JsonValueKind.Null, result.RootElement.GetProperty("archive").ValueKind);
        Assert.Contains("Archive warning: action completed", result.RootElement.GetProperty("archive_warning").GetProperty("message").GetString());
        Status(id, "in_review");
        Assert.Single(Show(id).GetProperty("verdicts").EnumerateArray());
        Assert.Equal(count, ArchiveCount(id));
    }

    [Fact]
    public void ArchiveRestoreAndPreserveCliKeepIdentityAndEnforceActorAndNoOverwrite()
    {
        var ticket = Ok("operator", "register", "--title", "restore-cli").GetProperty("id").GetString()!;
        var archive = Ok("operator", "archive", ticket, "--action", "report", "--files", "report.md");
        var id = archive.GetProperty("archive_id").GetString()!;
        var path = Path.Combine(MewMew, archive.GetProperty("zip_path").GetString()!); var bytes = File.ReadAllBytes(path);
        using (var c = new SqliteConnection(Connection))
        {
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "DELETE FROM archive_snapshots; DELETE FROM archive_entries; DELETE FROM archive_blobs"; cmd.ExecuteNonQuery();
        }
        Fails("operator", "archive", "restore", id);
        Fails("unknown", "archive", "preserve", id);
        Ok("operator", "archive", "preserve", id); Ok("operator", "archive", "preserve", id);
        File.Delete(path); Fails("unknown", "archive", "restore", id);
        var restored = Ok("operator", "archive", "restore", id);
        Assert.Equal(id, restored.GetProperty("archive_id").GetString()); Assert.Equal(bytes, File.ReadAllBytes(path));
        Ok("operator", "archive", "restore", id); File.WriteAllText(path, "conflict");
        Fails("operator", "archive", "restore", id); Assert.Equal("conflict", File.ReadAllText(path));
        var events = Show(ticket).GetProperty("events").EnumerateArray().ToArray();
        Assert.Single(events, e => e.GetProperty("event_kind").GetString() == "archive_built");
        Assert.Single(events, e => e.GetProperty("event_kind").GetString() == "archive_preserved");
        Assert.Equal(2, events.Count(e => e.GetProperty("event_kind").GetString() == "archive_restored"));
    }

    private static string Read(ZipArchiveEntry entry) { using var reader = new StreamReader(entry.Open()); return reader.ReadToEnd(); }

    [Fact]
    public void OperatorBridgesCleanWorkerExitAndResumesSavedSession()
    {
        // The operator also owns the fake worker session: resume retains its actor/CLI ownership gate.
        using (var p = Provider())
        {
            var registry = p.GetRequiredService<RegistryService>();
            registry.RegisterActor(new(new("cli-operator"), "CLI operator", ActorKind.Cli, DateTimeOffset.UtcNow,
                CliKind.Fake, Path.Combine(AppContext.BaseDirectory, "fake-cli/fake-cli.sh"), "probe",
                registry.GetActor(new("worker"))!.ProbeSnapshot, state: ActorState.Active));
        }
        var id = New();
        var original = Ok("cli-operator", "spawn", id).GetProperty("external_session_id").GetString();
        Status(id, "in_progress");
        var first = Show(id).GetProperty("sessions")[0];
        Assert.Equal("succeeded", first.GetProperty("outcome").GetString());
        Assert.Equal(0, first.GetProperty("exit_code").GetInt32());
        Assert.Equal(JsonValueKind.String, first.GetProperty("ended_at").ValueKind);
        Ok("cli-operator", "transition", id, "--to", "interrupted", "--reason", "ambiguity needs judgment");
        Status(id, "interrupted");
        var resumed = Ok("cli-operator", "resume", id);
        Assert.Equal(original, resumed.GetProperty("external_session_id").GetString());
        Status(id, "in_progress");
        var attempts = Show(id).GetProperty("sessions");
        Assert.Equal(2, attempts.GetArrayLength());
        Assert.Equal(attempts[0].GetProperty("external_session_pk").GetString(),
            attempts[1].GetProperty("external_session_pk").GetString());
        Assert.Equal(2, attempts[1].GetProperty("attempt_no").GetInt32());
    }

    [Fact]
    public void T_E2E02_RejectionResumesRecordedSessionWithReportAndReasonContext()
    {
        var id = New();
        var original = Ok("worker", "spawn", id).GetProperty("external_session_id").GetString();
        File.WriteAllText(Path.Combine(root, "claims.json"), """[{"kind":"file_exists","path":"ghost.txt"}]""");
        var report = Report(id);
        Assert.False(report.GetProperty("verified").GetBoolean());
        Assert.False(report.GetProperty("verifications")[0].GetProperty("matches").GetBoolean());
        Status(id, "processed");
        Ok("operator", "review", id);
        Verdict(id, "reject", "--reason-code", "missing_file", "--reason-location", "ghost.txt");
        Status(id, "rejected");
        var resumed = Ok("worker", "resume", id);
        Assert.Equal(original, resumed.GetProperty("external_session_id").GetString());
        Status(id, "in_progress");
        using var provenance = JsonDocument.Parse(resumed.GetProperty("capture_provenance").GetString()!);
        var reference = provenance.RootElement.GetProperty("Request").GetProperty("PromptReference").GetString()!;
        using var context = JsonDocument.Parse(File.ReadAllText(reference));
        Assert.Equal("missing_file", context.RootElement.GetProperty("rejections")[0].GetProperty("ReasonCode").GetString());
        Assert.Equal("ghost.txt", context.RootElement.GetProperty("rejections")[0].GetProperty("ReasonLocation").GetString());
        Assert.Equal(report.GetProperty("report").GetProperty("report_id").GetGuid(), context.RootElement.GetProperty("reports")[0].GetProperty("ReportId").GetGuid());
        File.WriteAllText(Path.Combine(root, "ghost.txt"), "fixed");
        Assert.True(Report(id).GetProperty("verified").GetBoolean());
        Ok("operator", "review", id);
        Verdict(id, "accept");
        Ok("boss", "accept", id);
        Status(id, "accepted");
        var show = Show(id);
        Assert.Equal(2, show.GetProperty("sessions").GetArrayLength());
        var history = show.GetProperty("sessions");
        Assert.Equal(history[0].GetProperty("external_session_pk").GetString(), history[1].GetProperty("external_session_pk").GetString());
        Assert.NotEqual(history[0].GetProperty("session_id").GetGuid(), history[1].GetProperty("session_id").GetGuid());
        Assert.Equal(1, history[0].GetProperty("attempt_no").GetInt32());
        Assert.Equal(2, history[1].GetProperty("attempt_no").GetInt32());
        Assert.True(history[0].GetProperty("recorded_order").GetInt64() < history[1].GetProperty("recorded_order").GetInt64());
        Assert.Equal(2, show.GetProperty("reports").GetArrayLength());
        using var p = Provider();
        Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain(new(id)).IsValid);
    }

    [Theory]
    [InlineData("no-session-id")]
    [InlineData("garbled-session-id")]
    public void SessionCaptureFailureNeverEntersInProgress(string scenario)
    {
        var id = New();
        Fails("worker", "spawn", id, "--fake-scenario", scenario);
        Status(id, "ready");
        var show = Show(id);
        Assert.Empty(show.GetProperty("sessions").EnumerateArray());
        Assert.DoesNotContain(show.GetProperty("events").EnumerateArray(), e => e.GetProperty("to").GetString() == "in_progress");
    }

    [Fact]
    public void InvalidReportsAndUnsignedVerdictsDoNotMutateHistoryAndFailIsRecorded()
    {
        var id = New();
        Fails("operator", "review", id);
        Ok("worker", "spawn", id);
        Fails("worker", "report", id, "--file", Path.Combine(root, "report.md"));
        Status(id, "in_progress");
        Assert.Empty(Show(id).GetProperty("reports").EnumerateArray());
        Report(id);
        Ok("operator", "review", id);
        ConfirmAudit(id, session: "s");
        Fails("operator", "verdict", id, "--result", "accept", "--reason", "unsigned");
        Fails("operator", "verdict", id, "--result", "reject", "--reason", "vague", "--model", "m", "--session", "s");
        Fails("boss", "accept", id); // Requires final audit first.
        Assert.Single(Show(id).GetProperty("verdicts").EnumerateArray());
        Verdict(id, "fail");
        Status(id, "failed");
        Assert.Equal("fail", Show(id).GetProperty("verdicts")[1].GetProperty("decision").GetString());
        using var p = Provider();
        Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain(new(id)).IsValid);
    }

    [Fact]
    public void ChangedAuditRequiresExplicitReversalAndPreservesChain()
    {
        var id = New();
        Ok("worker", "spawn", id);
        Report(id);
        Ok("operator", "review", id);
        var audit = Verdict(id, "accept").GetProperty("verdict").GetProperty("verdict_id").GetString()!;
        ConfirmAudit(id, session: "s");
        Fails("operator", "verdict", id, "--result", "reject", "--reason", "correction", "--model", "m", "--session", "s",
            "--reason-code", "incorrect", "--reason-location", "result.txt:1");
        Status(id, "in_review");
        Verdict(id, "reject", "--reason-code", "incorrect", "--reason-location", "result.txt:1", "--reverses", audit);
        Status(id, "rejected");
        using var p = Provider();
        Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain(new(id)).IsValid);
        Assert.Contains(Show(id).GetProperty("events").EnumerateArray(), e => e.GetProperty("event_kind").GetString() == "verdict_reversed");
    }

    [Fact]
    public async Task CodexActorSpawnUsesRealAdapterThroughCliComposition()
    {
        var bin = Path.Combine(root, "bin");
        Directory.CreateDirectory(bin);
        var executable = Path.Combine(bin, "codex");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "codex-cli.py");
        File.WriteAllText(executable, $"#!/bin/sh\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(executable,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await using (var adapter = new CodexWorkerAdapter(executable))
        {
            var probe = await adapter.ProbeAsync();
            Assert.Null(probe.Error);
            using var provider = Provider();
            provider.GetRequiredService<RegistryService>().RegisterActor(new(new("codex-worker"), "Codex",
                ActorKind.Cli, DateTimeOffset.UtcNow, CliKind.Codex, executable, "probe", probe,
                state: ActorState.Active));
        }
        var id = Ok("operator", "register", "--title", "Codex dispatch", "--instruction", "instruction.md",
            "--assignee", "codex-worker").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.Environment["PATH"] = bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        foreach (var arg in new[] { typeof(Program).Assembly.Location, "--db", Db, "--workspace", root,
            "--actor", "codex-worker", "--json", "spawn", id, "--prompt", "verbatim smoke prompt" })
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal("", await stderr);
            Assert.Equal(0, process.ExitCode);
            using var result = JsonDocument.Parse(await stdout);
            Assert.Equal("codex", result.RootElement.GetProperty("cli_kind").GetString());
            Assert.Equal("fake-model", result.RootElement.GetProperty("model").GetString());
            Status(id, "in_progress");
            var session = Show(id).GetProperty("sessions")[0];
            Assert.Equal("11111111-2222-4333-8444-555555555555", session.GetProperty("external_session_id").GetString());
            Assert.Equal(0, session.GetProperty("exit_code").GetInt32());
            Assert.Equal(JsonValueKind.Null, session.GetProperty("error_kind").ValueKind);
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
    }

    [Fact]
    public void OpenCodeActorSpawnPersistsAcpIdentityUnmeteredProvenanceAndUsage()
    {
        var bin = Path.Combine(root, "opencode-bin");
        Directory.CreateDirectory(bin);
        var executable = Path.Combine(bin, "opencode");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "opencode-cli.py");
        File.WriteAllText(executable, $"#!/bin/sh\nexport KKT_OPENCODE_EXTRA_MODELS='opencode/model'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(executable,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", bin + Path.PathSeparator + previousPath);
            var registered = Ok("boss", "actor", "register", "opencode-worker", "--kind", "cli", "--cli", "opencode");
            Assert.Equal("disabled", registered.GetProperty("state").GetString());
            var probe = Ok("boss", "actor", "probe", "opencode-worker");
            Assert.True(probe.GetProperty("is_authenticated").GetBoolean());
            Assert.Contains("opencode/model", probe.GetProperty("snapshot").GetProperty("models").EnumerateArray().Select(m => m.GetString()));

            var id = Ok("operator", "register", "--title", "OpenCode dispatch", "--instruction", "instruction.md",
                "--assignee", "opencode-worker").GetProperty("id").GetString()!;
            Ok("operator", "ready", id);
            var spawned = Ok("opencode-worker", "spawn", id, "--model", "opencode/model", "--prompt", "verbatim ACP prompt");
            Assert.Equal("ses_12345678901234567890123456", spawned.GetProperty("external_session_id").GetString());

            var session = Show(id).GetProperty("sessions")[0];
            Assert.Equal("ses_12345678901234567890123456", session.GetProperty("external_session_id").GetString());
            using var provenance = JsonDocument.Parse(session.GetProperty("capture_provenance").GetString()!);
            Assert.Equal("adapter.confirmed_session_event+unmetered", provenance.RootElement.GetProperty("Capture").GetString());

            using var connection = new SqliteConnection(Connection);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT completion_evidence FROM execution_intents WHERE ticket_id=$ticket AND state='finished'";
            command.Parameters.AddWithValue("$ticket", id);
            using var evidence = JsonDocument.Parse((string)command.ExecuteScalar()!);
            var output = evidence.RootElement.GetProperty("StandardOutput").EnumerateArray().Select(line => line.GetString() ?? "");
            using var usage = JsonDocument.Parse(output.Single(line => line.Contains("stopReason", StringComparison.Ordinal)));
            Assert.Equal("end_turn", usage.RootElement.GetProperty("stopReason").GetString());
            Assert.Equal(7, usage.RootElement.GetProperty("usage").GetProperty("totalTokens").GetInt32());
        }
        finally { Environment.SetEnvironmentVariable("PATH", previousPath); }
    }

    [Fact]
    public async Task InterruptFromAnotherCliStopsRunningSessionWithoutInventingAnErrorAndCanResume()
    {
        var id = New();
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { typeof(Program).Assembly.Location, "--db", Db, "--workspace", root,
            "--actor", "worker", "--json", "spawn", id, "--fake-scenario", "interruptible" }) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (Show(id).GetProperty("ticket").GetProperty("status").GetString() != "in_progress")
            {
                Assert.True(DateTime.UtcNow < deadline, "Spawn did not enter in_progress.");
                await Task.Delay(25);
            }
            var session = Ok("operator", "interrupt", id);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(0, process.ExitCode);
            Assert.Equal("", await stderr);
            using var started = JsonDocument.Parse(await stdout);
            Assert.Equal(started.RootElement.GetProperty("external_session_id").GetString(), session.GetProperty("external_session_id").GetString());
            Assert.Equal(started.RootElement.GetProperty("session_id").GetGuid(), session.GetProperty("session_id").GetGuid());
            Assert.Equal(started.RootElement.GetProperty("external_session_pk").GetString(), session.GetProperty("external_session_pk").GetString());
            Assert.Equal(1, session.GetProperty("attempt_no").GetInt32());
            Status(id, "interrupted");
            var show = Show(id);
            Assert.NotEqual(JsonValueKind.Null, show.GetProperty("sessions")[0].GetProperty("ended_at").ValueKind);
            Assert.Equal(JsonValueKind.Null, show.GetProperty("sessions")[0].GetProperty("error_kind").ValueKind);
            Assert.Contains(show.GetProperty("events").EnumerateArray(), e => e.GetProperty("reason").GetString() == "interrupt_requested");
            var resumed = Ok("worker", "resume", id);
            Assert.Equal(session.GetProperty("external_session_id").GetString(), resumed.GetProperty("external_session_id").GetString());
            Status(id, "in_progress");
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
    }

    [Fact]
    public void QuestionAllowsClaimlessReportAndStoredBodyIsAnImmutableCopy()
    {
        var id = New("question");
        Ok("worker", "spawn", id);
        var report = Report(id, false).GetProperty("report");
        var stored = Path.Combine(MewMew, report.GetProperty("body_ref").GetString()!);
        File.WriteAllText(Path.Combine(root, "report.md"), "overwritten source");
        Assert.Equal("Work completed.\n", File.ReadAllText(stored));
        Status(id, "processed");
        Ok("operator", "review", id);
        Status(id, "in_review");
    }

    [Fact]
    public void StatusEventFailureRollsBackReportAndVerdictTogetherWithTransitions()
    {
        void Sql(string text)
        {
            using var connection = new SqliteConnection(Connection);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = text;
            command.ExecuteNonQuery();
        }
        const string failStatus = "CREATE TRIGGER fail_status BEFORE INSERT ON events WHEN NEW.event_kind='status_changed' BEGIN SELECT RAISE(ABORT,'injected status failure'); END";
        var id = New();
        Ok("worker", "spawn", id);
        var count = Show(id).GetProperty("events").GetArrayLength();
        Sql(failStatus);
        Fails("worker", "report", id, "--file", Path.Combine(root, "report.md"), "--claims", Path.Combine(root, "claims.json"));
        Status(id, "in_progress");
        Assert.Empty(Show(id).GetProperty("reports").EnumerateArray());
        Assert.Equal(count, Show(id).GetProperty("events").GetArrayLength());
        Assert.Empty(Directory.GetFiles(Path.Combine(MewMew, "Reports"), "*.md", SearchOption.AllDirectories));
        Sql("DROP TRIGGER fail_status");
        Report(id);
        Ok("operator", "review", id);
        ConfirmAudit(id, session: "s");
        count = Show(id).GetProperty("events").GetArrayLength();
        Sql(failStatus);
        Fails("operator", "verdict", id, "--result", "reject", "--reason", "wrong", "--model", "m", "--session", "s",
            "--reason-code", "wrong", "--reason-location", "result.txt:1");
        Status(id, "in_review");
        Assert.Single(Show(id).GetProperty("verdicts").EnumerateArray());
        Assert.Equal(count, Show(id).GetProperty("events").GetArrayLength());
        Sql("DROP TRIGGER fail_status");
        Verdict(id, "reject", "--reason-code", "wrong", "--reason-location", "result.txt:1");
        Status(id, "rejected");
        using var p = Provider();
        Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain(new(id)).IsValid);
    }

    [Fact]
    public void ClaimlessReportWithoutVerificationCompletionCannotEnterReview()
    {
        var id = New("survey");
        using (var p = Provider())
        {
            var ticketing = p.GetRequiredService<TicketingService>();
            Assert.True(ticketing.Transition(new(id), TicketStatus.InProgress, new("worker")).Success);
            p.GetRequiredService<IReportRepository>().Save(new(Guid.NewGuid(), new(id), 1, "unverified.md", [], new("worker"), DateTimeOffset.UtcNow), []);
            Assert.True(ticketing.Transition(new(id), TicketStatus.Processed, new("worker")).Success);
        }
        Fails("operator", "review", id);
        Status(id, "processed");
        Assert.Empty(Show(id).GetProperty("verdicts").EnumerateArray());
    }

    [Fact]
    public void ProgressRecordsExactPayloadAndAllowsDecreasingPercent()
    {
        var id = New();
        Ok("worker", "spawn", id);
        const string note = "  [42%] Display()メソッド実装中  ";
        Ok("worker", "progress", id, "--percent", "100", "--note", new string('猫', 500));
        var result = Ok("operator", "progress", id, "--percent", "42", "--note", note);
        Assert.Equal(42, result.GetProperty("progress").GetProperty("percent").GetInt32());
        Assert.Equal(note, result.GetProperty("progress").GetProperty("note").GetString());
        using var provider = Provider();
        var entries = provider.GetRequiredService<ITicketEventStore>().GetAll()
            .Where(e => e.EventKind == TicketEventKind.ProgressReported).ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(new ProgressEvidence(42, note), entries[1].Progress);
        Assert.Equal("operator", entries[1].ActorId.Value);
        Assert.Equal(id, entries[1].TicketId.Value);
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload_json FROM events WHERE event_kind='progress_reported' ORDER BY rowid DESC LIMIT 1";
        var payload = JsonSerializer.Deserialize<JsonElement>((string)command.ExecuteScalar()!);
        Assert.Equal(JsonSerializer.SerializeToElement(new { Percent = 42, Note = note }).ToString(), payload.GetProperty("Progress").ToString());
        Ok("worker", "progress", id, "--percent", "0", "--note", "x");
        Status(id, "in_progress");
    }

    [Theory]
    [InlineData(-1, "valid")]
    [InlineData(101, "valid")]
    [InlineData(42, "")]
    [InlineData(42, "   ")]
    [InlineData(42, "long")]
    public void InvalidProgressDoesNotRecordEvents(int percent, string note)
    {
        var id = New(); Ok("worker", "spawn", id);
        if (note == "long") note = new string('x', 501);
        var count = Show(id).GetProperty("events").GetArrayLength();
        Fails("worker", "progress", id, "--percent", percent.ToString(), "--note", note);
        Assert.Equal(count, Show(id).GetProperty("events").GetArrayLength());
    }

    [Fact]
    public void ProgressRequiresInProgressAndRegisteredNonSystemActorAndRequiredOptions()
    {
        var id = New();
        Assert.Contains("InProgress", Fails("worker", "progress", id, "--percent", "42", "--note", "working").GetProperty("message").GetString());
        Ok("worker", "spawn", id);
        Fails("unknown", "progress", id, "--percent", "42", "--note", "working");
        Fails("system:zipdekure", "progress", id, "--percent", "42", "--note", "working");
        Fails("worker", "progress", id, "--percent", "42");
        Fails("worker", "progress", id, "--note", "working");
        using var provider = Provider();
        foreach (var status in Enum.GetValues<TicketStatus>().Where(s => s != TicketStatus.InProgress))
        {
            // Exercise every status through the service with a synthetic aggregate.
            using var connection = new SqliteConnection(Connection); connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE tickets SET status=$status WHERE ticket_id=$id";
            command.Parameters.AddWithValue("$status", status.ToWireName()); command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
            Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ProgressService>().Report(new(id), new("worker"), 42, "working"));
        }
    }

    [Fact]
    public void WindDefaultsRoundTripsAndRejectsInvalidValuesAndUnauthorizedActors()
    {
        Assert.Equal("calm", Ok("operator", "project", "wind").GetProperty("progress_wind").GetString());
        foreach (var wind in new[] { "breeze", "gout", "calm" })
        {
            Assert.Equal(wind, Ok("operator", "project", "wind", wind).GetProperty("progress_wind").GetString());
            Assert.Equal(wind, Ok("worker", "project", "wind").GetProperty("progress_wind").GetString());
        }
        Fails("operator", "project", "wind", "storm");
        Fails("unknown", "project", "wind", "gout");
        Fails("disabled", "project", "wind", "gout");
        Fails("system:zipdekure", "project", "wind", "gout");
        Assert.Equal("calm", Ok("operator", "project", "wind").GetProperty("progress_wind").GetString());
    }

    [Fact]
    public void WindWithInstallationRegistryUsesExplicitProjectDatastore()
    {
        var registryPath = Path.Combine(root, "registry.db");
        var registryConnection = new SqliteConnectionStringBuilder { DataSource = registryPath, Pooling = false }.ToString();
        using (var database = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(registryConnection))
        {
            var store = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteProjectStore(database);
            var at = DateTimeOffset.UtcNow;
            var plan = new ProjectPlan("Selected project", root, "remote", "github", "framework", "main", "Prompt", new());
            store.Save(new("selected", plan, ProjectInitStep.Complete, at));
            store.Register(new("selected", "Selected project", root, "remote", "github", new(), Db, at));
            store.Select("selected");
        }
        using var output = new StringWriter(); using var error = new StringWriter();
        Assert.Equal(0, Program.Run(["--registry-db", registryPath, "--project", "selected", "--actor", "operator", "--json", "project", "wind", "gout"], output, error));
        Assert.Equal("", error.ToString());
        Assert.Equal("gout", Ok("operator", "project", "wind").GetProperty("progress_wind").GetString());
        using var connection = new SqliteConnection(registryConnection); connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM meta WHERE key='progress_wind'";
        Assert.Null(command.ExecuteScalar());
        using var languageOutput = new StringWriter(); using var languageError = new StringWriter();
        Assert.Equal(0, Program.Run(["--registry-db", registryPath, "--project", "selected", "--actor", "operator", "--json", "project", "language", "fr"], languageOutput, languageError));
        Assert.Equal("fr", Ok("operator", "project", "language").GetProperty("language").GetString());
        command.CommandText = "SELECT value FROM meta WHERE key='user_language'";
        Assert.Null(command.ExecuteScalar());
    }

    [Theory]
    [InlineData(null, null, "calm", null)]
    [InlineData("gout", "calm", "calm", "verbatim\n猫\n")]
    [InlineData("breeze", null, "breeze", null)]
    [InlineData("gout", null, "gout", "custom prompt")]
    [InlineData("gout", "breeze", "breeze", "custom prompt")]
    [InlineData("calm", "gout", "gout", null)]
    public void SpawnUsesEffectiveWindWithoutPersistingOverride(string? projectWind, string? windOverride, string expected, string? prompt)
    {
        if (projectWind is not null) Ok("operator", "project", "wind", projectWind);
        var id = New();
        var capture = Path.Combine(root, "prompt.txt");
        var wrapper = Path.Combine(root, "capture.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        File.WriteAllText(wrapper, $"#!/bin/sh\nprevious=\nfor arg do\n  if [ \"$previous\" = --prompt ]; then printf '%s' \"$arg\" > '{capture}'; fi\n  previous=$arg\ndone\nexec '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var args = new List<string> { "spawn", id, "--fake-script", wrapper };
        if (windOverride is not null) args.AddRange(["--progress-wind", windOverride]);
        if (prompt is not null) args.AddRange(["--prompt", prompt]);
        Ok("worker", args.ToArray());
        var actual = File.ReadAllText(capture);
        // CORRECT-1 D-3: the entrance opens with the ticket's instruction reference; an
        // explicit prompt follows as its own "# Operator instruction" section.
        var original = prompt is null ? "instruction.md"
            : "instruction.md\n\n# Operator instruction\n" + prompt;
        // The staging area rides in its own section at the end of the prompt.
        var tail = StagingTail(id);
        Assert.StartsWith(original, actual);
        Assert.EndsWith(tail, actual);
        if (expected != "calm")
        {
            Assert.StartsWith(original + "\n\n# In-flight progress reporting (" + expected + ")", actual);
            Assert.Contains($"kk progress {id} --actor worker --percent <n> --note \"<one line>\"", actual);
            foreach (var text in new[] { "Classify your own ticket's size", "Every 50% (or only at completion)", "Every 25%", "Every 10% or 5%", "[42%]" })
                Assert.Contains(text, actual);
            Assert.Equal(expected == "gout", actual.Contains("problems encountered, impressions, and current state"));
        }
        else Assert.Equal(original + tail, actual);
        Assert.Equal(projectWind ?? "calm", Ok("operator", "project", "wind").GetProperty("progress_wind").GetString());
    }

    [Fact]
    public void LanguageCliDetectsOnlyBossInstructionsProtectsOverridesAndChecksPermissions()
    {
        const string prose = "This is the project and we should write the reports for the user with the information that you have from your work and our instructions";
        Assert.Equal("undetermined", Ok("operator", "project", "language").GetProperty("language").GetString());
        File.WriteAllText(Path.Combine(MewMew, "instruction.md"), prose);
        New(); // Registered by the operator, not the boss: not a sample.
        Assert.Equal("undetermined", Ok("operator", "project", "language", "--detect").GetProperty("language").GetString());
        Ok("boss", "register", "--title", "Boss instruction", "--instruction", "instruction.md");
        // Capturing identical bytes retains their original operator provenance. A fresh boss ref is explicit authorship.
        File.WriteAllText(Path.Combine(MewMew, "boss.md"), prose);
        Ok("boss", "register", "--title", "Boss instruction", "--instruction", "boss.md");
        var detected = Ok("operator", "project", "language", "--detect");
        Assert.Equal("en", detected.GetProperty("language").GetString());
        Assert.Equal("detected", detected.GetProperty("source").GetString());
        Assert.True(detected.GetProperty("confidence").GetDouble() > .6);
        Assert.NotEqual(JsonValueKind.Null, detected.GetProperty("detected_at").ValueKind);
        var manual = Ok("worker", "project", "language", "ja");
        Assert.Equal("override", manual.GetProperty("source").GetString());
        Assert.Equal("ja", Ok("boss", "project", "language", "--detect").GetProperty("language").GetString());
        Assert.Equal("en", Ok("worker", "project", "language", "--clear-override").GetProperty("language").GetString());
        foreach (var actor in new[] { "unknown", "disabled", "system:zipdekure" }) Fails(actor, "project", "language", "ja");
        Fails("operator", "project", "language", "invalid");
        Fails("operator", "project", "language", "en", "--detect");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ja")]
    public void LanguageInstructionIsAppendedToActualWorkerPromptOnlyWhenDetermined(string? language)
    {
        if (language is not null) Ok("operator", "project", "language", language);
        var id = New();
        var capture = Path.Combine(root, "language-prompt.txt");
        var wrapper = Path.Combine(root, "language-capture.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        File.WriteAllText(wrapper, $"#!/bin/sh\nprevious=\nfor arg do\n  if [ \"$previous\" = --prompt ]; then printf '%s' \"$arg\" > '{capture}'; fi\n  previous=$arg\ndone\nexec '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Ok("worker", "spawn", id, "--fake-script", wrapper, "--prompt", "original prompt");
        var actual = File.ReadAllText(capture);
        // The staging area rides in its own section at the end of the prompt.
        var tail = StagingTail(id);
        const string head = "instruction.md\n\n# Operator instruction\noriginal prompt";
        Assert.StartsWith(head, actual);
        Assert.EndsWith(tail, actual);
        if (language is null) Assert.Equal(head + tail, actual);
        else
        {
            Assert.StartsWith(head + "\n\n# User-facing language\n", actual);
            Assert.Contains("User-facing language: ja (set manually).", actual);
            Assert.Contains("Write user-facing texts, including report summaries and progress notes, in ja.", actual);
        }
    }

    public void Dispose()
    {
        Directory.Delete(root, true);
        File.Delete(OutboxPath);
        File.Delete(ManualSnapshotPath);
    }
}
