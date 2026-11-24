using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

/// <summary>Manual dispatch through the real CLI: a manual actor opens a session without a process.</summary>
public sealed class ManualExecutionCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-part4-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db }.ToString();

    public ManualExecutionCliTests()
    {
        Directory.CreateDirectory(root);
        Git("init");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "--allow-empty", "-m", "baseline");
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        var now = DateTimeOffset.UtcNow;
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, now, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Human, now, state: ActorState.Active));
        registry.RegisterActor(new(new("manual-worker"), "Manual worker", ActorKind.Manual, now, state: ActorState.Active));
        File.WriteAllText(Path.Combine(root, "instruction.md"), "Implement the ticket by hand.\n");
        Directory.CreateDirectory(MewMew);
        File.WriteAllText(Path.Combine(MewMew, "instruction.md"), "Implement the ticket by hand.\n");
        File.WriteAllText(Path.Combine(root, "report.md"), "Manual work completed.\n");
        File.WriteAllText(Path.Combine(root, "claims.json"), """[{"kind":"file_exists","path":"result.txt"}]""");
        File.WriteAllText(Path.Combine(root, "result.txt"), "done\n");
    }

    [Fact]
    public void ManualActorSpawnsWithoutAProcessAndTheReportClosesTheSession()
    {
        var id = Ok("operator", "register", "--title", "manual work", "--instruction", "instruction.md",
            "--assignee", "manual-worker").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);

        // The manual spawn returns promptly: no process is started and the session stays open.
        var spawned = Ok("manual-worker", "spawn", id);
        Assert.Equal("manual", spawned.GetProperty("cli_kind").GetString());
        Assert.Equal("manual", spawned.GetProperty("model").GetString());
        Status(id, "in_progress");
        var session = Show(id).GetProperty("sessions")[0];
        Assert.Equal("manual", session.GetProperty("cli_kind").GetString());
        Assert.Equal("spawn", session.GetProperty("operation").GetString());
        Assert.Equal(JsonValueKind.Null, session.GetProperty("ended_at").ValueKind);
        Assert.StartsWith("manual:", session.GetProperty("external_session_id").GetString());
        using var provenance = JsonDocument.Parse(session.GetProperty("capture_provenance").GetString()!);
        Assert.Equal("manual.v1", provenance.RootElement.GetProperty("Capture").GetString());

        // The doctor sees the open manual session.
        var finding = Ok("boss", "doctor").EnumerateArray().Single(d => d.GetProperty("code").GetString() == "manual-session-open");
        Assert.Equal(id, finding.GetProperty("subject").GetString());
        Assert.Equal("warning", finding.GetProperty("severity").GetString());
        Assert.Contains("attempt=", finding.GetProperty("evidence").GetString());

        // The report closes the manual session and finishes its intent.
        Ok("manual-worker", "report", id, "--file", Path.Combine(root, "report.md"), "--claims", Path.Combine(root, "claims.json"));
        Status(id, "processed");
        var closed = Show(id).GetProperty("sessions")[0];
        Assert.NotEqual(JsonValueKind.Null, closed.GetProperty("ended_at").ValueKind);
        Assert.Equal("succeeded", closed.GetProperty("outcome").GetString());
        Assert.Equal(JsonValueKind.Null, closed.GetProperty("exit_code").ValueKind);

        // The closed session is no longer reported by the doctor.
        Assert.DoesNotContain(Ok("boss", "doctor").EnumerateArray(),
            d => d.GetProperty("code").GetString() == "manual-session-open");

        // Review, verdict and accept continue through the existing commands.
        Ok("operator", "review", id);
        Status(id, "in_review");
        ConfirmAudit(id);
        Ok("operator", "verdict", id, "--result", "accept", "--reason", "checked", "--model", "auditor-model", "--session", "audit-session");
        Status(id, "in_review");
        Ok("boss", "accept", id);
        Status(id, "accepted");
    }

    [Fact]
    public void ManualInterruptEndsTheSessionAndTheTicketWithoutASupervisingProcess()
    {
        var id = Ok("operator", "register", "--title", "manual interrupt", "--instruction", "instruction.md",
            "--assignee", "manual-worker").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        Ok("manual-worker", "spawn", id);
        Status(id, "in_progress");

        // No foreground execution owner exists: the interrupt is recorded directly.
        var interrupted = Ok("operator", "interrupt", id);
        Assert.Equal("interrupted", Show(id).GetProperty("sessions")[0].GetProperty("outcome").GetString());
        Assert.Equal(JsonValueKind.Null, interrupted.GetProperty("exit_code").ValueKind);
        Status(id, "interrupted");

        // A manual resume opens a new manual session.
        var resumed = Ok("manual-worker", "resume", id);
        Assert.Equal("manual", resumed.GetProperty("cli_kind").GetString());
        Status(id, "in_progress");
        var history = Show(id).GetProperty("sessions");
        Assert.Equal(2, history.GetArrayLength());
        Assert.Equal("interrupted", history[0].GetProperty("outcome").GetString());
        Assert.Equal("resume", history[1].GetProperty("operation").GetString());
        Assert.Equal(JsonValueKind.Null, history[1].GetProperty("ended_at").ValueKind);
    }

    [Fact]
    public void HumanActorCannotBeDispatchedAsAWorker()
    {
        var id = Ok("operator", "register", "--title", "human dispatch", "--instruction", "instruction.md",
            "--assignee", "operator").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        var failure = Fails("operator", "spawn", id);
        Assert.Equal("actor_not_worker", failure.GetProperty("code").GetString());
        Status(id, "ready");
    }

    [Fact]
    public void CliActorKeepsItsProbeGate()
    {
        Ok("boss", "actor", "register", "fresh-worker", "--kind", "cli", "--cli", "fake");
        var id = Ok("operator", "register", "--title", "cli dispatch", "--instruction", "instruction.md",
            "--assignee", "fresh-worker").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        // The freshly registered worker is disabled and unprobed: assignment is refused.
        var failure = Fails("fresh-worker", "spawn", id, "--model", "fake-model");
        Assert.Equal("actor_unavailable", failure.GetProperty("code").GetString());
        Status(id, "ready");
    }

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddTicketingSqlite(Connection).AddRegistrySqlite(Connection)
            .AddVerificationSqlite(Connection).AddJudgmentSqlite(Connection).AddArchiveSqlite(Connection, MewMew);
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

    private JsonElement Show(string id) => Ok("operator", "show", id);
    private void Status(string id, string status) => Assert.Equal(status, Show(id).GetProperty("ticket").GetProperty("status").GetString());

    private void ConfirmAudit(string id, string actor = "operator", string session = "audit-session")
    {
        using var provider = Provider();
        if (provider.GetRequiredService<HandoffService>().GetStatus(new TicketId(id), new(actor), session).AuditReady) return;
        HandoffFixture.SeedInputs(Connection, MewMew, new(id));
        HandoffFixture.Confirm(provider, root, new(id), new(actor), session).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch (IOException) { }
    }
}
