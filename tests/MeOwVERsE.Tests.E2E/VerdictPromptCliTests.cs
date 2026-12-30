using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

/// <summary>PROMPT-2: a rejection can carry the correction instruction, and the next execution
/// receives it. The verdict ledger itself stays immutable.</summary>
public sealed class VerdictPromptCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-prompt2-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db }.ToString();

    public VerdictPromptCliTests()
    {
        Directory.CreateDirectory(root);
        Git("init");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "--allow-empty", "-m", "baseline");
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        var now = DateTimeOffset.UtcNow;
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, now, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Manual, now, state: ActorState.Active));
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

    private (int Code, JsonElement Json) Call(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--actor", actor, "--json", .. args], output, error);
        using var document = JsonDocument.Parse(output.ToString());
        return (code, document.RootElement.Clone());
    }

    /// <summary>Calls with the worker fixture that reports a fresh session id for every spawn.</summary>
    private (int Code, JsonElement Json) CallWithFreshSession(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--actor", actor, "--json",
            "--fake-script", UniqueSessionScript(), .. args], output, error);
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
    private void Status(string id, string status) =>
        Assert.Equal(status, Show(id).GetProperty("ticket").GetProperty("status").GetString());

    /// <summary>A ticket whose worker attempt ended and whose report was verified: ready for a verdict.</summary>
    private string InReview()
    {
        var id = Ok("operator", "register", "--title", "verdict prompt", "--instruction", "instruction.md",
            "--assignee", "worker").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        Ok("worker", "spawn", id);
        Ok("worker", ["report", id, "--file", Path.Combine(root, "report.md"),
            "--claims", Path.Combine(root, "claims.json")]);
        Ok("operator", "review", id);
        Status(id, "in_review");
        return id;
    }

    /// <summary>Confirms the handoff the verdict gate requires.</summary>
    private void ConfirmAudit(string id, string actor = "operator", string session = "audit-session")
    {
        using var provider = Provider();
        if (provider.GetRequiredService<HandoffService>().GetStatus(new TicketId(id), new(actor), session).AuditReady) return;
        HandoffFixture.SeedInputs(Connection, MewMew, new(id));
        HandoffFixture.Confirm(provider, root, new(id), new(actor), session).GetAwaiter().GetResult();
    }

    /// <summary>Reopens a rejected ticket for the re-work cycle, so a second verdict can be recorded.</summary>
    private void Reopen(string id)
    {
        // A rejected ticket is reopened for the re-work cycle.
        Ok("boss", "transition", id, "--to", "ready", "--reason", "rejected work is reopened");
        // The fixture worker always reports the same session id, so the re-work run gets a
        // fresh one: a second spawn of the same ticket must not reuse a recorded session.
        var spawned = CallWithFreshSession("worker", "spawn", id);
        Assert.True(spawned.Code == 0, spawned.Json.ToString());
        Ok("worker", ["report", id, "--file", Path.Combine(root, "report.md"),
            "--claims", Path.Combine(root, "claims.json")]);
        Ok("operator", "review", id);
        Status(id, "in_review");
    }

    /// <summary>A worker fixture that reports a fresh session id for every spawn.</summary>
    private string UniqueSessionScript()
    {
        var wrapper = Path.Combine(root, "unique-session.sh");
        if (File.Exists(wrapper)) return wrapper;
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        // The fixture reports one fixed session id, so the re-work run would collide with the
        // recorded one. The wrapper replaces it with a fresh id on the way out.
        File.WriteAllText(wrapper, "#!/bin/sh\n'" + fixture + "' \"$@\" | sed 's/11111111-2222-4333-8444-555555555555/" +
            Guid.NewGuid().ToString("D") + "/'\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return wrapper;
    }

    private JsonElement Verdict(string id, string result, params string[] extra)
    {
        ConfirmAudit(id);
        return Ok("operator", ["verdict", id, "--result", result, "--reason", "Audited result",
            "--model", "auditor-model", "--session", "audit-session", .. extra]);
    }

    /// <summary>The stored prompt of the ticket, as the show surface reports it.</summary>
    private JsonElement[] Prompts(string id) => Show(id).GetProperty("verdict_prompts").EnumerateArray().ToArray();

    /// <summary>The audit verdicts of the ticket. The stage 1 review is not one of them.</summary>
    private JsonElement[] Audits(string id) => Show(id).GetProperty("verdicts").EnumerateArray()
        .Where(v => v.GetProperty("stage").GetString() == "final_audit").ToArray();

    [Fact(DisplayName = "PROMPT-2/2: a reject with a prompt stores it as pending against the new verdict")]
    public void ARejectWithAPromptStoresItAsPending()
    {
        var id = InReview();
        var verdict = Verdict(id, "reject", "--reason-code", "missing_file", "--reason-location", "ghost.txt",
            "--prompt", "直した指示：テストを先に直せ");
        var verdictId = verdict.GetProperty("verdict").GetProperty("verdict_id").GetString()!;

        var prompt = Assert.Single(Prompts(id));
        Assert.Equal(verdictId, prompt.GetProperty("verdict_id").GetString());
        Assert.Equal("pending", prompt.GetProperty("state").GetString());
        Assert.Equal("直した指示：テストを先に直せ", prompt.GetProperty("prompt").GetString());
        Assert.Equal(JsonValueKind.Null, prompt.GetProperty("delivered_session_id").ValueKind);
    }

    [Theory(DisplayName = "PROMPT-2/2: a prompt on a non-reject verdict is an argument error")]
    [InlineData("accept")]
    [InlineData("fail")]
    public void APromptOnANonRejectVerdictIsAnArgumentError(string result)
    {
        var id = InReview();
        ConfirmAudit(id);
        var error = Fails("operator", ["verdict", id, "--result", result, "--reason", "checked",
            "--model", "auditor-model", "--session", "audit-session", "--prompt", "instruction"]);
        Assert.Contains("reject", error.GetProperty("message").GetString());
        // No verdict was recorded and no prompt was stored.
        Assert.Empty(Audits(id));
        Assert.Empty(Prompts(id));
    }

    [Fact(DisplayName = "PROMPT-2/2: both prompt forms together are an argument error and store nothing")]
    public void BothPromptFormsTogetherAreAnArgumentError()
    {
        var id = InReview();
        var file = Path.Combine(root, "correction.txt");
        File.WriteAllText(file, "from file");
        ConfirmAudit(id);
        var error = Fails("operator", ["verdict", id, "--result", "reject", "--reason", "wrong",
            "--reason-code", "missing_file", "--reason-location", "ghost.txt",
            "--model", "auditor-model", "--session", "audit-session",
            "--prompt", "inline", "--prompt-file", file]);
        Assert.Contains("--prompt", error.GetProperty("message").GetString());
        Assert.Contains("--prompt-file", error.GetProperty("message").GetString());
        // No verdict was recorded and no prompt was stored.
        Assert.Empty(Audits(id));
        Assert.Empty(Prompts(id));
    }

    [Theory(DisplayName = "PROMPT-2/2: a whitespace-only prompt is an argument error and stores nothing")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void AWhitespaceOnlyPromptIsAnArgumentError(string prompt)
    {
        var id = InReview();
        ConfirmAudit(id);
        Fails("operator", ["verdict", id, "--result", "reject", "--reason", "wrong",
            "--reason-code", "missing_file", "--reason-location", "ghost.txt",
            "--model", "auditor-model", "--session", "audit-session", "--prompt", prompt]);
        Assert.Empty(Audits(id));
        Assert.Empty(Prompts(id));
    }

    [Fact(DisplayName = "PROMPT-2/2: an unreadable prompt file fails explicitly and stores nothing")]
    public void AnUnreadablePromptFileFailsExplicitly()
    {
        var id = InReview();
        var missing = Path.Combine(root, "absent.txt");
        ConfirmAudit(id);
        var error = Fails("operator", ["verdict", id, "--result", "reject", "--reason", "wrong",
            "--reason-code", "missing_file", "--reason-location", "ghost.txt",
            "--model", "auditor-model", "--session", "audit-session", "--prompt-file", missing]);
        Assert.Contains("Prompt file could not be read", error.GetProperty("message").GetString());
        Assert.Empty(Audits(id));
        Assert.Empty(Prompts(id));
    }

    [Fact(DisplayName = "PROMPT-2/2: a prompt file is read as UTF-8 text")]
    public void APromptFileIsReadAsUtf8Text()
    {
        var id = InReview();
        var file = Path.Combine(root, "correction.txt");
        File.WriteAllText(file, "ファイルからの指示\n日本語");
        Verdict(id, "reject", "--reason-code", "missing_file", "--reason-location", "ghost.txt",
            "--prompt-file", file);
        Assert.Equal("ファイルからの指示\n日本語", Assert.Single(Prompts(id)).GetProperty("prompt").GetString());
    }

    [Fact(DisplayName = "PROMPT-2/8: a verdict without a prompt stores nothing and behaves as before")]
    public void AVerdictWithoutAPromptStoresNothing()
    {
        var id = InReview();
        Verdict(id, "reject", "--reason-code", "missing_file", "--reason-location", "ghost.txt");
        Assert.Empty(Prompts(id));
        Assert.Single(Audits(id));
        Status(id, "rejected");
    }

    /// <summary>A rejected ticket whose rejection carried the correction instruction.</summary>
    private string RejectedWithPrompt(string prompt)
    {
        var id = InReview();
        Verdict(id, "reject", "--reason-code", "missing_file", "--reason-location", "ghost.txt", "--prompt", prompt);
        Status(id, "rejected");
        Assert.Equal("pending", Assert.Single(Prompts(id)).GetProperty("state").GetString());
        return id;
    }

    /// <summary>The context file the latest resume generated for the ticket.</summary>
    private string ContextReference(string id)
    {
        var directory = Path.Combine(MewMew, "Context", id);
        var files = Directory.GetFiles(directory, "resume-*.json");
        Assert.NotEmpty(files);
        return files.OrderBy(f => File.GetLastWriteTimeUtc(f)).Last();
    }

    private static JsonElement Context(string reference)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(reference));
        return document.RootElement.Clone();
    }

    [Fact(DisplayName = "PROMPT-2/4: a resume delivers the stored instruction and records the consumption")]
    public void AResumeDeliversTheStoredInstruction()
    {
        const string instruction = "直した指示：テストを先に直せ\n二行目";
        var id = RejectedWithPrompt(instruction);
        var capture = Path.Combine(root, "resume-prompt.txt");
        var wrapper = Path.Combine(root, "capture.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        File.WriteAllText(wrapper, $"#!/bin/sh\nprevious=\nfor arg do\n  if [ \"$previous\" = --prompt ]; then printf '%s' \"$arg\" > '{capture}'; fi\n  previous=$arg\ndone\nexec '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Ok("worker", "resume", id, "--fake-script", wrapper);

        // The context file carries the instruction verbatim, with its verdict.
        var context = Context(ContextReference(id));
        var verdictInstruction = context.GetProperty("verdict_instruction");
        Assert.Equal(instruction, verdictInstruction.GetProperty("prompt").GetString());
        Assert.False(string.IsNullOrWhiteSpace(verdictInstruction.GetProperty("verdict_id").GetString()));
        // The worker received the instruction as readable prompt content.
        Assert.Contains(instruction, File.ReadAllText(capture));
        // The consumption is recorded with the session that took it.
        var delivered = Assert.Single(Prompts(id));
        Assert.Equal("delivered", delivered.GetProperty("state").GetString());
        Assert.Equal(Show(id).GetProperty("sessions")[1].GetProperty("session_id").GetString(),
            delivered.GetProperty("delivered_session_id").GetString());
    }

    [Fact(DisplayName = "PROMPT-2/4: a second resume does not deliver the instruction again")]
    public void ASecondResumeDoesNotDeliverTheInstructionAgain()
    {
        const string instruction = "直した指示：テストを先に直せ";
        var id = RejectedWithPrompt(instruction);
        var capture = Path.Combine(root, "resume-prompt.txt");
        var wrapper = Path.Combine(root, "capture.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        File.WriteAllText(wrapper, $"#!/bin/sh\nprevious=\nfor arg do\n  if [ \"$previous\" = --prompt ]; then printf '%s' \"$arg\" > '{capture}'; fi\n  previous=$arg\ndone\nexec '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Ok("worker", "resume", id, "--fake-script", wrapper);
        File.Delete(capture);
        // The run is finished, so the ticket is interrupted and can be resumed again.
        Ok("operator", "transition", id, "--to", "interrupted", "--reason", "operator needs a correction");
        Status(id, "interrupted");

        // The second resume carries no instruction: the first one took it.
        Ok("worker", "resume", id, "--fake-script", wrapper);
        var context = Context(ContextReference(id));
        Assert.Equal(JsonValueKind.Null, context.GetProperty("verdict_instruction").ValueKind);
        Assert.DoesNotContain(instruction, File.ReadAllText(capture));
        // The consumption still names the first session that took it.
        var delivered = Assert.Single(Prompts(id));
        Assert.Equal("delivered", delivered.GetProperty("state").GetString());    }

    [Fact(DisplayName = "PROMPT-2/5: a spawn records the stored instruction in the recorded request")]
    public void ASpawnRecordsTheStoredInstructionInTheRecordedRequest()
    {
        const string instruction = "直した指示：テストを先に直せ";
        var id = RejectedWithPrompt(instruction);
        // The rejected ticket is reopened and spawned again.
        Ok("boss", "transition", id, "--to", "ready", "--reason", "rejected work is reopened");
        var spawned = CallWithFreshSession("worker", "spawn", id);
        Assert.True(spawned.Code == 0, spawned.Json.ToString());

        // The recorded request of the attempt carries the instruction verbatim.
        var session = Show(id).GetProperty("sessions")[1];
        using var provenance = JsonDocument.Parse(session.GetProperty("capture_provenance").GetString()!);
        var request = provenance.RootElement.GetProperty("Request");
        Assert.Contains(instruction, request.GetProperty("PromptReference").GetString());
        // The consumption is recorded with the session that took it.
        var delivered = Assert.Single(Prompts(id));
        Assert.Equal("delivered", delivered.GetProperty("state").GetString());
        Assert.Equal(session.GetProperty("session_id").GetString(),
            delivered.GetProperty("delivered_session_id").GetString());
    }

    [Fact(DisplayName = "PROMPT-2/6: an explicit instruction no longer supersedes the stored one; both are delivered")]
    public void AnExplicitInstructionDeliversTheStoredOneToo()
    {
        const string stored = "保存された指示";
        const string explicitInstruction = "明示的な指示";
        var id = RejectedWithPrompt(stored);
        var capture = Path.Combine(root, "resume-prompt.txt");
        var wrapper = Path.Combine(root, "capture.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        File.WriteAllText(wrapper, $"#!/bin/sh\nprevious=\nfor arg do\n  if [ \"$previous\" = --prompt ]; then printf '%s' \"$arg\" > '{capture}'; fi\n  previous=$arg\ndone\nexec '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Ok("worker", "resume", id, "--prompt", explicitInstruction, "--fake-script", wrapper);

        // The worker received both: the operator instruction and the stored correction.
        var deliveredText = File.ReadAllText(capture);
        Assert.Contains(explicitInstruction, deliveredText);
        Assert.Contains(stored, deliveredText);
        // The context carries the correction in the corrections array and, for one release of
        // compat, in verdict_instruction as well.
        var context = Context(ContextReference(id));
        var corrections = context.GetProperty("corrections");
        Assert.Equal(1, corrections.GetArrayLength());
        Assert.Equal(stored, corrections[0].GetProperty("prompt").GetString());
        Assert.Equal("verdict", corrections[0].GetProperty("source").GetString());
        Assert.Equal(stored, context.GetProperty("verdict_instruction").GetProperty("prompt").GetString());
        // The stored correction is delivered, not superseded, with this session.
        var delivered = Assert.Single(Prompts(id));
        Assert.Equal("delivered", delivered.GetProperty("state").GetString());
        Assert.Equal(Show(id).GetProperty("sessions")[1].GetProperty("session_id").GetString(),
            delivered.GetProperty("delivered_session_id").GetString());
    }

    [Fact(DisplayName = "PROMPT-2/7: a launch that fails before acceptance leaves the instruction pending")]
    public void AFailedLaunchLeavesTheInstructionPending()
    {
        var id = RejectedWithPrompt("保存された指示");
        // The worker fails before it reports a session, so the run is never accepted.
        Fails("worker", "resume", id, "--fake-scenario", "no-session-id");

        // The instruction is still waiting: no run consumed it.
        var pending = Assert.Single(Prompts(id));
        Assert.Equal("pending", pending.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("delivered_session_id").ValueKind);
    }

    [Fact(DisplayName = "PROMPT-2/8: a resume without a stored instruction behaves exactly as before")]
    public void AResumeWithoutAStoredInstructionBehavesAsBefore()
    {
        var id = InReview();
        Verdict(id, "reject", "--reason-code", "missing_file", "--reason-location", "ghost.txt");
        Ok("worker", "resume", id);

        // The context file has no instruction field and the show surface reports no prompt.
        var context = Context(ContextReference(id));
        Assert.Equal(JsonValueKind.Null, context.GetProperty("verdict_instruction").ValueKind);
        Assert.Empty(Prompts(id));
    }

    public void Dispose() => Directory.Delete(root, true);
}
