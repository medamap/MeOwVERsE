using System.Text.Json;
using System.Diagnostics;
using System.Reflection;
using MeOwVERsE.Cli;
using MeOwVERsE.Cli.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class SnapshotCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "snapshot-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "datastore", "project.db");
    private string Mew => Path.Combine(root, "MewMew");
    private string Out => Path.Combine(root, "viewer.json");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();
    private readonly ServiceProvider provider;
    private readonly DateTimeOffset at = DateTimeOffset.Parse("2026-11-20T00:00:00Z");
    public SnapshotCliTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Db)!); Directory.CreateDirectory(Mew);
        var services = new ServiceCollection(); services.AddTicketingSqlite(Connection, "SBX-").AddRegistrySqlite(Connection);
        provider = services.BuildServiceProvider();
        provider.GetRequiredService<RegistryService>().RegisterActor(new(new("boss"), "Boss", ActorKind.Human, at, state: ActorState.Active, isBoss: true));
    }
    private void Sql(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open(); using var command = connection.CreateCommand();
        command.CommandText = sql; command.ExecuteNonQuery();
    }
    private JsonElement Call(params string[] args)
    {
        using var output = new StringWriter(); using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--mew-mew", Mew, "--json", "snapshot", "--out", Out, .. args], output, error);
        Assert.True(code == 0, output.ToString() + error);
        Assert.Equal("", error.ToString());
        return JsonSerializer.Deserialize<JsonElement>(output.ToString());
    }
    private JsonElement Read() => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Out));
    private Ticket Register(string title, string? instruction = null, string? milestone = "DM1")
    {
        var ticket = provider.GetRequiredService<TicketingService>().RegisterTicket(title, new("boss"), instructionRef: instruction, assignee: new ActorId("boss")).Value!;
        if (milestone is not null) Sql($"UPDATE tickets SET milestone_id='{milestone}' WHERE ticket_id='{ticket.Id}'");
        return ticket;
    }
    private void Event(TicketEventKind kind, GuidanceEvidence? guidance = null) =>
        provider.GetRequiredService<ITicketEventStore>().Append(new(Guid.NewGuid(), at, new("boss"), default, kind, Guidance: guidance));

    [Fact]
    public void ProjectsTicketsHistoryAndDiagnosticsAreProjectedWithoutChangingProjectFiles()
    {
        var store = provider.GetRequiredService<IGuidanceStore>();
        store.SaveMilestone(new("DM1", "Active", root, "milestone/DM1", "active", at, ProgressNote: "Seven done", ProgressNoteAt: at, ProgressNoteBy: "boss"));
        store.SaveMilestone(new("DM2", "Closed", root, "milestone/DM2", "closed", at, at));
        File.WriteAllText(Path.Combine(Mew, "instruction.md"), "\n\n  First non-empty line\n\n" + new string('猫', 250));
        File.WriteAllText(Path.Combine(Mew, "project-plan.md"), "Project prompt");
        foreach (var status in Enum.GetValues<TicketStatus>())
        {
            var ticket = Register(status.ToString(), status == TicketStatus.Accepted ? "instruction.md" : "missing.md", status == TicketStatus.New ? null : "DM1");
            Sql($"UPDATE tickets SET status='{status.ToWireName()}' WHERE ticket_id='{ticket.Id}'");
        }
        Sql("""
            INSERT INTO ticket_relations VALUES('SBX-0001','SBX-0002','blocks'),('SBX-0001','SBX-0006','blocks'),
                ('SBX-0001','SBX-0007','blocks'),('SBX-0001','SBX-0011','blocks'),('SBX-0001','SBX-0003','requires_info'),('SBX-0001','SBX-0004','relates');
            INSERT INTO verdicts VALUES('reject1','SBX-0006','final_audit','reject',NULL,'retry',NULL,'boss','model','session','2026-11-18',NULL,'','hash1');
            INSERT INTO verdicts VALUES('reject2','SBX-0006','final_audit','reject',NULL,'retry',NULL,'boss','model','session','2026-11-19',NULL,'hash1','hash2');
            INSERT INTO verdicts VALUES('accept','SBX-0006','final_audit','accept',NULL,'done',NULL,'boss','model','session','2026-11-17',NULL,'hash2','hash3');
            INSERT INTO external_sessions(external_session_pk,ticket_id,owner_actor_id,cli_kind,external_session_id,first_observed_at,recorded_at)
                VALUES('body','SBX-0006','boss','codex','external','2026-11-19','2026-11-19'),
                    ('older-body','SBX-0006','boss','gemini','older-external','2026-11-18','2026-11-18');
            INSERT INTO session_attempts(attempt_id,external_session_pk,attempt_no,ticket_id,worker_actor_id,cli_kind,model,started_at,ended_at,capture_provenance,operation,outcome,recorded_order)
                VALUES('attempt1','older-body',1,'SBX-0006','boss','gemini','model','2026-11-19','2026-11-19','test','spawn','failed',1),
                ('attempt2','body',1,'SBX-0006','boss','codex','model','2026-11-20','2026-11-20','test','resume','succeeded',2);
            """);
        var events = provider.GetRequiredService<ITicketEventStore>();
        var presented = new TicketEvent(Guid.NewGuid(), at, new("boss"), default, TicketEventKind.WizardPresented, Guidance: new(JunctureId: "init", MilestoneId: "DM1"));
        events.Append(presented);
        Event(TicketEventKind.WizardCompleted, new(PresentationId: presented.EventId));
        Event(TicketEventKind.WizardPresented, new(JunctureId: "still-pending"));
        Event(TicketEventKind.MilestoneProgressNoteUpdated, new(MilestoneId: "DM1"));
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(p => p, p => (Bytes: File.ReadAllBytes(p), Mtime: File.GetLastWriteTimeUtc(p)));
        Assert.Equal("written", Call().GetProperty("result").GetString());
        foreach (var (path, before) in files) { Assert.Equal(before.Bytes, File.ReadAllBytes(path)); Assert.Equal(before.Mtime, File.GetLastWriteTimeUtc(path)); }
        Assert.Equal(files.Keys.Append(Out).Order(), Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order());
        var snapshot = Read(); Assert.Equal(2, snapshot.GetProperty("format").GetInt32());
        Assert.Equal(TimeSpan.Zero, snapshot.GetProperty("generated_at").GetDateTimeOffset().Offset);
        var project = snapshot.GetProperty("project"); Assert.Equal(JsonValueKind.Null, project.GetProperty("id").ValueKind);
        Assert.Equal(new DirectoryInfo(root).Name, project.GetProperty("name").GetString());
        Assert.Equal("SBX-", project.GetProperty("ticket_prefix").GetString()); Assert.Equal("Project prompt", project.GetProperty("summary").GetString());
        Assert.Equal(24, project.GetProperty("db_schema_version").GetInt32());
        var milestones = snapshot.GetProperty("milestones"); Assert.Equal(2, milestones.GetArrayLength());
        Assert.Equal("Seven done", milestones[0].GetProperty("progress_note").GetString());
        Assert.Equal(at, milestones[0].GetProperty("progress_note_at").GetDateTimeOffset()); Assert.Equal("boss", milestones[0].GetProperty("progress_note_by").GetString());
        Assert.Equal(10, milestones[0].GetProperty("ticket_counts").GetProperty("total").GetInt32());
        Assert.Equal(1, milestones[0].GetProperty("ticket_counts").GetProperty("completed").GetInt32());
        Assert.Equal(1, milestones[0].GetProperty("ticket_counts").GetProperty("failed").GetInt32());
        Assert.Equal(1, milestones[0].GetProperty("ticket_counts").GetProperty("cancelled").GetInt32());
        Assert.Equal("closed", milestones[1].GetProperty("state").GetString()); Assert.Equal(at, milestones[1].GetProperty("closed_at").GetDateTimeOffset());
        Assert.All(milestones[1].GetProperty("ticket_counts").EnumerateObject(), count => Assert.Equal(0, count.Value.GetInt32()));
        var tickets = snapshot.GetProperty("tickets"); Assert.Equal(11, tickets.GetArrayLength());
        foreach (var ticket in tickets.EnumerateArray())
        {
            var state = ticket.GetProperty("status").GetString();
            Assert.Equal(state == "accepted", ticket.GetProperty("is_completed").GetBoolean());
            Assert.Equal(state == "failed", ticket.GetProperty("is_failed").GetBoolean());
            Assert.Equal(state == "cancelled", ticket.GetProperty("is_cancelled").GetBoolean());
            Assert.Equal(JsonValueKind.Null, ticket.GetProperty("cancel_reason").ValueKind);
            Assert.Equal("boss", ticket.GetProperty("assignee").GetString()); Assert.Equal("implement", ticket.GetProperty("kind").GetString());
            Assert.True(ticket.GetProperty("updated_at").GetDateTimeOffset() >= ticket.GetProperty("created_at").GetDateTimeOffset());
        }
        Assert.Equal(JsonValueKind.Null, tickets[0].GetProperty("milestone").ValueKind);
        Assert.Equal("New", tickets[0].GetProperty("summary").GetString());
        Assert.Equal(new[] { "SBX-0002", "SBX-0007" }, tickets[0].GetProperty("blocked_by_open").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(4, tickets[0].GetProperty("blocks").GetArrayLength());
        Assert.Equal("SBX-0003", tickets[0].GetProperty("requires_info")[0].GetString()); Assert.Equal("SBX-0004", tickets[0].GetProperty("relates")[0].GetString());
        Assert.Equal(JsonValueKind.Null, tickets[0].GetProperty("last_operator").ValueKind); Assert.Equal(JsonValueKind.Null, tickets[0].GetProperty("last_verdict").ValueKind);
        Assert.Equal(200, tickets[5].GetProperty("summary").GetString()!.Length); Assert.StartsWith("First non-empty line 猫", tickets[5].GetProperty("summary").GetString());
        Assert.Equal(2, tickets[5].GetProperty("reject_count").GetInt32()); Assert.Equal("codex", tickets[5].GetProperty("last_operator").GetString()); Assert.Equal("accept", tickets[5].GetProperty("last_verdict").GetString());
        Assert.Equal(1, snapshot.GetProperty("pending_presentations").GetInt32());
        var recent = snapshot.GetProperty("recent_events"); Assert.Equal("MilestoneProgressNoteUpdated", recent[0].GetProperty("kind").GetString());
        Assert.Equal("DM1", recent[0].GetProperty("milestone").GetString()); Assert.Equal(JsonValueKind.Null, recent[0].GetProperty("ticket").ValueKind);
        Assert.Equal(snapshot.GetProperty("watermark").GetProperty("max_event_sequence").GetInt64(), recent[0].GetProperty("sequence").GetInt64());
        Assert.True(snapshot.GetProperty("doctor").GetProperty("errors").GetInt32() > 0); Assert.True(snapshot.GetProperty("doctor").GetProperty("warnings").GetInt32() > 0);
        Assert.True(snapshot.GetProperty("doctor").GetProperty("checked_at").TryGetDateTimeOffset(out _));
    }

    [Theory]
    [InlineData("R")]
    [InlineData("  登録ミス\nReplaced by SBX-0002.  ")]
    public void CancellationReasonComesFromCancelCommandAndPreservesRecordedText(string reason)
    {
        var ticket = Register("Registration mistake");
        ActivatorUtilities.CreateInstance<TicketCommandService>(provider).Cancel(ticket.Id, new("boss"), reason);
        // The cancellation must remain available beyond the recent-events window.
        for (var i = 0; i < 55; i++) Event(TicketEventKind.ProjectStarted);
        var bytes = File.ReadAllBytes(Db); var mtime = File.GetLastWriteTimeUtc(Db);
        Call();
        var cancelled = Assert.Single(Read().GetProperty("tickets").EnumerateArray());
        Assert.Equal(reason, cancelled.GetProperty("cancel_reason").GetString());
        Assert.Equal(JsonValueKind.Null, cancelled.GetProperty("instruction").ValueKind);
        Assert.Equal("new -> cancelled: " + reason, cancelled.GetProperty("timeline")[1].GetProperty("summary").GetString());
        Assert.Equal(bytes, File.ReadAllBytes(Db)); Assert.Equal(mtime, File.GetLastWriteTimeUtc(Db));
        var snapshotBytes = File.ReadAllBytes(Out);
        Assert.Equal("unchanged", Call().GetProperty("result").GetString());
        Assert.Equal(snapshotBytes, File.ReadAllBytes(Out));
    }

    [Theory]
    [InlineData(TicketEventKind.StatusChanged, "R", TicketStatus.Cancelled)]
    [InlineData(TicketEventKind.StatusChanged, null, TicketStatus.Cancelled)]
    [InlineData(TicketEventKind.ForceApplied, "Forced cancellation", TicketStatus.Cancelled)]
    [InlineData(TicketEventKind.StatusChanged, "R", TicketStatus.Ready)]
    public void CancellationReasonUsesLatestCancellationOnlyForCancelledTickets(TicketEventKind kind, string? reason, TicketStatus status)
    {
        var ticket = Register("Cancellation history");
        var events = provider.GetRequiredService<ITicketEventStore>();
        events.Append(new(Guid.NewGuid(), at.AddDays(1), new("boss"), ticket.Id, TicketEventKind.StatusChanged,
            TicketStatus.New, TicketStatus.Cancelled, "Older reason"));
        // Recorded order, rather than occurred_at, determines the latest event.
        events.Append(new(Guid.NewGuid(), at, new("boss"), ticket.Id, kind,
            TicketStatus.Ready, TicketStatus.Cancelled, reason));
        events.Append(new(Guid.NewGuid(), at, new("boss"), ticket.Id, TicketEventKind.StatusChanged,
            TicketStatus.New, TicketStatus.Ready, "Unrelated transition"));
        events.Append(new(Guid.NewGuid(), at, new("boss"), ticket.Id, TicketEventKind.MemoryAppended,
            To: TicketStatus.Cancelled, Reason: "Not a state change"));
        Sql($"UPDATE tickets SET status='{status.ToWireName()}' WHERE ticket_id='{ticket.Id}'");
        Call();
        Assert.Equal(status == TicketStatus.Cancelled ? reason : null,
            Assert.Single(Read().GetProperty("tickets").EnumerateArray()).GetProperty("cancel_reason").GetString());
    }

    [Fact]
    public void SmartDiffFullAndRecentEventLimit()
    {
        Assert.Equal(0, Call().GetProperty("watermark").GetInt64());
        var bytes = File.ReadAllBytes(Out); var mtime = File.GetLastWriteTimeUtc(Out);
        Assert.Equal("unchanged", Call().GetProperty("result").GetString()); Assert.Equal(bytes, File.ReadAllBytes(Out)); Assert.Equal(mtime, File.GetLastWriteTimeUtc(Out));
        Assert.Equal("written", Call("--full").GetProperty("result").GetString()); Assert.NotEqual(bytes, File.ReadAllBytes(Out));
        for (var i = 0; i < 55; i++) Event(TicketEventKind.ProjectStarted);
        Assert.Equal(55, Call().GetProperty("watermark").GetInt64());
        var recent = Read().GetProperty("recent_events"); Assert.Equal(50, recent.GetArrayLength());
        Assert.Equal(Enumerable.Range(6, 50).Reverse().Select(i => (long)i), recent.EnumerateArray().Select(e => e.GetProperty("sequence").GetInt64()));
        File.WriteAllText(Out, "invalid JSON"); Assert.Equal("written", Call().GetProperty("result").GetString());
    }

    [Fact]
    public void TicketParticipantSlotsAreExportedAndAbsentSlotsStayNull()
    {
        var participants = provider.GetRequiredService<IParticipantRepository>();
        participants.Register(new(new("alpha"), "Alpha", ParticipantKind.Human, at));
        participants.Register(new(new("beta"), "Beta", ParticipantKind.Persona, at));
        var assigned = Register("Assigned");
        var plain = Register("Plain");
        Sql($"UPDATE tickets SET implementer_participant_id='alpha',auditor_participant_id='beta' WHERE ticket_id='{assigned.Id}'");

        Call();
        var tickets = Read().GetProperty("tickets");
        var exported = tickets.EnumerateArray().Single(t => t.GetProperty("id").GetString() == assigned.Id.Value);
        Assert.Equal("alpha", exported.GetProperty("implementer_participant_id").GetString());
        Assert.Equal("beta", exported.GetProperty("auditor_participant_id").GetString());
        var unassigned = tickets.EnumerateArray().Single(t => t.GetProperty("id").GetString() == plain.Id.Value);
        Assert.Equal(JsonValueKind.Null, unassigned.GetProperty("implementer_participant_id").ValueKind);
        Assert.Equal(JsonValueKind.Null, unassigned.GetProperty("auditor_participant_id").ValueKind);
        // The pre-existing fields keep their names, types and meaning.
        Assert.Equal("Assigned", exported.GetProperty("title").GetString());
        Assert.Equal("boss", exported.GetProperty("assignee").GetString());
        Assert.Equal("implement", exported.GetProperty("kind").GetString());
        Assert.Equal(2, Read().GetProperty("format").GetInt32());
    }

    [Fact]
    public void DoctorExceptionsAreContainedAtExporterCompositionBoundary()
    {
        new SnapshotExporter(Connection, root, Mew, diagnose: () => throw new IOException("diagnostic failure")).Export(Out);
        Assert.Equal(JsonValueKind.Null, Read().GetProperty("doctor").ValueKind); Assert.Equal("diagnostic failure", Read().GetProperty("doctor_error").GetString());
    }

    [Fact]
    public void InvalidOutputOrMissingDatabaseDoesNotCreateOrMutateProjectData()
    {
        Assert.Throws<ArgumentException>(() => new SnapshotExporter(Connection, root, Mew).Export(Db));
        Assert.Throws<ArgumentException>(() => new SnapshotExporter(Connection, root, Mew).Export(Path.Combine(Mew, "snapshot.json")));
        using var output = new StringWriter(); using var error = new StringWriter();
        Assert.NotEqual(0, Program.Run(["--db", Db, "snapshot"], output, error));
        var missing = Path.Combine(root, "absent.db");
        Assert.NotEqual(0, Program.Run(["--db", missing, "snapshot", "--out", Out], output, error)); Assert.False(File.Exists(missing));
        Assert.False(File.Exists(Out));
        var alias = Path.Combine(root, "mew-alias"); Directory.CreateSymbolicLink(alias, Mew);
        Assert.Throws<ArgumentException>(() => new SnapshotExporter(Connection, root, Mew).Export(Path.Combine(alias, "snapshot.json")));
    }
    [Fact]
    public void RegistryRoutingIsReadOnlyAndExplicitDbTakesPrecedence()
    {
        var registryPath = Path.Combine(root, "registry.db");
        var registryConnection = new SqliteConnectionStringBuilder { DataSource = registryPath, Pooling = false }.ToString();
        using (var database = new SqliteTicketingDatabase(registryConnection))
        {
            var store = new SqliteProjectStore(database);
            var plan = new ProjectPlan("Named project", root, "remote", "github", "framework", "main", "Plan prompt", new(), TicketPrefix: "REG-");
            store.Save(new("project-1", plan, ProjectInitStep.Complete, at));
            store.Register(new("project-1", "Named project", root, "remote", "github", new(), Db, at));
            store.Select("project-1");
        }
        var registryBytes = File.ReadAllBytes(registryPath); var registryTime = File.GetLastWriteTimeUtc(registryPath);
        var dbBytes = File.ReadAllBytes(Db); var dbTime = File.GetLastWriteTimeUtc(Db);
        using var output = new StringWriter(); using var error = new StringWriter();
        Assert.Equal(0, Program.Run(["--registry-db", registryPath, "--project", "project-1", "snapshot", "--out", Out], output, error));
        Assert.Equal("", error.ToString());
        var project = Read().GetProperty("project");
        Assert.Equal("project-1", project.GetProperty("id").GetString()); Assert.Equal("Named project", project.GetProperty("name").GetString());
        Assert.Equal("Plan prompt", project.GetProperty("summary").GetString()); Assert.Equal("REG-", project.GetProperty("ticket_prefix").GetString());
        Assert.Equal(registryBytes, File.ReadAllBytes(registryPath)); Assert.Equal(registryTime, File.GetLastWriteTimeUtc(registryPath));
        Assert.Equal(dbBytes, File.ReadAllBytes(Db)); Assert.Equal(dbTime, File.GetLastWriteTimeUtc(Db));
        var absentRegistry = Path.Combine(root, "absent-registry.db");
        Assert.Equal(0, Program.Run(["--registry-db", absentRegistry, "--db", Db, "--workspace", root, "snapshot", "--out", Out, "--full"], output, error));
        Assert.False(File.Exists(absentRegistry)); Assert.Equal(JsonValueKind.Null, Read().GetProperty("project").GetProperty("id").ValueKind);
    }

    [Fact]
    public async Task DiscoveryFromNestedDirectoryUsesProjectPathsWithoutActor()
    {
        var discoveredDb = Path.Combine(root, ".mewmew", "project.db"); Directory.CreateDirectory(Path.GetDirectoryName(discoveredDb)!);
        File.Copy(Db, discoveredDb);
        File.WriteAllText(Path.Combine(Mew, "project-plan.md"), "Discovered prompt");
        var nested = Path.Combine(root, "src", "deep"); Directory.CreateDirectory(nested);
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = nested, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var arg in new[] { "kk", "snapshot", "--out", Out }) start.ArgumentList.Add(arg);
        foreach (var name in new[] { "MEOWVERSE_DB", "MEOWVERSE_REGISTRY_DB", "MEOWVERSE_WORKSPACE", "MEOWVERSE_MEW_MEW" }) start.Environment.Remove(name);
        start.Environment["HOME"] = Path.Combine(root, "home");
        var bytes = File.ReadAllBytes(discoveredDb); var mtime = File.GetLastWriteTimeUtc(discoveredDb);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(0, process.ExitCode); Assert.Equal("", await stderr);
        Assert.Equal("written", JsonSerializer.Deserialize<JsonElement>(await stdout).GetProperty("result").GetString());
        Assert.Equal("Discovered prompt", Read().GetProperty("project").GetProperty("summary").GetString());
        Assert.Equal(bytes, File.ReadAllBytes(discoveredDb)); Assert.Equal(mtime, File.GetLastWriteTimeUtc(discoveredDb));
    }

    [Fact]
    public void ExistingSchemaVersionIsNotMigratedAndMalformedWatermarkIsReplaced()
    {
        Sql("UPDATE meta SET value='19' WHERE key='schema_version'");
        var bytes = File.ReadAllBytes(Db); var mtime = File.GetLastWriteTimeUtc(Db);
        File.WriteAllText(Out, """{"watermark":{"max_event_sequence":"invalid"}}""");
        Assert.Equal("written", Call().GetProperty("result").GetString());
        Assert.Equal(19, Read().GetProperty("project").GetProperty("db_schema_version").GetInt32());
        Assert.Equal(bytes, File.ReadAllBytes(Db)); Assert.Equal(mtime, File.GetLastWriteTimeUtc(Db));
    }

    [Theory]
    [InlineData("R")]
    [InlineData(null)]
    public void GenuineV19SchemaExportsNullProgressNotesWithoutChangingDatabase(string? reason)
    {
        var historicalDirectory = Path.Combine(root, "historical-datastore"); Directory.CreateDirectory(historicalDirectory);
        var historicalDb = Path.Combine(historicalDirectory, "project.db");
        var historicalConnection = new SqliteConnectionStringBuilder { DataSource = historicalDb, Pooling = false }.ToString();
        // Replay only the historical migrations, as in GuidanceTests' v19 migration fixture.
        // Never open this fixture through a migrating service registration.
        using (var connection = new SqliteConnection(historicalConnection))
        {
            connection.Open(); using var command = connection.CreateCommand();
            var migrations = (string[])typeof(SqliteTicketingDatabase).GetField("Migrations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            command.CommandText = "CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL);" + string.Join("\n", migrations.Take(19)) + """
                INSERT INTO meta VALUES('schema_version','19');
                INSERT INTO dev_milestones VALUES('DM1','Historical milestone','/synthetic','milestone/DM1','active','2026-11-20T00:00:00Z',NULL);
                INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at,milestone_id) VALUES
                    ('OLD-0001','Accepted work','implement','accepted','2026-11-20T00:00:00Z','2026-11-20T00:00:00Z','DM1'),
                    ('OLD-0002','Failed work','implement','failed','2026-11-20T00:00:00Z','2026-11-20T00:00:00Z','DM1'),
                    ('OLD-0003','Cancelled work','implement','cancelled','2026-11-20T00:00:00Z','2026-11-20T00:00:00Z','DM1'),
                    ('OLD-0004','Open work','implement','ready','2026-11-20T00:00:00Z','2026-11-20T00:00:00Z','DM1');
                """;
            command.ExecuteNonQuery();
            command.CommandText = """
                INSERT INTO events(event_id,occurred_at,actor_id,ticket_id,event_kind,payload_json,is_manual,is_force)
                VALUES('76bda1a7-0d15-44c9-9f86-03357e36c84e','2026-11-20T00:00:00Z','boss','OLD-0003','status_changed',$payload,1,0)
                """;
            // A historical event may omit Reason entirely.
            command.Parameters.AddWithValue("$payload", reason is null
                ? JsonSerializer.Serialize(new { From = TicketStatus.New, To = TicketStatus.Cancelled })
                : JsonSerializer.Serialize(new { From = TicketStatus.New, To = TicketStatus.Cancelled, Reason = reason }));
            command.ExecuteNonQuery();
            command.CommandText = "PRAGMA table_info(dev_milestones)";
            using var reader = command.ExecuteReader(); var columns = new List<string>();
            while (reader.Read()) columns.Add(reader.GetString(1));
            Assert.DoesNotContain("progress_note", columns);
            Assert.DoesNotContain("progress_note_at", columns);
            Assert.DoesNotContain("progress_note_by", columns);
        }
        var bytes = File.ReadAllBytes(historicalDb); var mtime = File.GetLastWriteTimeUtc(historicalDb);
        using var output = new StringWriter(); using var error = new StringWriter();
        var code = Program.Run(["--db", historicalDb, "--workspace", root, "--mew-mew", Mew, "snapshot", "--out", Out], output, error);
        Assert.True(code == 0, output.ToString() + error); Assert.Equal("", error.ToString());
        var result = JsonSerializer.Deserialize<JsonElement>(output.ToString());
        Assert.Equal("written", result.GetProperty("result").GetString());
        Assert.Equal(4, result.GetProperty("tickets").GetInt32()); Assert.Equal(1, result.GetProperty("milestones").GetInt32());
        var snapshot = Read(); Assert.Equal(2, snapshot.GetProperty("format").GetInt32()); Assert.Equal(19, snapshot.GetProperty("project").GetProperty("db_schema_version").GetInt32());
        var milestone = Assert.Single(snapshot.GetProperty("milestones").EnumerateArray());
        Assert.Equal("DM1", milestone.GetProperty("id").GetString());
        Assert.Empty(milestone.GetProperty("timeline").EnumerateArray());
        Assert.Empty(snapshot.GetProperty("tickets")[0].GetProperty("timeline").EnumerateArray());
        Assert.Single(snapshot.GetProperty("tickets")[2].GetProperty("timeline").EnumerateArray());
        Assert.All(snapshot.GetProperty("tickets").EnumerateArray(), ticket => Assert.Equal(JsonValueKind.Null, ticket.GetProperty("instruction").ValueKind));
        Assert.Equal("Historical milestone", milestone.GetProperty("name").GetString());
        Assert.Equal("active", milestone.GetProperty("state").GetString());
        foreach (var field in new[] { "progress_note", "progress_note_at", "progress_note_by" })
            Assert.Equal(JsonValueKind.Null, milestone.GetProperty(field).ValueKind);
        Assert.All(snapshot.GetProperty("tickets").EnumerateArray(), ticket =>
            Assert.Equal(JsonValueKind.Null, ticket.GetProperty("latest_progress").ValueKind));
        var counts = milestone.GetProperty("ticket_counts");
        Assert.Equal(4, counts.GetProperty("total").GetInt32()); Assert.Equal(1, counts.GetProperty("completed").GetInt32());
        Assert.Equal(1, counts.GetProperty("cancelled").GetInt32()); Assert.Equal(1, counts.GetProperty("failed").GetInt32());
        Assert.Equal(4, snapshot.GetProperty("tickets").GetArrayLength());
        foreach (var ticket in snapshot.GetProperty("tickets").EnumerateArray())
            Assert.Equal(ticket.GetProperty("status").GetString() == "cancelled" ? reason : null,
                ticket.GetProperty("cancel_reason").GetString());
        Assert.Equal(JsonValueKind.Object, snapshot.GetProperty("doctor").ValueKind);
        Assert.Equal(bytes, File.ReadAllBytes(historicalDb)); Assert.Equal(mtime, File.GetLastWriteTimeUtc(historicalDb));
    }

    [Fact]
    public void LatestProgressUsesRecordedOrderAcrossAllEventsAndAbsentProgressIsNull()
    {
        var ticket = Register("Progress"); Register("No progress");
        var events = provider.GetRequiredService<ITicketEventStore>();
        events.Append(new(Guid.NewGuid(), at.AddDays(1), new("boss"), ticket.Id, TicketEventKind.ProgressReported, Progress: new(80, "older")));
        events.Append(new(Guid.NewGuid(), at, new("worker"), ticket.Id, TicketEventKind.ProgressReported, Progress: new(42, "[42%] building")));
        for (var i = 0; i < 55; i++) Event(TicketEventKind.ProjectStarted);
        Call();
        var snapshot = Read(); Assert.Equal(2, snapshot.GetProperty("format").GetInt32());
        var progress = snapshot.GetProperty("tickets")[0].GetProperty("latest_progress");
        Assert.Equal(42, progress.GetProperty("percent").GetInt32()); Assert.Equal("[42%] building", progress.GetProperty("note").GetString());
        Assert.Equal(at, progress.GetProperty("at").GetDateTimeOffset()); Assert.Equal("worker", progress.GetProperty("by").GetString());
        Assert.Equal(JsonValueKind.Null, snapshot.GetProperty("tickets")[1].GetProperty("latest_progress").ValueKind);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("invalid JSON")]
    [InlineData("{\"Progress\":null}")]
    [InlineData("{\"Progress\":{\"Percent\":42}}")]
    [InlineData("{\"Progress\":{\"Percent\":\"42\",\"Note\":\"working\"}}")]
    [InlineData("{\"Progress\":{\"Percent\":2147483648,\"Note\":\"working\"}}")]
    public void MalformedProgressPayloadIsTolerated(string payload)
    {
        var ticket = Register("Malformed progress");
        provider.GetRequiredService<ITicketEventStore>().Append(new(Guid.NewGuid(), at, new("boss"), ticket.Id,
            TicketEventKind.ProgressReported, Progress: new(42, "working")));
        using (var connection = new SqliteConnection(Connection))
        {
            connection.Open(); using var command = connection.CreateCommand();
            command.CommandText = "UPDATE events SET payload_json=$payload WHERE event_kind='progress_reported'";
            command.Parameters.AddWithValue("$payload", payload); command.ExecuteNonQuery();
        }
        Call();
        Assert.Equal(JsonValueKind.Null, Read().GetProperty("tickets")[0].GetProperty("latest_progress").ValueKind);
    }

    [Fact]
    public void InstructionUsesCurrentTicketReferenceAndLiveTextRatherThanHistoricalCapture()
    {
        File.WriteAllText(Path.Combine(Mew, "old.md"), "superseded instruction");
        var ticket = Register("Current instruction", "old.md");
        var documents = provider.GetRequiredService<DocumentVersionStore>();
        documents.Capture("old.md", Mew, new("boss"), "instruction");
        File.WriteAllText(Path.Combine(Mew, "current.md"), "old capture of current ref");
        documents.Capture("current.md", Mew, new("boss"), "instruction");
        var current = "\nCurrent instruction\r\n```csharp\n" + new string('猫', 5000) + "\n```\n";
        File.WriteAllText(Path.Combine(Mew, "current.md"), current);
        Sql($"UPDATE tickets SET instruction_ref='current.md' WHERE ticket_id='{ticket.Id}'");
        Call();
        var exported = Read().GetProperty("tickets")[0];
        Assert.Equal(current, exported.GetProperty("instruction").GetString());
        Assert.False(exported.GetProperty("instruction_truncated").GetBoolean());
    }

    [Theory]
    [InlineData(1_048_575, false)]
    [InlineData(1_048_576, false)]
    [InlineData(1_048_577, true)]
    public void InstructionSanityCapIsExplicitAndOnlyMarksActualTruncation(int length, bool truncated)
    {
        File.WriteAllText(Path.Combine(Mew, "large.md"), new string('猫', length));
        Register("Large", "large.md");
        Call();
        var ticket = Read().GetProperty("tickets")[0];
        Assert.Equal(Math.Min(length, 1_048_576), ticket.GetProperty("instruction").GetString()!.Length);
        Assert.Equal(truncated, ticket.GetProperty("instruction_truncated").GetBoolean());
    }

    [Fact]
    public async Task ApprovedInstructionMatchesPromptAndIgnoresPendingAndSupersededProposals()
    {
        var services = new ServiceCollection(); services.AddConsultSqlite(Connection, root, Mew);
        using var consultProvider = services.BuildServiceProvider();
        consultProvider.GetRequiredService<RegistryService>().RegisterActor(new(new("top"), "Top", ActorKind.Manual, at,
            skillTags: [ConsultService.TopLevelTag], state: ActorState.Active));
        var ticket = Register("Proposal instruction");
        var consult = consultProvider.GetRequiredService<ConsultService>();
        var issuance = consultProvider.GetRequiredService<InstructionProposalService>();
        var first = consult.ProposeInstruction(new("top"), ticket.Id, "superseded draft");
        issuance.Resolve(new("boss"), first.ProposalId, true);
        var current = consult.ProposeInstruction(new("top"), ticket.Id, "canonical approved draft");
        var approved = issuance.Resolve(new("boss"), current.ProposalId, true);
        consult.ProposeInstruction(new("top"), ticket.Id, "pending draft must not be selected");
        var text = File.ReadAllText(DocumentSnapshotStore.FilePath(Mew, approved.InstructionRef!));
        var prompt = await issuance.GeneratePromptAsync(new("boss"), ticket.Id);
        Assert.Contains(text, prompt.Text);
        Call();
        var exported = Read().GetProperty("tickets")[0];
        Assert.Equal(text, exported.GetProperty("instruction").GetString());
        Assert.Contains("proposal_id:", exported.GetProperty("instruction").GetString());
        Assert.DoesNotContain("superseded", exported.GetProperty("instruction").GetString());
        Assert.DoesNotContain("pending draft", exported.GetProperty("instruction").GetString());
        Assert.Equal(2, exported.GetProperty("timeline").EnumerateArray().Count(e => e.GetProperty("kind").GetString() == "instruction_registered"));
    }

    [Fact]
    public void UnchangedFormatOneSnapshotAndInstructionOnlyEditsStillRequireFull()
    {
        File.WriteAllText(Path.Combine(Mew, "instruction.md"), "Original instruction");
        Register("Watermark", "instruction.md");
        Call();
        var original = Read().GetRawText().Replace("\"format\": 2", "\"format\": 1");
        File.WriteAllText(Out, original);
        File.WriteAllText(Path.Combine(Mew, "instruction.md"), "Edited instruction");
        Assert.Equal("unchanged", Call().GetProperty("result").GetString());
        Assert.Equal(original, File.ReadAllText(Out));
        Assert.Equal("written", Call("--full").GetProperty("result").GetString());
        Assert.Equal(2, Read().GetProperty("format").GetInt32());
        Assert.Equal("Edited instruction", Read().GetProperty("tickets")[0].GetProperty("instruction").GetString());
    }

    [Fact]
    public void MilestoneTimelinePreservesAllNotesAndRecordedOrderBeyondRecentWindow()
    {
        var guidance = provider.GetRequiredService<GuidanceService>();
        guidance.DefineStrategy(new(), new("boss"));
        guidance.Create("DM1", "Timeline", root, new("boss"));
        guidance.UpdateProgressNote("DM1", "First note", new("boss"));
        guidance.UpdateProgressNote("DM1", "Second note 猫", new("boss"));
        guidance.Close("DM1", new("boss"));
        for (var i = 0; i < 55; i++) Event(TicketEventKind.ProjectStarted);
        Call();
        var timeline = Read().GetProperty("milestones")[0].GetProperty("timeline").EnumerateArray().ToArray();
        Assert.Equal(new[] { "milestone_started", "milestone_progress_note_updated", "milestone_progress_note_updated", "milestone_closed" }, timeline.Select(e => e.GetProperty("kind").GetString()));
        Assert.Equal("First note", timeline[1].GetProperty("summary").GetString());
        Assert.Equal("Second note 猫", timeline[2].GetProperty("summary").GetString());
        Assert.Equal(timeline.Select(e => e.GetProperty("sequence").GetInt64()).Order(), timeline.Select(e => e.GetProperty("sequence").GetInt64()));
        Assert.All(timeline, e => Assert.Equal("boss", e.GetProperty("actor").GetString()));
    }

    [Theory]
    [InlineData("{\"ApiKey\":\"DO-NOT-EXPORT\",\"Title\":\"Safe title\"}", "Title: Safe title")]
    [InlineData("{\"secret\":{\"Title\":\"DO-NOT-EXPORT\"},\"Guidance\":{\"access_token\":\"DO-NOT-EXPORT\",\"Body\":\"Safe body\"}}", "Body: Safe body")]
    [InlineData("{\"password\":\"DO-NOT-EXPORT\",\"AuthorizationRef\":\"DO-NOT-EXPORT\",\"client_secret\":\"DO-NOT-EXPORT\"}", "memory_appended")]
    [InlineData("{\"KEY\":\"DO-NOT-EXPORT\",\"pWd\":\"DO-NOT-EXPORT\",\"auth_header\":\"DO-NOT-EXPORT\",\"Cookie\":\"DO-NOT-EXPORT\"}", "memory_appended")]
    [InlineData("null", "memory_appended")]
    [InlineData("invalid JSON", "memory_appended")]
    public void TimelineSummaryOmitsSecretNamedFieldsAndToleratesMalformedPayloads(string payload, string expected)
    {
        var ticket = Register("Payload");
        provider.GetRequiredService<ITicketEventStore>().Append(new(Guid.NewGuid(), at, new("boss"), ticket.Id, TicketEventKind.MemoryAppended));
        using var connection = new SqliteConnection(Connection); connection.Open(); using var command = connection.CreateCommand();
        command.CommandText = "UPDATE events SET payload_json=$payload WHERE event_kind='memory_appended'";
        command.Parameters.AddWithValue("$payload", payload); command.ExecuteNonQuery();
        Call();
        var summary = Read().GetProperty("tickets")[0].GetProperty("timeline")[1].GetProperty("summary").GetString();
        Assert.Equal(expected, summary); Assert.DoesNotContain("DO-NOT-EXPORT", summary);
    }

    [Fact]
    public void TimelineSummariesAreBoundedAndUseRecordedOrderRatherThanEventTime()
    {
        var ticket = Register("Bounds");
        var events = provider.GetRequiredService<ITicketEventStore>();
        events.Append(new(Guid.NewGuid(), at.AddDays(1), new("boss"), ticket.Id, TicketEventKind.ProgressReported, Progress: new(80, new string('猫', 500))));
        events.Append(new(Guid.NewGuid(), at, new("boss"), ticket.Id, TicketEventKind.ProgressReported, Progress: new(42, "latest")));
        Call();
        var timeline = Read().GetProperty("tickets")[0].GetProperty("timeline");
        Assert.Equal(300, timeline[1].GetProperty("summary").GetString()!.Length);
        Assert.StartsWith("80% ", timeline[1].GetProperty("summary").GetString());
        Assert.Equal("42% latest", timeline[2].GetProperty("summary").GetString());
        Assert.True(timeline[1].GetProperty("at").GetDateTimeOffset() > timeline[2].GetProperty("at").GetDateTimeOffset());
    }

    [Fact]
    public void FormatOneConsumerFieldSetAndTypesRemainAvailable()
    {
        provider.GetRequiredService<IGuidanceStore>().SaveMilestone(new("DM1", "Milestone", root, "milestone/DM1", "active", at));
        Register("Compatibility");
        Call();
        var snapshot = Read();
        Assert.Equal(2, snapshot.GetProperty("format").GetInt32());
        AssertFields(snapshot, "format:Number generated_at:String project:Object watermark:Object milestones:Array tickets:Array pending_presentations:Number recent_events:Array doctor:Object");
        AssertFields(snapshot.GetProperty("project"), "id:Null name:String summary:String ticket_prefix:String db_schema_version:Number");
        AssertFields(snapshot.GetProperty("watermark"), "max_event_sequence:Number");
        AssertFields(snapshot.GetProperty("doctor"), "errors:Number warnings:Number checked_at:String");
        var milestone = snapshot.GetProperty("milestones")[0];
        AssertFields(milestone, "id:String name:String state:String created_at:String closed_at:Null progress_note:Null progress_note_at:Null progress_note_by:Null ticket_counts:Object", "timeline");
        AssertFields(milestone.GetProperty("ticket_counts"), "total:Number completed:Number cancelled:Number failed:Number");
        AssertFields(snapshot.GetProperty("tickets")[0], "id:String title:String kind:String status:String is_completed:False is_cancelled:False is_failed:False cancel_reason:Null latest_progress:Null assignee:String milestone:String summary:String created_at:String updated_at:String reject_count:Number blocks:Array requires_info:Array relates:Array blocked_by_open:Array last_operator:Null last_verdict:Null", "timeline", "instruction", "instruction_truncated", "implementer_participant_id", "auditor_participant_id");
        AssertFields(snapshot.GetProperty("recent_events")[0], "sequence:Number at:String kind:String actor:String ticket:String milestone:String");
        static void AssertFields(JsonElement value, string contract, params string[] added)
        {
            var expected = contract.Split(' ').Select(field => field.Split(':')).ToDictionary(field => field[0], field => Enum.Parse<JsonValueKind>(field[1]));
            Assert.Equal(expected.Keys.Order(), value.EnumerateObject().Select(p => p.Name).Except(added).Order());
            foreach (var (name, kind) in expected) Assert.Equal(kind, value.GetProperty(name).ValueKind);
        }
    }

    public void Dispose() { provider.Dispose(); SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
}
