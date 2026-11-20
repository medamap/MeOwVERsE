using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class McpTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0602-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(45));
    private string Db => Path.Combine(root, "project.db");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();
    private readonly string ticket;

    public McpTests()
    {
        Directory.CreateDirectory(root);
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        foreach (var name in new[] { "auditor", "worker", "boss", "disabled", "excluded" })
            registry.RegisterActor(new(new(name), name, name == "boss" ? ActorKind.Human : ActorKind.Manual,
                DateTimeOffset.UtcNow, state: name switch { "disabled" => ActorState.Disabled, "excluded" => ActorState.Excluded, _ => ActorState.Active },
                skillTags: name is "auditor" or "disabled" or "excluded" ? [ConsultService.TopLevelTag] : [], isBoss: name == "boss"));
        ticket = provider.GetRequiredService<TicketingService>().RegisterTicket("MCP audit", new("worker")).Value!.Id.Value;
        Sql("UPDATE tickets SET status='in_review'");
    }

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddConsultSqlite(Connection, root, "MewMew");
        return services.BuildServiceProvider();
    }
    private void Sql(string sql)
    {
        using var db = new SqliteConnection(Connection); db.Open();
        using var command = db.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private object? Scalar(string sql)
    {
        using var db = new SqliteConnection(Connection); db.Open();
        using var command = db.CreateCommand(); command.CommandText = sql; return command.ExecuteScalar();
    }
    private string[] Arguments(string actor) => [typeof(MeOwVERsE.Mcp.Program).Assembly.Location,
        "--db", Db, "--workspace", root, "--mew-mew", Path.Combine(root, "MewMew"), "--actor", actor];
    private async Task<McpClient> Connect(string actor = "auditor") => await McpClient.CreateAsync(
        new StdioClientTransport(new() { Command = "dotnet", Arguments = Arguments(actor), WorkingDirectory = root }),
        cancellationToken: timeout.Token);
    private async Task<CallToolResult> Call(McpClient client, string name, string actor = "auditor", params (string Key, object? Value)[] values)
    {
        var args = values.ToDictionary(pair => pair.Key, pair => pair.Value);
        args.Add("actor", actor);
        return await client.CallToolAsync(name, args, cancellationToken: timeout.Token);
    }
    private static JsonElement Success(CallToolResult result)
    {
        Assert.True(result.IsError != true, string.Join("\n", result.Content.OfType<TextContentBlock>().Select(c => c.Text)));
        return JsonDocument.Parse(Assert.Single(result.Content.OfType<TextContentBlock>()).Text).RootElement.Clone();
    }

    [Fact]
    public async Task StdioTopLevelRoundTripWithoutWorkerDispatch_T_E2E07()
    {
        await using var client = await Connect();
        var before = Success(await Call(client, "pull_context", values: [("ticket", ticket)]));
        Assert.Equal(6, before.GetProperty("files").EnumerateObject().Count());
        var proposal = Success(await Call(client, "propose_instruction", values: [("ticket", ticket), ("draft", "next instruction")]));
        Assert.Equal("pending", proposal.GetProperty("state").GetString());
        using (var provider = Provider())
        {
            HandoffFixture.SeedInputs(Connection, Path.Combine(root, "MewMew"), new(ticket));
            await HandoffFixture.Confirm(provider, root, new(ticket), new("auditor"), "mcp-session");
        }
        var result = Success(await Call(client, "submit_top_verdict", values: [("ticket", ticket), ("decision", "accept"),
            ("reason", "checked evidence"), ("model", "actual-model"), ("session_ref", "mcp-session")]));
        var verdict = result.GetProperty("verdict");
        Assert.Equal("final_audit", verdict.GetProperty("stage").GetString());
        Assert.Equal("auditor", verdict.GetProperty("judge_actor_id").GetProperty("value").GetString());
        Assert.Equal("actual-model", verdict.GetProperty("model").GetString());
        Assert.Equal("mcp-session", verdict.GetProperty("session_ref").GetString());
        Success(await Call(client, "append_note", values: [("body", "MCP memory"), ("importance", "high"), ("ticket", ticket)]));
        var proposals = Success(await Call(client, "list_proposals", values: [("ticket", ticket)]));
        Assert.Equal(proposal.GetProperty("proposal_id").GetGuid(), Assert.Single(proposals.EnumerateArray()).GetProperty("proposal_id").GetGuid());
        var after = Success(await Call(client, "pull_context"));
        Assert.True(after.GetProperty("stamp").GetProperty("last_event_sequence").GetInt64() > before.GetProperty("stamp").GetProperty("last_event_sequence").GetInt64());
        Assert.Contains("MCP memory", after.GetProperty("files").GetProperty("50_memory.md").GetString());
        Assert.Contains(verdict.GetProperty("verdict_id").GetString()!, after.GetProperty("files").GetProperty("20_decisions.md").GetString());
        Assert.Equal("in_review", Scalar("SELECT status FROM tickets"));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM sessions"));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM events WHERE event_kind='verdict_registered'"));
        using var reopened = Provider();
        Assert.True(reopened.GetRequiredService<JudgmentService>().VerifyChain().IsValid);
        Assert.Single(reopened.GetRequiredService<IVerdictLedger>().GetAll());
        Assert.Single(reopened.GetRequiredService<IConsultStore>().ListProposals());
        Assert.Equal("audit-instruction.md", reopened.GetRequiredService<ITicketRepository>().Get(new(ticket))!.InstructionRef);
    }

    [Theory]
    [InlineData("no_handoff")]
    [InlineData("not_confirmed")]
    [InlineData("stale")]
    public async Task HandoffGateRejectsOverStdioWithoutWritesAndConfirmationUnlocks(string state)
    {
        using var provider = Provider();
        var handoff = provider.GetRequiredService<HandoffService>();
        HandoffFixture.SeedInputs(Connection, Path.Combine(root, "MewMew"), new(ticket));
        if (state != "no_handoff")
        {
            var package = await HandoffFixture.Generate(provider, root, new(ticket), new("auditor"));
            if (state == "stale")
            {
                handoff.Confirm(package.Directory, new("auditor"), "gate-session", "understood");
                provider.GetRequiredService<ITicketEventStore>().Append(new(Guid.NewGuid(), DateTimeOffset.UtcNow,
                    new("worker"), new(ticket), TicketEventKind.ReportRegistered, ReportId: Guid.NewGuid()));
            }
        }
        var before = JsonSerializer.Serialize(provider.GetRequiredService<ITicketEventStore>().GetAll());
        await using var client = await Connect();
        var rejected = await Submit();
        Assert.True(rejected.IsError);
        var error = Failure(rejected, "invalid_status", "unknown");
        Assert.StartsWith("Handoff " + state, error.GetProperty("message").GetString());
        Assert.Equal(before, JsonSerializer.Serialize(provider.GetRequiredService<ITicketEventStore>().GetAll()));
        AssertNoWrites();
        await HandoffFixture.Confirm(provider, root, new(ticket), new("auditor"), "gate-session");
        var accepted = Success(await Submit());
        Assert.Equal("final_audit", accepted.GetProperty("verdict").GetProperty("stage").GetString());
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM verdicts"));
        Task<CallToolResult> Submit() => Call(client, "submit_top_verdict", values: [("ticket", ticket), ("decision", "accept"),
            ("reason", "checked"), ("model", "model"), ("session_ref", "gate-session")]);
    }

    [Fact]
    public async Task MemoryRollupAndDrillDownUseExistingMcpSurface()
    {
        await using var client = await Connect("auditor");
        var original = Success(await Call(client, "append_note", values: [("body", "source body"), ("importance", "high"), ("ticket", ticket)]));
        var id = original.GetProperty("item_id").GetString()!;
        Assert.True((await Call(client, "rollup_memory", values: [("keep_count", 0.5)])).IsError);
        Assert.True((await Call(client, "rollup_memory", values: [("max_age_days", "30")])).IsError);
        Assert.True((await Call(client, "rollup_memory", values: [("keep_count", -1)])).IsError);
        var result = Success(await Call(client, "rollup_memory", values: [("ticket", ticket), ("keep_count", 0)]));
        var summary = result.GetProperty("summary");
        Assert.Equal("summary", summary.GetProperty("kind").GetString());
        Assert.Contains(id, summary.GetProperty("body").GetString());
        var source = Success(await Call(client, "get_memory", values: [("item_id", id)]));
        Assert.Equal("source body", source.GetProperty("body").GetString());
        Assert.Equal(summary.GetProperty("item_id").GetString(), source.GetProperty("superseded_by").GetString());
        Assert.Equal(JsonValueKind.Null, Success(await Call(client, "rollup_memory", values: [("ticket", ticket), ("keep_count", 0)])).GetProperty("summary").ValueKind);
    }

    [Fact]
    public async Task ToolAllowlistRequiresActorAndNeverOffersFinalAcceptanceEvenToBoss()
    {
        await using var client = await Connect("boss");
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        Assert.Equal(new[] { "append_note", "get_memory", "list_proposals", "propose_instruction", "pull_context", "rollup_memory", "submit_top_verdict" },
            tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        foreach (var tool in tools)
            Assert.Contains("actor", tool.JsonSchema.GetProperty("required").EnumerateArray().Select(value => value.GetString()));
        foreach (var name in new[] { "accept", "final_acceptance", "resolve_proposal", "transition", "force", "spawn", "submit_verdict" })
            await Assert.ThrowsAsync<McpProtocolException>(() => Call(client, name, "boss", ("ticket", ticket)));
        Assert.Equal("in_review", Scalar("SELECT status FROM tickets"));
    }

    [Theory]
    [InlineData("worker")]
    [InlineData("boss")]
    [InlineData("disabled")]
    [InlineData("excluded")]
    public async Task UnauthorizedActorsAreRejectedByEveryTool(string actor)
    {
        await using var client = await Connect(actor);
        await Rejected(client, actor);
        AssertNoWrites();
    }

    private async Task Rejected(McpClient client, string actor)
    {
        Assert.True((await Call(client, "rollup_memory", actor)).IsError);
        Assert.True((await Call(client, "get_memory", actor, ("item_id", "missing"))).IsError);
        Failure(await Call(client, "pull_context", actor), "auth_required", "auth");
        Assert.True((await Call(client, "list_proposals", actor)).IsError);
        Assert.True((await Call(client, "propose_instruction", actor, ("ticket", ticket), ("draft", "draft"))).IsError);
        Assert.True((await Call(client, "append_note", actor, ("body", "note"), ("importance", "normal"))).IsError);
        Assert.True((await Call(client, "submit_top_verdict", actor, ("ticket", ticket), ("decision", "accept"),
            ("reason", "reason"), ("model", "model"), ("session_ref", "session"))).IsError);
    }
    private void AssertNoWrites()
    {
        using var provider = Provider();
        Assert.Empty(provider.GetRequiredService<IConsultStore>().ListMemory());
        Assert.Empty(provider.GetRequiredService<IConsultStore>().ListProposals());
        Assert.Empty(provider.GetRequiredService<IVerdictLedger>().GetAll());
        Assert.Equal("in_review", Scalar("SELECT status FROM tickets"));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM sessions"));
    }

    [Fact]
    public async Task ActorCannotBeSpoofedAndAuthorizationChangesApplyToExistingConnection()
    {
        await using var client = await Connect("worker");
        await Rejected(client, "auditor");
        await Rejected(client, "missing");
        await using var auditor = await Connect();
        Success(await Call(auditor, "list_proposals"));
        using (var provider = Provider()) provider.GetRequiredService<RegistryService>().SetState(new("auditor"), ActorState.Disabled);
        await Rejected(auditor, "auditor");
        AssertNoWrites();
    }

    [Fact]
    public async Task UnknownActorCannotOpenConnectionAndStartupErrorsStayOnStderr()
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = root };
        foreach (var argument in Arguments("missing")) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        Assert.Equal(1, process.ExitCode);
        Assert.Equal("", await output);
        Assert.Contains("not registered", await error);
        AssertNoWrites();
    }

    [Fact]
    public async Task UnexpectedStartupFailureDoesNotExposeDatabaseInternals()
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, WorkingDirectory = root };
        foreach (var argument in new[] { typeof(MeOwVERsE.Mcp.Program).Assembly.Location, "--db", root, "--actor", "auditor" })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        Assert.Equal(1, process.ExitCode);
        Assert.Equal("", await stdout);
        Assert.Equal(ErrorMapper.UnexpectedMessage + Environment.NewLine, await stderr);
        AssertNoWrites();
    }

    [Fact]
    public async Task InvalidInputsAndMissingActorCannotWriteAndConnectionRemainsUsable()
    {
        await using var client = await Connect();
        Assert.True((await Call(client, "append_note", values: [("body", "note"), ("importance", "99")])).IsError);
        Assert.True((await Call(client, "propose_instruction", values: [("ticket", ticket), ("draft", " ")])).IsError);
        using (var provider = Provider())
        {
            HandoffFixture.SeedInputs(Connection, Path.Combine(root, "MewMew"), new(ticket));
            await HandoffFixture.Confirm(provider, root, new(ticket), new("auditor"), "session");
        }
        Assert.True((await Call(client, "submit_top_verdict", values: [("ticket", ticket), ("decision", "reject"),
            ("reason", "bad claim"), ("model", "model"), ("session_ref", "session")])).IsError);
        var missingActor = await client.CallToolAsync("append_note", new Dictionary<string, object?> { ["body"] = "note", ["importance"] = "high" }, cancellationToken: timeout.Token);
        Failure(missingActor, "cli_failed", "unknown");
        Success(await Call(client, "list_proposals"));
        AssertNoWrites();
    }

    private static JsonElement Failure(CallToolResult result, string code, string kind)
    {
        Assert.True(result.IsError);
        var error = JsonDocument.Parse(Assert.Single(result.Content.OfType<TextContentBlock>()).Text).RootElement.Clone();
        Assert.Equal(new[] { "code", "kind", "message", "details" }, error.EnumerateObject().Select(p => p.Name));
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(kind, error.GetProperty("kind").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));
        Assert.Equal(JsonValueKind.Null, error.GetProperty("details").ValueKind);
        return error;
    }

    [Theory]
    [InlineData("missing_ticket", "cli_failed", "unknown")]
    [InlineData("unauthorized", "auth_required", "auth")]
    [InlineData("handoff", "invalid_status", "unknown")]
    public async Task CliAndMcpClassifyTheSameUnderlyingFailure(string scenario, string code, string kind)
    {
        var actor = scenario == "unauthorized" ? "disabled" : "auditor";
        await using var client = await Connect(actor);
        var result = scenario == "handoff"
            ? await Call(client, "submit_top_verdict", actor, ("ticket", ticket), ("decision", "accept"),
                ("reason", "checked"), ("model", "model"), ("session_ref", "session"))
            : await Call(client, "pull_context", actor, ("ticket", "KKT-9999"));
        Failure(result, code, kind);
        using var output = new StringWriter(); using var stderr = new StringWriter();
        string[] command = scenario == "handoff"
            ? ["verdict", ticket, "--result", "accept", "--reason", "checked", "--model", "model", "--session", "session"]
            : ["prompt", "KKT-9999"];
        Assert.Equal(1, MeOwVERsE.Cli.Program.Run(["--db", Db, "--workspace", root, "--mew-mew", Path.Combine(root, "MewMew"),
            "--actor", actor, "--json", .. command], output, stderr));
        Assert.Equal("", stderr.ToString());
        var error = JsonDocument.Parse(output.ToString()).RootElement;
        Assert.Equal(new[] { "code", "kind", "message", "details" }, error.EnumerateObject().Select(p => p.Name));
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(kind, error.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, error.GetProperty("details").ValueKind);
    }

    [Fact]
    public async Task ValidationAndUnexpectedStorageFailuresUseUnifiedErrorsOverStdio()
    {
        await using var client = await Connect();
        Failure(await Call(client, "append_note", values: [("body", "note"), ("importance", "99")]), "cli_failed", "unknown");
        var mistyped = await client.CallToolAsync("append_note", new Dictionary<string, object?>
            { ["actor"] = "auditor", ["body"] = 42, ["importance"] = "high" }, cancellationToken: timeout.Token);
        Failure(mistyped, "cli_failed", "unknown");
        Sql("CREATE TRIGGER fail_memory BEFORE INSERT ON memory_items BEGIN SELECT RAISE(ABORT, 'private database secret'); END");
        var unexpected = Failure(await Call(client, "append_note", values: [("body", "note"), ("importance", "high")]),
            "cli_failed", "unknown");
        Assert.Equal(ErrorMapper.UnexpectedMessage, unexpected.GetProperty("message").GetString());
        Assert.DoesNotContain("private", unexpected.GetRawText());
        AssertNoWrites();
    }

    public void Dispose() { timeout.Dispose(); SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
}
