using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.Nyajesty.Common.Application;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

/// <summary>CORRECT-1-IMPL-2: kk correct registers a correction outside a verdict, gated to the
/// ticket's auditor, a top-level auditor or the boss; kk show carries the correction counts.</summary>
public sealed class CorrectionCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-correct-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db }.ToString();

    public CorrectionCliTests()
    {
        Directory.CreateDirectory(root);
        Git("init");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "--allow-empty", "-m", "baseline");
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        var now = DateTimeOffset.UtcNow;
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, now, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Manual, now, state: ActorState.Active));
        registry.RegisterActor(new(new("auditor"), "Auditor", ActorKind.Manual, now, state: ActorState.Active));
        registry.RegisterActor(new(new("toplevel"), "Top", ActorKind.Manual, now,
            skillTags: ["top-level"], state: ActorState.Active));
        var probe = ProbeFake().GetAwaiter().GetResult();
        registry.RegisterActor(new(new("worker"), "Worker", ActorKind.Cli, now, CliKind.Fake,
            Path.Combine(AppContext.BaseDirectory, "fake-cli/fake-cli.sh"), "probe", probe, state: ActorState.Active));
        var participants = provider.GetRequiredService<IParticipantRepository>();
        participants.Register(new(new("aud-1"), "Auditor One", ParticipantKind.Agent, now));
        participants.BindActor(new("aud-1"), new("auditor"));
        File.WriteAllText(Path.Combine(root, "instruction.md"), "Implement the ticket.");
        Directory.CreateDirectory(MewMew);
        File.WriteAllText(Path.Combine(MewMew, "instruction.md"), "Implement the ticket.");
        File.WriteAllText(Path.Combine(root, "report.md"), "Work completed.\n");
        File.WriteAllText(Path.Combine(root, "result.txt"), "first\nsecond\n");
        File.WriteAllText(Path.Combine(root, "claims.json"), """[{"kind":"line_count","path":"result.txt","expected":2}]""");
        File.WriteAllText(Path.Combine(root, "correction.txt"), "Fix the offset calculation.\n");
    }

    private static async Task<ProbeResult> ProbeFake()
    {
        await using var adapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli/fake-cli.sh")));
        var probe = await adapter.ProbeAsync();
        Assert.True(probe.IsAuthenticated);
        Assert.Null(probe.Error);
        return probe;
    }

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddTicketingSqlite(Connection).AddRegistrySqlite(Connection).AddVerificationSqlite(Connection)
            .AddJudgmentSqlite(Connection).AddArchiveSqlite(Connection, MewMew);
        services.AddContextFiles(Connection, root, MewMew);
        return services.BuildServiceProvider();
    }

    private void Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, stderr.GetAwaiter().GetResult());
    }

    private (int Code, JsonElement Json, string Error) Call(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--actor", actor, "--json", .. args], output, error);
        using var document = JsonDocument.Parse(output.ToString());
        return (code, document.RootElement.Clone(), error.ToString());
    }

    /// <summary>Calls with the worker fixture that reports a fresh session id for every spawn.</summary>
    private (int Code, JsonElement Json, string Error) CallWithFreshSession(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--actor", actor, "--json",
            "--fake-script", UniqueSessionScript(), .. args], output, error);
        using var document = JsonDocument.Parse(output.ToString());
        return (code, document.RootElement.Clone(), error.ToString());
    }

    /// <summary>A worker fixture that reports a fresh session id for every spawn.</summary>
    private string UniqueSessionScript()
    {
        var wrapper = Path.Combine(root, "unique-session.sh");
        if (File.Exists(wrapper)) return wrapper;
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        // The fixture reports one fixed session id, so a second spawn of the same ticket would
        // collide with the recorded one. The wrapper replaces it with a fresh id on the way out.
        File.WriteAllText(wrapper, "#!/bin/sh\n'" + fixture + "' \"$@\" | sed 's/11111111-2222-4333-8444-555555555555/" +
            Guid.NewGuid().ToString("D") + "/'\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return wrapper;
    }

    private JsonElement Ok(string actor, params string[] args)
    {
        var result = Call(actor, args);
        Assert.True(result.Code == 0, result.Json.ToString());
        return result.Json;
    }

    private void Fails(string actor, params string[] args)
    {
        var result = Call(actor, args);
        Assert.Equal(1, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Json.GetProperty("message").GetString()));
    }

    /// <summary>A ticket in progress, with aud-1 in the auditor participant slot.</summary>
    private string InProgress()
    {
        var id = Ok("operator", "register", "--title", "correct target", "--instruction", "instruction.md",
            "--assignee", "worker", "--auditor", "aud-1").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        Ok("worker", "spawn", id);
        Assert.Equal("in_progress",
            Ok("operator", "show", id).GetProperty("ticket").GetProperty("status").GetString());
        return id;
    }

    [Fact(DisplayName = "CORRECT-1/6: a correction registers on an in-progress ticket and lists as pending")]
    public void RegistersAndLists()
    {
        var id = InProgress();
        var first = Ok("boss", "correct", id, "--prompt-file", Path.Combine(root, "correction.txt"));
        Assert.Equal("manual", first.GetProperty("source").GetString());
        Assert.Equal("pending", first.GetProperty("state").GetString());
        Assert.Equal("boss", first.GetProperty("author").GetString());
        var second = Ok("auditor", "correct", id, "--prompt", "Also check the boundary case.");
        Assert.Equal("pending", second.GetProperty("state").GetString());

        var list = Ok("operator", "correct", "list", id);
        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal(first.GetProperty("correction_id").GetString(), list[0].GetProperty("correction_id").GetString());
        Assert.Equal(second.GetProperty("correction_id").GetString(), list[1].GetProperty("correction_id").GetString());

        var counts = Ok("operator", "show", id).GetProperty("corrections");
        Assert.Equal(2, counts.GetProperty("pending").GetInt32());
        Assert.Equal(0, counts.GetProperty("delivered").GetInt32());
        Assert.Equal(0, counts.GetProperty("superseded").GetInt32());
    }

    [Fact(DisplayName = "CORRECT-1/7: registration is refused on new and accepted tickets and changes nothing")]
    public void RefusesNewAndAccepted()
    {
        var fresh = Ok("operator", "register", "--title", "not started", "--instruction", "instruction.md",
            "--assignee", "worker", "--auditor", "aud-1").GetProperty("id").GetString()!;
        Fails("boss", "correct", fresh, "--prompt", "Too early.");
        Assert.Equal(0, Ok("operator", "correct", "list", fresh).GetArrayLength());

        var id = InProgress();
        Ok("worker", ["report", id, "--file", Path.Combine(root, "report.md"),
            "--claims", Path.Combine(root, "claims.json")]);
        Ok("operator", "review", id);
        using (var provider = Provider())
        {
            if (!provider.GetRequiredService<MeOwVERsE.Nyajesty.Consultation.Application.HandoffService>()
                    .GetStatus(new TicketId(id), new("operator"), "audit-session").AuditReady)
            {
                HandoffFixture.SeedInputs(Connection, MewMew, new(id));
                HandoffFixture.Confirm(provider, root, new(id), new("operator"), "audit-session").GetAwaiter().GetResult();
            }
        }
        Ok("operator", "verdict", id, "--result", "accept", "--reason", "verified", "--model", "claude",
            "--session", "audit-session");
        Ok("boss", "accept", id);
        Assert.Equal("accepted",
            Ok("operator", "show", id).GetProperty("ticket").GetProperty("status").GetString());
        Fails("boss", "correct", id, "--prompt", "Too late.");
        Assert.Equal(0, Ok("operator", "correct", "list", id).GetArrayLength());
    }

    [Fact(DisplayName = "CORRECT-1/8: only the ticket's auditor, a top-level auditor or the boss may register")]
    public void Gate()
    {
        var id = InProgress();
        Fails("worker", "correct", id, "--prompt", "The assignee may not steer itself.");
        Fails("operator", "correct", id, "--prompt", "An unrelated operator may not steer.");
        Ok("toplevel", "correct", id, "--prompt", "Top-level steering is allowed.");
        Ok("auditor", "correct", id, "--prompt", "The ticket's auditor is allowed.");
        Ok("boss", "correct", id, "--prompt", "The boss is allowed.");
        Assert.Equal(3, Ok("operator", "correct", "list", id).GetArrayLength());
    }

    [Fact(DisplayName = "CORRECT-1/9: registering after two delivered corrections warns but succeeds")]
    public void WarnsAfterTwoDelivered()
    {
        var id = InProgress();
        using (var provider = Provider())
        {
            var store = provider.GetRequiredService<ICorrectionStore>();
            var now = DateTimeOffset.UtcNow;
            foreach (var session in new[] { "session-1", "session-2" })
            {
                var correction = new Correction(Guid.NewGuid(), new(id), CorrectionSource.Manual, null,
                    "boss", null, "Earlier steer.", CorrectionState.Pending, null, null, now, now);
                store.InsertPending(correction);
                store.MarkConsumed(correction.CorrectionId, CorrectionState.Delivered, session, now);
            }
        }
        var result = Call("boss", "correct", id, "--prompt", "Third steer.");
        Assert.Equal(0, result.Code);
        Assert.Contains("warning", result.Error);
        var counts = Ok("operator", "show", id).GetProperty("corrections");
        Assert.Equal(2, counts.GetProperty("delivered").GetInt32());
        Assert.Equal(1, counts.GetProperty("pending").GetInt32());
    }

    [Fact(DisplayName = "CORRECT-1/10: --supersedes retires exactly one pending correction")]
    public void Supersedes()
    {
        var id = InProgress();
        var first = Ok("boss", "correct", id, "--prompt", "First steer.");
        var firstId = first.GetProperty("correction_id").GetString()!;
        var second = Ok("boss", "correct", id, "--prompt", "Second steer.", "--supersedes", firstId);
        var secondId = second.GetProperty("correction_id").GetString()!;
        var list = Ok("operator", "correct", "list", id);
        Assert.Equal("superseded", list[0].GetProperty("state").GetString());
        Assert.Equal(secondId, list[0].GetProperty("superseded_by").GetString());
        Assert.Equal("pending", list[1].GetProperty("state").GetString());
        Fails("boss", "correct", id, "--prompt", "Third steer.", "--supersedes", firstId);
    }

    [Fact(DisplayName = "CORRECT-1/11: the prompt forms are exclusive and never blank")]
    public void PromptValidation()
    {
        var id = InProgress();
        Fails("boss", "correct", id, "--prompt", "x", "--prompt-file", Path.Combine(root, "correction.txt"));
        Fails("boss", "correct", id, "--prompt", "   ");
        Fails("boss", "correct", id);
        Fails("boss", "correct", id, "--prompt-file", Path.Combine(root, "missing.txt"));
        Assert.Equal(0, Ok("operator", "correct", "list", id).GetArrayLength());
    }

    /// <summary>A rejected ticket (report, review, reject verdict without a prompt).</summary>
    private string Rejected()
    {
        var id = InProgress();
        Ok("worker", "report", id, "--file", Path.Combine(root, "report.md"),
            "--claims", Path.Combine(root, "claims.json"));
        Ok("operator", "review", id);
        using (var provider = Provider())
        {
            if (!provider.GetRequiredService<MeOwVERsE.Nyajesty.Consultation.Application.HandoffService>()
                    .GetStatus(new TicketId(id), new("operator"), "audit-session").AuditReady)
            {
                HandoffFixture.SeedInputs(Connection, MewMew, new(id));
                HandoffFixture.Confirm(provider, root, new(id), new("operator"), "audit-session").GetAwaiter().GetResult();
            }
        }
        Ok("operator", "verdict", id, "--result", "reject", "--reason", "needs steering",
            "--model", "claude", "--session", "audit-session",
            "--reason-code", "missing_file", "--reason-location", "ghost.txt");
        Assert.Equal("rejected",
            Ok("operator", "show", id).GetProperty("ticket").GetProperty("status").GetString());
        return id;
    }

    [Fact(DisplayName = "CORRECT-1/12: a spawn delivers every pending correction in registration order")]
    public void SpawnDeliversAllPendingInOrder()
    {
        var id = Rejected();
        Ok("boss", "correct", id, "--prompt", "First steer.");
        Ok("auditor", "correct", id, "--prompt", "Second steer.");
        Ok("boss", "transition", id, "--to", "ready", "--reason", "reopen for the corrected run");
        var spawned = CallWithFreshSession("worker", "spawn", id);
        Assert.True(spawned.Code == 0, spawned.Json.ToString());

        var sessions = Ok("operator", "show", id).GetProperty("sessions");
        var session = sessions[sessions.GetArrayLength() - 1];
        using var provenance = JsonDocument.Parse(session.GetProperty("capture_provenance").GetString()!);
        var prompt = provenance.RootElement.GetProperty("Request").GetProperty("PromptReference").GetString()!;
        var firstAt = prompt.IndexOf("# Correction 1", StringComparison.Ordinal);
        var secondAt = prompt.IndexOf("# Correction 2", StringComparison.Ordinal);
        Assert.True(firstAt >= 0 && secondAt > firstAt, prompt);
        Assert.Contains("origin: manual by boss", prompt);
        Assert.Contains("origin: manual by auditor", prompt);
        Assert.True(prompt.IndexOf("First steer.", StringComparison.Ordinal) > firstAt);
        Assert.True(prompt.IndexOf("Second steer.", StringComparison.Ordinal) > secondAt);
        var counts = Ok("operator", "show", id).GetProperty("corrections");
        Assert.Equal(0, counts.GetProperty("pending").GetInt32());
        Assert.Equal(2, counts.GetProperty("delivered").GetInt32());
    }

    [Fact(DisplayName = "CORRECT-1/13: accepting a ticket closes its pending corrections as superseded")]
    public void AcceptClosesPending()
    {
        var id = InProgress();
        Ok("boss", "correct", id, "--prompt", "Steer before acceptance.");
        Ok("worker", "report", id, "--file", Path.Combine(root, "report.md"),
            "--claims", Path.Combine(root, "claims.json"));
        Ok("operator", "review", id);
        using (var provider = Provider())
        {
            if (!provider.GetRequiredService<MeOwVERsE.Nyajesty.Consultation.Application.HandoffService>()
                    .GetStatus(new TicketId(id), new("operator"), "audit-session").AuditReady)
            {
                HandoffFixture.SeedInputs(Connection, MewMew, new(id));
                HandoffFixture.Confirm(provider, root, new(id), new("operator"), "audit-session").GetAwaiter().GetResult();
            }
        }
        Ok("operator", "verdict", id, "--result", "accept", "--reason", "verified", "--model", "claude",
            "--session", "audit-session");
        Ok("boss", "accept", id);
        var list = Ok("operator", "correct", "list", id);
        var closed = Assert.Single(list.EnumerateArray());
        Assert.Equal("superseded", closed.GetProperty("state").GetString());
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }
}
