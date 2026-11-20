using System.Text.Json;
using System.Text.RegularExpressions;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class ProbePromptCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "probe-prompt-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string Mew => Path.Combine(root, "MewMew");
    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddConsultSqlite("Data Source=" + Db, root, Mew);
        return services.BuildServiceProvider();
    }
    public ProbePromptCliTests()
    {
        Directory.CreateDirectory(Mew);
        using var p = Provider();
        var registry = p.GetRequiredService<RegistryService>();
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active));
        registry.RegisterActor(new(new("disabled"), "Disabled", ActorKind.Manual, DateTimeOffset.UtcNow));
    }
    private (int Code, string Output, string Error) Call(bool json, string actor, params string[] args)
    {
        using var output = new StringWriter(); using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--mew-mew", Mew, "--actor", actor,
            .. json ? new[] { "--json" } : Array.Empty<string>(), .. args], output, error);
        return (code, output.ToString(), error.ToString());
    }
    private JsonElement Ok(params string[] args)
    {
        var result = Call(true, "boss", args);
        Assert.True(result.Code == 0, result.Output + result.Error); Assert.Equal("", result.Error);
        return JsonDocument.Parse(result.Output).RootElement.Clone();
    }
    private string Register(string? instruction = null) => (instruction is null
        ? Ok("register", "--title", "work")
        : Ok("register", "--title", "work", "--instruction", instruction)).GetProperty("id").GetString()!;
    private string TicketHistory() => Ok("list").GetRawText() + Sql("SELECT group_concat(event_id) FROM events");
    private string Sql(string sql)
    {
        using var c = new SqliteConnection("Data Source=" + Db); c.Open();
        using var command = c.CreateCommand(); command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar()) ?? "";
    }

    [Theory]
    [InlineData(false, "success", true)]
    [InlineData(true, "success", true)]
    [InlineData(false, "auth-error", false)]
    [InlineData(true, "auth-error", false)]
    public void ProbeAliasesPersistSnapshotAndActivateOnlyOnSuccess(bool grouped, string scenario, bool healthy)
    {
        Register();
        Ok("actor", "register", "fake", "--kind", "cli", "--cli", "fake");
        var history = TicketHistory();
        var command = grouped ? new[] { "actor", "probe", "fake" } : new[] { "probe", "fake" };
        var probe = Ok(["--fake-scenario", scenario, .. command]);
        Assert.Equal(new[] { "snapshot", "is_authenticated", "error" }, probe.EnumerateObject().Select(p => p.Name));
        Assert.Equal(healthy, probe.GetProperty("is_authenticated").GetBoolean());
        Assert.Equal(healthy, probe.GetProperty("error").ValueKind == JsonValueKind.Null);
        using var provider = Provider();
        var actor = provider.GetRequiredService<RegistryService>().GetActor(new("fake"))!;
        Assert.Equal(healthy ? ActorState.Active : ActorState.Disabled, actor.State);
        Assert.NotNull(actor.ProbeSnapshot);
        var snapshot = probe.GetProperty("snapshot");
        Assert.Equal(snapshot.GetProperty("authStatus").GetString(), actor.ProbeSnapshot.AuthStatus);
        Assert.Equal(snapshot.GetProperty("probedAt").GetDateTimeOffset(), actor.ProbeSnapshot.ProbedAt);
        Assert.Equal(snapshot.GetProperty("models").EnumerateArray().Select(m => m.GetString()), actor.AllowedModels);
        Assert.Equal(history, TicketHistory());
    }

    [Fact]
    public void PromptReadsInstructionRelatedArtifactsAndContextInOneFenceForHumanAndJson()
    {
        const string instruction = "Implement carefully\n````csharp\nvar answer = 42;\n````";
        File.WriteAllText(Path.Combine(Mew, "instruction.md"), instruction);
        var ticket = Register("instruction.md"); var dependency = Register();
        Ok("relation", "add", ticket, dependency, "--kind", "requires-info");
        File.WriteAllText(Path.Combine(Mew, "research.md"), "research evidence");
        Sql($"INSERT INTO reports VALUES('research','{dependency}',1,'research.md','[]','operator','2026-11-20T00:00:00Z')");
        var history = TicketHistory();
        var human = Call(false, "operator", "kk", "prompt", ticket);
        Assert.Equal(0, human.Code); Assert.Equal("", human.Error);
        AssertPackage(human.Output);
        var machine = Call(true, "operator", "prompt", ticket);
        Assert.Equal(0, machine.Code); Assert.Equal("", machine.Error);
        using var json = JsonDocument.Parse(machine.Output);
        var body = json.RootElement;
        Assert.Equal(ticket, body.GetProperty("ticket_id").GetProperty("value").GetString());
        Assert.Equal("instruction.md", body.GetProperty("instruction_ref").GetString());
        Assert.True(body.GetProperty("context_stamp").GetProperty("last_event_sequence").GetInt64() > 0);
        AssertPackage(body.GetProperty("text").GetString()!);
        Assert.Equal(history, TicketHistory());
        Assert.Equal("0", Sql("SELECT COUNT(*) FROM instruction_proposals"));
        Assert.Equal("0", Sql("SELECT COUNT(*) FROM generated_prompts"));
        void AssertPackage(string text)
        {
            Assert.StartsWith("`````text\n", text); Assert.EndsWith("`````", text.TrimEnd());
            Assert.Equal(2, Regex.Matches(text, "(?m)^`{5,}[^\\r\\n]*$").Count);
            Assert.Contains(instruction, text); Assert.Contains("research evidence", text);
            foreach (var name in new[] { "00_purpose", "10_status", "20_decisions", "30_open_items", "40_next", "50_memory" })
                Assert.Contains(name + ".md", text);
        }
    }

    [Theory]
    [InlineData("absent", "requires an instruction document")]
    [InlineData("missing", "is missing")]
    [InlineData("empty", "is empty")]
    [InlineData("unknown", "Ticket does not exist")]
    [InlineData("artifact", "research.md")]
    public void MissingInputsFailClearlyWithoutPartialOutputOrTicketMutation(string failure, string expected)
    {
        File.WriteAllText(Path.Combine(Mew, "instruction.md"), "do work");
        var ticket = Register(failure == "absent" ? null : "instruction.md");
        if (failure == "missing") File.Delete(Path.Combine(Mew, "instruction.md"));
        if (failure == "empty") File.WriteAllText(Path.Combine(Mew, "instruction.md"), " ");
        if (failure == "artifact")
        {
            var dependency = Register(); Ok("relation", "add", ticket, dependency, "--kind", "requires-info");
            Sql($"INSERT INTO reports VALUES('research','{dependency}',1,'research.md','[]','operator','2026-11-20T00:00:00Z')");
        }
        var history = TicketHistory();
        var id = failure == "unknown" ? "KKT-9999" : ticket;
        var human = Call(false, "operator", "prompt", id);
        Assert.Equal(1, human.Code); Assert.Equal("", human.Output); Assert.Contains(expected, human.Error);
        var machine = Call(true, "operator", "prompt", id);
        Assert.Equal(1, machine.Code); Assert.Equal("", machine.Error);
        using var json = JsonDocument.Parse(machine.Output);
        Assert.Equal(new[] { "code", "kind", "message", "details" }, json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Contains(expected, json.RootElement.GetProperty("message").GetString());
        Assert.Equal(history, TicketHistory());
    }

    [Theory]
    [InlineData("operator", "probe")]
    [InlineData("disabled", "prompt")]
    [InlineData("unknown", "prompt")]
    public void CommandsPreserveExistingAuthorization(string actor, string command)
    {
        File.WriteAllText(Path.Combine(Mew, "instruction.md"), "do work");
        var ticket = Register("instruction.md"); var history = TicketHistory();
        var result = Call(true, actor, command, ticket);
        Assert.Equal(1, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(JsonDocument.Parse(result.Output).RootElement.GetProperty("message").GetString()));
        Assert.Equal(history, TicketHistory());
    }

    [Theory]
    [InlineData("probe")]
    [InlineData("prompt")]
    public void ExpiredDelegationsDoNotCauseEventsDuringStartupOrContextGeneration(string command)
    {
        File.WriteAllText(Path.Combine(Mew, "instruction.md"), "do work");
        var ticket = Register("instruction.md");
        Ok("actor", "register", "fake", "--kind", "cli", "--cli", "fake");
        Ok("delegation", "grant", "--operations", "push", "--reason", "test expiry",
            "--expires", DateTimeOffset.UtcNow.AddDays(1).ToString("O"));
        Sql("UPDATE force_authorizations SET expires_at='2000-01-01T00:00:00Z'");
        // Read directly: ordinary list/show intentionally performs reconciliation.
        var events = Sql("SELECT group_concat(event_id) FROM events");
        var result = Call(true, "boss", command, command == "probe" ? "fake" : ticket);
        Assert.True(result.Code == 0, result.Output + result.Error);
        Assert.Equal(events, Sql("SELECT group_concat(event_id) FROM events"));
        Assert.Equal("0", Sql("SELECT COUNT(*) FROM force_authorizations WHERE kind='delegation' AND revoked_at IS NOT NULL"));
        if (command == "prompt")
            Assert.DoesNotContain("包括委任中", JsonDocument.Parse(result.Output).RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public void HelpListsBothTopLevelCommandsWithoutSetup()
    {
        using var output = new StringWriter(); using var error = new StringWriter();
        Assert.Equal(0, Program.Run(["--help"], output, error));
        Assert.Contains("probe", output.ToString()); Assert.Contains("prompt", output.ToString());
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
}
