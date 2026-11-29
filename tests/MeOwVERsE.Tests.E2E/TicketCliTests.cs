using System.Text.Json;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Common.Domain;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Verification.Domain;
using MeOwVERsE.KittenKitten.Verification.Infrastructure;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Judgment.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class TicketCliTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kkt0207-" + Guid.NewGuid().ToString("N"));
    private readonly string db;
    private readonly string connection;

    public TicketCliTests()
    {
        Directory.CreateDirectory(directory);
        db = Path.Combine(directory, "project.db");
        connection = new SqliteConnectionStringBuilder { DataSource = db }.ToString();
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("worker"), "Worker", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active));
        registry.RegisterActor(new(new("disabled"), "Disabled", ActorKind.Human, DateTimeOffset.UtcNow));
    }

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddTicketingSqlite(connection).AddRegistrySqlite(connection);
        return services.BuildServiceProvider();
    }

    private (int Code, JsonElement Json) Call(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", db, "--actor", actor, "--json", .. args], output, error);
        Assert.Equal("", error.ToString());
        // Parsing the entire output also rejects multiple JSON documents or incidental logs.
        using var document = JsonDocument.Parse(output.ToString());
        return (code, document.RootElement.Clone());
    }

    private JsonElement Ok(params string[] args)
    {
        var result = Call("boss", args);
        Assert.True(result.Code == 0, result.Json.ToString());
        return result.Json;
    }

    private void Fails(string actor, params string[] args)
    {
        var result = Call(actor, args);
        Assert.NotEqual(0, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Json.GetProperty("message").GetString()));
    }

    [Fact]
    public void HumanErrorBytesAndJsonExitCodeRemainStable()
    {
        using var output = new StringWriter(); using var error = new StringWriter();
        Assert.Equal(1, Program.Run(["--db"], output, error));
        Assert.Equal("", output.ToString());
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes("--db requires a value." + Environment.NewLine),
            System.Text.Encoding.UTF8.GetBytes(error.ToString()));
        error.GetStringBuilder().Clear();
        Assert.Equal(1, Program.Run(["--json", "--db"], output, error));
        Assert.Equal("", error.ToString());
        var dto = JsonDocument.Parse(output.ToString()).RootElement;
        Assert.Equal(new[] { "code", "kind", "message", "details" }, dto.EnumerateObject().Select(p => p.Name));
        Assert.Equal("cli_failed", dto.GetProperty("code").GetString());
        Assert.Equal("unknown", dto.GetProperty("kind").GetString());
        Assert.Equal("--db requires a value.", dto.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("details").ValueKind);
    }

    private string Batch(string json)
    {
        var path = Path.Combine(directory, Guid.NewGuid() + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void AnchorCliRequiresRegisteredActorAndAvoidsOrdinaryStartup()
    {
        Fails("missing", "--workspace", directory, "anchor", "init");
        var config = Ok("--workspace", directory, "anchor", "init");
        Assert.True(Guid.TryParse(config.GetProperty("project_id").GetString(), out _));
        Fails("boss", "--workspace", directory, "anchor", "init");
        var before = File.ReadAllBytes(db);
        var generation = Call("worker", "--workspace", directory, "anchor", "checkpoint");
        Assert.Equal(0, generation.Code);
        Assert.Equal(1, generation.Json.GetProperty("seq").GetInt32());
        Assert.Equal(1, generation.Json.GetProperty("projection_seq").GetInt32());
        var projectionPath = Path.Combine(directory, "MewMew", "anchor-projection.json");
        Assert.Equal(projectionPath, generation.Json.GetProperty("projection_path").GetString());
        using var projection = JsonDocument.Parse(File.ReadAllBytes(projectionPath));
        Assert.Equal(generation.Json.GetProperty("anchor_digest").GetString(), projection.RootElement.GetProperty("anchor_digest").GetString());
        Assert.Equal(before, File.ReadAllBytes(db));
        Assert.False(Directory.Exists(Path.Combine(directory, "ContextFiles")));
        Fails("disabled", "--workspace", directory, "anchor", "checkpoint");
    }

    [Fact]
    public void DoctorCliSharesFindingsAndDoesNotMigrateRegenerateOrReconcile()
    {
        var context = Path.Combine(directory, "ContextFiles");
        var mew = Path.Combine(directory, "MewMew"); Directory.CreateDirectory(mew);
        File.WriteAllText(Path.Combine(mew, "orphan.zip"), "orphan");
        var services = new ServiceCollection();
        services.AddNyajestyPanels(connection, directory, mew);
        using var panels = services.BuildServiceProvider();
        var api = panels.GetRequiredService<INyajestyPanelApi>();
        var expected = api.Read("doctor").Sections.Single(s => s.Title.StartsWith("診断結果")).Content;
        using (var c = new SqliteConnection(connection))
        {
            c.Open(); using var command = c.CreateCommand();
            // This would be migrated by ordinary startup. doctor must leave it alone.
            command.CommandText = "DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; DROP VIEW sessions; CREATE VIEW sessions AS SELECT a.attempt_id AS session_id,e.external_session_id,a.ticket_id,a.worker_actor_id,a.cli_kind,a.model,a.started_at,a.ended_at,a.exit_code,a.error_kind,a.capture_provenance,a.external_session_pk,a.attempt_no,a.recorded_order,a.legacy_order,a.operation,a.outcome FROM session_attempts a JOIN external_sessions e ON e.external_session_pk=a.external_session_pk; ALTER TABLE session_attempts DROP COLUMN worker_pid; DELETE FROM meta WHERE key='migration:0027'; DELETE FROM meta WHERE key='migration:0026'; DROP TABLE IF EXISTS verdict_prompts; DELETE FROM meta WHERE key='migration:0025'; DROP TABLE IF EXISTS participant_actors; DROP TABLE IF EXISTS participants; ALTER TABLE tickets DROP COLUMN implementer_participant_id; ALTER TABLE tickets DROP COLUMN auditor_participant_id; ALTER TABLE archives DROP COLUMN summary; ALTER TABLE archives DROP COLUMN implementer_participant_id; ALTER TABLE archives DROP COLUMN auditor_participant_id; DELETE FROM meta WHERE key='migration:0024'; UPDATE meta SET value='13' WHERE key='schema_version'"; command.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(db);
        var findings = Ok("--workspace", directory, "--mew-mew", mew, "doctor");
        Assert.Contains(findings.EnumerateArray(), d => d.GetProperty("code").GetString() == "orphan-zip" &&
            d.GetProperty("severity").GetString() == "error" && !string.IsNullOrWhiteSpace(d.GetProperty("evidence").GetString()));
        Assert.Equal(6, findings.EnumerateArray().Count(d => d.GetProperty("code").GetString() == "context-missing"));
        using var panelJson = JsonDocument.Parse(expected);
        string[] Values(JsonElement d, bool cli) => new[] { "Code", "Subject", "Message", "Severity", "Evidence" }
            .Select(key => key == "Severity" ? d.GetProperty(cli ? "severity" : key).GetString()!.ToLowerInvariant() :
                d.GetProperty(cli ? key.ToLowerInvariant() : key).GetString()!).ToArray();
        Assert.Equal(panelJson.RootElement.EnumerateArray().Select(d => string.Join("|", Values(d, false))),
            findings.EnumerateArray().Select(d => string.Join("|", Values(d, true))));
        Assert.Equal(before, File.ReadAllBytes(db));
        Assert.False(Directory.Exists(context));
    }

    [Fact(DisplayName = "T-E2E01: CLI batch → ready → hold/unhold → cancel, list/show JSON")]
    public void LifecycleAndFiltering()
    {
        var mew = Path.Combine(directory, "MewMew");
        Directory.CreateDirectory(Path.Combine(mew, "instructions"));
        File.WriteAllText(Path.Combine(mew, "instructions/one.md"), "Implement first.");
        var batch = Batch("""
            {"tickets":[
              {"key":"one","title":"first","kind":"implement","assignee":"worker","instruction_ref":"instructions/one.md","milestone":"DM2"},
              {"key":"two","title":"second","kind":"survey","milestone":"DM3"}],
             "relations":[{"from":"one","to":"two","kind":"requires_info"},{"from":"two","to":"one","kind":"relates"}]}
            """);
        var tickets = Ok("--mew-mew", mew, "register-batch", batch);
        var id = tickets[0].GetProperty("id").GetString()!;
        Assert.Equal("new", tickets[0].GetProperty("status").GetString());
        Assert.Equal("ready", Ok("ready", id).GetProperty("status").GetString());
        Assert.Equal("on_hold", Ok("hold", id, "--reason", "question").GetProperty("status").GetString());
        Assert.Equal("ready", Ok("unhold", id).GetProperty("status").GetString());
        Assert.Equal("cancelled", Ok("cancel", id, "--reason", "superseded").GetProperty("status").GetString());
        var filtered = Ok("list", "--status", "cancelled", "--assignee", "worker", "--milestone", "DM2");
        Assert.Single(filtered.EnumerateArray());
        Assert.Equal(id, filtered[0].GetProperty("id").GetString());
        Assert.Empty(Ok("list", "--milestone", "missing").EnumerateArray());
        var detail = Ok("show", id);
        Assert.Equal("instructions/one.md", detail.GetProperty("ticket").GetProperty("instruction_ref").GetString());
        Assert.Equal(2, detail.GetProperty("relations").GetArrayLength());
        Assert.Equal(6, detail.GetProperty("events").GetArrayLength());
        foreach (var name in new[] { "sessions", "reports", "verdicts" }) Assert.Empty(detail.GetProperty(name).EnumerateArray());
    }

    [Fact(DisplayName = "T-E2E04: force requires a real boss grant and records approval and reason")]
    public void ForceAuthorizationAndAudit()
    {
        var id = Ok("register", "--title", "force target").GetProperty("id").GetString()!;
        Fails("worker", "force", id, "--to", "accepted", "--reason", "repair");
        Fails("worker", "force", id, "--to", "accepted", "--reason", "repair", "--auth", "forged");
        Assert.Equal("new", Ok("show", id).GetProperty("ticket").GetProperty("status").GetString());
        var grant = Ok("force-grant", "--reason", "approve repair");
        Assert.Equal("boss", grant.GetProperty("granted_by").GetProperty("value").GetString());
        Assert.Equal("approve repair", grant.GetProperty("reason").GetString());
        Assert.NotEqual(default, grant.GetProperty("granted_at").GetDateTimeOffset());
        var auth = grant.GetProperty("authorization_id").GetString()!;
        var force = Call("worker", "force", id, "--to", "accepted", "--reason", "repair", "--auth", auth);
        Assert.Equal(0, force.Code);
        var show = Ok("show", id);
        Assert.Equal("accepted", show.GetProperty("ticket").GetProperty("status").GetString());
        var operation = Assert.Single(show.GetProperty("force_operations").EnumerateArray());
        Assert.Equal(auth, operation.GetProperty("authorization_ref").GetString());
        Assert.Equal("boss", operation.GetProperty("approved_by").GetProperty("value").GetString());
        Assert.Equal("worker", operation.GetProperty("executed_by").GetProperty("value").GetString());
        Assert.Equal("repair", operation.GetProperty("reason").GetString());
        var evt = show.GetProperty("events")[1];
        Assert.True(evt.GetProperty("is_force").GetBoolean());
        Assert.Equal(auth, evt.GetProperty("authorization_ref").GetString());
        Fails("worker", "force", id, "--to", "new", "--reason", "reuse", "--auth", auth);
        Assert.Equal("accepted", Ok("show", id).GetProperty("ticket").GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("worker")]
    [InlineData("disabled")]
    public void NonBossCannotCancelOrGrant(string actor)
    {
        var id = Ok("register", "--title", "target").GetProperty("id").GetString()!;
        Fails(actor, "cancel", id, "--reason", "stop");
        Fails(actor, "force-grant", "--reason", "repair");
        Assert.Equal("new", Ok("show", id).GetProperty("ticket").GetProperty("status").GetString());
    }

    [Fact]
    public void UnknownActorsAndInvalidInputsDoNotMutate()
    {
        Fails("missing", "register", "--title", "target");
        Fails("missing", "list");
        Fails("boss", "register", "--title", "target", "--assignee", "missing");
        Fails("boss", "register", "--title", "target", "--kind", "nonsense");
        Fails("boss", "register-batch", Batch("""{"tickets":[{"key":"x","title":"valid"},{"key":"y","title":"invalid","assignee":"missing"}]}"""));
        Fails("boss", "register-batch", Batch("null"));
        Fails("boss", "register-batch", Batch("""{"tickets":[null]}"""));
        Fails("boss", "register-batch", Batch("""{"tickets":[{"key":"x","title":"x","unknown":true}]}"""));
        Assert.Empty(Ok("list").EnumerateArray());
        var id = Ok("register", "--title", "target").GetProperty("id").GetString()!;
        Assert.Equal("KKT-0001", id);
        Fails("boss", "hold", id, "--reason", "invalid edge");
        Fails("boss", "hold", id);
        Fails("boss", "cancel", id, "--reason", " ");
        Fails("boss", "unhold", id);
        Fails("boss", "show", "KKT-9999");
        Fails("boss", "list", "--status", "unknown");
        Fails("boss", "unknown-command");
        Assert.Single(Ok("show", id).GetProperty("events").EnumerateArray());
    }

    [Fact]
    public void CyclicBatchRollsBackTicketsEventsRelationsAndNumbers()
    {
        var path = Batch("""
            {"tickets":[{"key":"a","title":"A"},{"key":"b","title":"B"}],
             "relations":[{"from":"a","to":"b","kind":"blocks"},{"from":"b","to":"a","kind":"blocks"}]}
            """);
        Fails("boss", "register-batch", path);
        Assert.Empty(Ok("list").EnumerateArray());
        using (var provider = Provider()) Assert.Empty(provider.GetRequiredService<ITicketEventStore>().GetAll());
        Assert.Equal("KKT-0001", Ok("register", "--title", "after rollback").GetProperty("id").GetString());
    }

    [Fact]
    public void BlockingPredecessorMustBeAcceptedAndOrdinaryEdgeForcedIsAudited()
    {
        var predecessor = Ok("register", "--title", "predecessor").GetProperty("id").GetString()!;
        var id = Ok("register", "--title", "dependent", "--blocked-by", predecessor).GetProperty("id").GetString()!;
        Fails("boss", "ready", id);
        var auth = Ok("force-grant", "--reason", "accept prerequisite").GetProperty("authorization_id").GetString()!;
        Ok("force", predecessor, "--to", "accepted", "--reason", "accept", "--auth", auth);
        auth = Ok("force-grant", "--reason", "audit ready").GetProperty("authorization_id").GetString()!;
        Ok("force", id, "--to", "ready", "--reason", "explicit force", "--auth", auth);
        var show = Ok("show", id);
        Assert.True(show.GetProperty("events").EnumerateArray().Last().GetProperty("is_force").GetBoolean());
        Assert.Single(show.GetProperty("force_operations").EnumerateArray());
        Fails("boss", "ready", id);
        var another = Ok("register", "--title", "another dependent", "--blocked-by", predecessor).GetProperty("id").GetString()!;
        Assert.Equal("ready", Ok("ready", another).GetProperty("status").GetString());
    }

    [Fact]
    public void RegistrationDirectionsMatchTheSameStoredEdgeAndHelpExplainsThem()
    {
        var first = Ok("register", "--title", "first").GetProperty("id").GetString()!;
        var second = Ok("register", "--title", "second", "--blocked-by", first).GetProperty("id").GetString()!;
        using (var provider = Provider())
            Assert.Equal(new TicketRelation(new(second), new(first), RelationKind.Blocks),
                Assert.Single(provider.GetRequiredService<ITicketRepository>().Get(new(second))!.Relations));
        var third = Ok("register", "--title", "third", "--blocks", second, "--blocked-by", first).GetProperty("id").GetString()!;
        using (var provider = Provider())
        {
            var repository = provider.GetRequiredService<ITicketRepository>();
            Assert.Contains(new TicketRelation(new(second), new(third), RelationKind.Blocks), repository.Get(new(second))!.Relations);
            Assert.Equal(new TicketRelation(new(third), new(first), RelationKind.Blocks), Assert.Single(repository.Get(new(third))!.Relations));
        }
        var help = Ok("register", "--help").GetProperty("help").GetString()!;
        Assert.Contains("This ticket blocks the specified tickets", help);
        Assert.Contains("This ticket is blocked by the specified tickets", help);
    }

    [Fact]
    public void BlockedByAndBlocksProduceEquivalentStoredRelations()
    {
        // Register the same intent with opposite registration order and compare by title.
        using var other = new TicketCliTests();
        var blocker = Ok("register", "--title", "blocker").GetProperty("id").GetString()!;
        var dependent = Ok("register", "--title", "dependent", "--blocked-by", blocker).GetProperty("id").GetString()!;
        var otherDependent = other.Ok("register", "--title", "dependent").GetProperty("id").GetString()!;
        var otherBlocker = other.Ok("register", "--title", "blocker", "--blocks", otherDependent).GetProperty("id").GetString()!;
        using var first = Provider();
        using var second = other.Provider();
        var edge = Assert.Single(first.GetRequiredService<ITicketRepository>().Get(new(dependent))!.Relations);
        var otherEdge = Assert.Single(second.GetRequiredService<ITicketRepository>().Get(new(otherDependent))!.Relations);
        Assert.Equal(new TicketRelation(new(dependent), new(blocker), RelationKind.Blocks), edge);
        Assert.Equal(new TicketRelation(new(otherDependent), new(otherBlocker), RelationKind.Blocks), otherEdge);
    }

    [Fact]
    public void EditedBlocksDriveReadyAndIncrementalSnapshot()
    {
        var a = Ok("register", "--title", "dependent").GetProperty("id").GetString()!;
        var b = Ok("register", "--title", "blocker").GetProperty("id").GetString()!;
        using var publication = new TicketCliTests();
        var path = Path.Combine(publication.directory, "snapshot.json");
        JsonElement Snapshot()
        {
            Ok("--workspace", directory, "snapshot", "--out", path);
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.GetProperty("tickets").EnumerateArray().Single(t => t.GetProperty("id").GetString() == a).Clone();
        }
        Assert.Empty(Snapshot().GetProperty("blocks").EnumerateArray());
        Ok("relation", "add", a, b, "--kind", "blocks");
        var added = Snapshot();
        Assert.Equal(b, Assert.Single(added.GetProperty("blocks").EnumerateArray()).GetString());
        Assert.Equal(b, Assert.Single(added.GetProperty("blocked_by_open").EnumerateArray()).GetString());
        Fails("worker", "ready", a);
        Ok("relation", "remove", a, b, "--kind", "blocks");
        var removed = Snapshot();
        Assert.Empty(removed.GetProperty("blocks").EnumerateArray());
        Assert.Empty(removed.GetProperty("blocked_by_open").EnumerateArray());
        Assert.Equal("ready", Ok("ready", a).GetProperty("status").GetString());
    }

    [Fact]
    public void CyclesAtRegistrationNameMembersAndRollbackAllState()
    {
        var a = Ok("register", "--title", "A").GetProperty("id").GetString()!;
        var before = Ok("show", a).GetRawText();
        var cycle = Call("worker", "register", "--title", "B", "--blocks", a, "--blocked-by", a);
        Assert.NotEqual(0, cycle.Code);
        Assert.Contains(a, cycle.Json.GetProperty("message").GetString());
        Assert.Contains("KKT-0002", cycle.Json.GetProperty("message").GetString());
        Assert.Equal(before, Ok("show", a).GetRawText());
        Assert.Single(Ok("list").EnumerateArray());
        var self = Call("worker", "register", "--title", "self", "--blocked-by", "ticket");
        Assert.NotEqual(0, self.Code);
        Assert.Contains("KKT-0002 -> KKT-0002", self.Json.GetProperty("message").GetString());
        Assert.Equal("KKT-0002", Ok("register", "--title", "next").GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("blocks")]
    [InlineData("requires-info")]
    [InlineData("relates")]
    public void NonBossCanEditRelationsWithEventsAndFailuresAreAtomic(string kind)
    {
        var a = Ok("register", "--title", "A").GetProperty("id").GetString()!;
        var b = Ok("register", "--title", "B").GetProperty("id").GetString()!;
        var add = Call("worker", "relation", "add", a, b, "--kind", kind);
        Assert.True(add.Code == 0, add.Json.ToString());
        foreach (var id in new[] { a, b })
        {
            var evt = Ok("show", id).GetProperty("events").EnumerateArray().Last();
            Assert.Equal("relation_added", evt.GetProperty("event_kind").GetString());
            Assert.Equal("worker", evt.GetProperty("actor_id").GetProperty("value").GetString());
        }
        var beforeA = Ok("show", a).GetRawText();
        var beforeB = Ok("show", b).GetRawText();
        Fails("worker", "relation", "add", a, b, "--kind", kind);
        Fails("worker", "relation", "remove", b, a, "--kind", kind);
        foreach (var action in new[] { "add", "remove" })
        {
            Fails("worker", "relation", action, a, "KKT-9999", "--kind", kind);
            Fails("worker", "relation", action, "KKT-9999", b, "--kind", kind);
            Fails("missing", "relation", action, a, b, "--kind", kind);
            Fails("system:zipdekure", "relation", action, a, b, "--kind", kind);
            Fails("worker", "relation", action, a, b, "--kind", "invalid");
        }
        if (kind == "blocks")
        {
            Fails("worker", "relation", "add", b, a, "--kind", kind);
            Fails("worker", "relation", "add", a, a, "--kind", kind);
            Fails("worker", "ready", a);
        }
        Assert.Equal(beforeA, Ok("show", a).GetRawText());
        Assert.Equal(beforeB, Ok("show", b).GetRawText());
        Assert.Equal(0, Call("worker", "relation", "remove", a, b, "--kind", kind).Code);
        foreach (var id in new[] { a, b })
        {
            var show = Ok("show", id);
            Assert.Empty(show.GetProperty("relations").EnumerateArray());
            Assert.Equal("relation_removed", show.GetProperty("events").EnumerateArray().Last().GetProperty("event_kind").GetString());
        }
        var removed = Ok("show", a).GetRawText();
        Fails("worker", "relation", "remove", a, b, "--kind", kind);
        Assert.Equal(removed, Ok("show", a).GetRawText());
        Assert.Equal("ready", Ok("ready", a).GetProperty("status").GetString());
    }

    [Fact]
    public void FailedForceDoesNotConsumeGrantAndHoldRestoresInProgress()
    {
        var id = Ok("register", "--title", "target").GetProperty("id").GetString()!;
        var auth = Ok("force-grant", "--reason", "repair").GetProperty("authorization_id").GetString()!;
        Fails("boss", "force", id, "--to", "new", "--reason", "no change", "--auth", auth);
        Fails("boss", "force", id, "--to", "invalid", "--reason", "bad state", "--auth", auth);
        Fails("boss", "force", id, "--to", "in_progress", "--reason", " ", "--auth", auth);
        Ok("force", id, "--to", "in_progress", "--reason", "restore", "--auth", auth);
        Ok("hold", id, "--reason", "pause");
        Assert.Equal("in_progress", Ok("unhold", id).GetProperty("status").GetString());
    }

    [Fact]
    public void ShowIncludesExistingSessionReportVerificationAndVerdict()
    {
        var id = Ok("register", "--title", "history").GetProperty("id").GetString()!;
        using (var provider = Provider())
        {
            var database = provider.GetRequiredService<MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase>();
            var ticket = new TicketId(id);
            var now = DateTimeOffset.UtcNow;
            new SqliteSessionRepository(database).Create(new(Guid.NewGuid(), "external", ticket,
                new("worker"), CliKind.Fake, "model", now, "test"));
            new SqliteReportRepository(database).Save(new(Guid.NewGuid(), ticket, 1, "report.md",
                [new FileExistsClaim("result.txt")], new("worker"), now), [new(Guid.NewGuid(), 0, true, "true", now)]);
            new SqliteVerdictLedger(database).Append(new(Guid.NewGuid(), ticket, VerdictStage.Stage1,
                VerdictDecision.Accept, null, "reviewed", new("boss"), "model", "session", now));
        }
        var show = Ok("show", id);
        Assert.Single(show.GetProperty("sessions").EnumerateArray());
        Assert.Equal("report.md", show.GetProperty("reports")[0].GetProperty("report").GetProperty("body_ref").GetString());
        Assert.Single(show.GetProperty("verdicts").EnumerateArray());
        Assert.True(show.GetProperty("reports")[0].GetProperty("verifications")[0].GetProperty("matches").GetBoolean());
    }

    [Fact]
    public void HelpAndHumanOutputAreAvailableAndMissingOptionsAreJsonErrors()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, Program.Run(["--json", "--help"], output, error));
        using (var help = JsonDocument.Parse(output.ToString())) Assert.Contains("--actor", help.RootElement.GetProperty("help").GetString());
        output.GetStringBuilder().Clear();
        Assert.Equal(0, Program.Run(["register", "--title", "human", "--db", db, "--actor", "boss"], output, error));
        Assert.Contains("KKT-0001  new  human", output.ToString());
        output.GetStringBuilder().Clear();
        Assert.Equal(1, Program.Run(["--json", "--db"], output, error));
        using var failure = JsonDocument.Parse(output.ToString());
        Assert.Contains("requires a value", failure.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task RealProcessUsesEnvironmentDatabaseAndReturnsFailureExitCode()
    {
        async Task<(int Code, JsonElement Json)> Invoke(params string[] args)
        {
            var start = new System.Diagnostics.ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                WorkingDirectory = directory
            };
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
            foreach (var arg in args) start.ArgumentList.Add(arg);
            start.Environment["MEOWVERSE_DB"] = db;
            using var process = System.Diagnostics.Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal("", await stderr);
            using var result = JsonDocument.Parse(await stdout);
            return (process.ExitCode, result.RootElement.Clone());
        }
        var result = await Invoke("--actor", "worker", "list", "--json");
        Assert.Equal(0, result.Code);
        Assert.Empty(result.Json.EnumerateArray());
        result = await Invoke("--actor", "missing", "list", "--json");
        Assert.NotEqual(0, result.Code);
        Assert.Contains("not registered", result.Json.GetProperty("message").GetString());
        var freshDb = Path.Combine(directory, "fresh.db");
        result = await Invoke("--db", freshDb, "--actor", "worker", "list", "--json");
        Assert.NotEqual(0, result.Code); // --db overrides the environment; fresh Registry has no worker.
        Assert.True(File.Exists(freshDb)); // Existing migrations initialize a missing DB.
    }

    [Theory]
    [InlineData("revoked_at", "2026-01-01T00:00:00Z")]
    [InlineData("expires_at", "2026-01-01T00:00:00Z")]
    public void UnavailableGrantCannotForce(string column, string value)
    {
        var id = Ok("register", "--title", "target").GetProperty("id").GetString()!;
        var auth = Ok("force-grant", "--reason", "repair").GetProperty("authorization_id").GetString()!;
        using (var sql = new SqliteConnection(connection))
        {
            sql.Open();
            using var command = sql.CreateCommand();
            command.CommandText = $"UPDATE force_authorizations SET {column}=$value WHERE authorization_id=$id";
            command.Parameters.AddWithValue("$value", value);
            command.Parameters.AddWithValue("$id", auth);
            command.ExecuteNonQuery();
        }
        Fails("worker", "force", id, "--to", "accepted", "--reason", "repair", "--auth", auth);
        Assert.Equal("new", Ok("show", id).GetProperty("ticket").GetProperty("status").GetString());
        Assert.Empty(Ok("show", id).GetProperty("force_operations").EnumerateArray());
    }

    public void Dispose() => Directory.Delete(directory, true);
}
