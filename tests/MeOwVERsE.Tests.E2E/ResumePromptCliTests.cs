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

/// <summary>PROMPT-1: the CLI resume path carries an operator instruction and a model override.</summary>
public sealed class ResumePromptCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-prompt1-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db }.ToString();

    public ResumePromptCliTests()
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

    /// <summary>A ticket whose worker attempt ended, ready to be resumed.</summary>
    private string Interrupted()
    {
        var id = Ok("operator", "register", "--title", "resume prompt", "--instruction", "instruction.md",
            "--assignee", "worker").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        Ok("worker", "spawn", id);
        Status(id, "in_progress");
        Ok("operator", "transition", id, "--to", "interrupted", "--reason", "operator needs a correction");
        Status(id, "interrupted");
        return id;
    }

    /// <summary>The context file the resume generated for the ticket.</summary>
    private string ContextReference(string id)
    {
        var directory = Path.Combine(MewMew, "Context", id);
        var files = Directory.GetFiles(directory, "resume-*.json");
        Assert.Single(files);
        return files[0];
    }

    private static JsonElement Context(string reference)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(reference));
        return document.RootElement.Clone();
    }

    [Fact(DisplayName = "PROMPT-1/1: --prompt lands verbatim in operator_instruction and the resume proceeds")]
    public void PromptLandsInTheContextAndTheResumeProceeds()
    {
        var id = Interrupted();
        const string instruction = "直した指示：テストを先に直せ\n二行目";
        var resumed = Ok("worker", "resume", id, "--prompt", instruction);
        Assert.Equal("resume", resumed.GetProperty("operation").GetString());
        Status(id, "in_progress");
        var context = Context(ContextReference(id));
        Assert.Equal(instruction, context.GetProperty("operator_instruction").GetString());
        // The recorded attempt keeps the context reference.
        var session = Show(id).GetProperty("sessions")[1];
        using var provenance = JsonDocument.Parse(session.GetProperty("capture_provenance").GetString()!);
        Assert.Equal(ContextReference(id), provenance.RootElement.GetProperty("Request").GetProperty("PromptReference").GetString());
    }

    [Fact(DisplayName = "PROMPT-1/2: without a prompt operator_instruction is null and the other fields are unchanged")]
    public void WithoutPromptTheContextKeepsTodaysShape()
    {
        var id = Interrupted();
        Ok("worker", "resume", id);
        var context = Context(ContextReference(id));
        Assert.Equal(JsonValueKind.Null, context.GetProperty("operator_instruction").ValueKind);
        Assert.Equal(id, context.GetProperty("ticket").GetString());
        Assert.Equal("instruction.md", context.GetProperty("instruction_ref").GetString());
        Assert.Equal(JsonValueKind.Array, context.GetProperty("reports").ValueKind);
        Assert.Equal(JsonValueKind.Array, context.GetProperty("rejections").ValueKind);
        Assert.True(context.TryGetProperty("failure_context", out _));
    }

    [Fact(DisplayName = "PROMPT-1/3: --prompt and --prompt-file together are an argument error")]
    public void PromptAndPromptFileAreMutuallyExclusive()
    {
        var id = Interrupted();
        var file = Path.Combine(root, "instruction.txt");
        File.WriteAllText(file, "from file");
        var error = Fails("worker", "resume", id, "--prompt", "inline", "--prompt-file", file);
        Assert.Contains("--prompt", error.GetProperty("message").GetString());
        Assert.Contains("--prompt-file", error.GetProperty("message").GetString());
        // No context file was written and nothing was launched.
        Assert.False(Directory.Exists(Path.Combine(MewMew, "Context", id)));
        Status(id, "interrupted");
    }

    [Theory(DisplayName = "PROMPT-1/3: a whitespace-only instruction is an argument error")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void WhitespaceOnlyPromptIsAnArgumentError(string prompt)
    {
        var id = Interrupted();
        Fails("worker", "resume", id, "--prompt", prompt);
        Assert.False(Directory.Exists(Path.Combine(MewMew, "Context", id)));
        Status(id, "interrupted");
    }

    [Fact(DisplayName = "PROMPT-1/3: a missing prompt file fails explicitly and writes no context file")]
    public void MissingPromptFileFailsWithoutWritingTheContextFile()
    {
        var id = Interrupted();
        var missing = Path.Combine(root, "absent.txt");
        var error = Fails("worker", "resume", id, "--prompt-file", missing);
        Assert.Contains("Prompt file could not be read", error.GetProperty("message").GetString());
        Assert.False(Directory.Exists(Path.Combine(MewMew, "Context", id)));
        Status(id, "interrupted");
    }

    [Fact(DisplayName = "PROMPT-1/3: a prompt file is read as UTF-8 text")]
    public void PromptFileIsReadAsUtf8Text()
    {
        var id = Interrupted();
        var file = Path.Combine(root, "instruction.txt");
        File.WriteAllText(file, "ファイルからの指示\n日本語");
        Ok("worker", "resume", id, "--prompt-file", file);
        Assert.Equal("ファイルからの指示\n日本語",
            Context(ContextReference(id)).GetProperty("operator_instruction").GetString());
    }

    [Fact(DisplayName = "PROMPT-1/4: an allowed model override reaches the new attempt")]
    public void AllowedModelOverrideReachesTheNewAttempt()
    {
        var id = Interrupted();
        var resumed = Ok("worker", "resume", id, "--model", "fake-model-secondary");
        Assert.Equal("fake-model-secondary", resumed.GetProperty("model").GetString());
        var session = Show(id).GetProperty("sessions")[1];
        Assert.Equal("fake-model-secondary", session.GetProperty("model").GetString());
    }

    [Fact(DisplayName = "PROMPT-1/5: a model outside the allowed models fails and launches nothing")]
    public void DisallowedModelOverrideFailsWithoutLaunching()
    {
        var id = Interrupted();
        var error = Fails("worker", "resume", id, "--model", "not-allowed-model");
        Assert.Equal("resume_model_not_allowed", error.GetProperty("code").GetString());
        Assert.Contains("not-allowed-model", error.GetProperty("message").GetString());
        Status(id, "interrupted");
        Assert.Single(Show(id).GetProperty("sessions").EnumerateArray());
    }

    [Fact(DisplayName = "PROMPT-1/9: the interrupted ticket reaches the fake worker with the instruction and completes")]
    public void ResumeWithPromptReachesTheWorkerAndCompletes()
    {
        var id = Interrupted();
        const string instruction = "直した指示：テストを先に直せ";
        var capture = Path.Combine(root, "resume-prompt.txt");
        var wrapper = Path.Combine(root, "capture.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        File.WriteAllText(wrapper, $"#!/bin/sh\nprevious=\nfor arg do\n  if [ \"$previous\" = --prompt ]; then printf '%s' \"$arg\" > '{capture}'; fi\n  previous=$arg\ndone\nexec '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Ok("worker", "resume", id, "--prompt", instruction, "--fake-script", wrapper);
        // The worker received the instruction as readable prompt content.
        var delivered = File.ReadAllText(capture);
        Assert.Contains(instruction, delivered);
        Assert.DoesNotContain("\"prompt\":\"", delivered);
        Status(id, "in_progress");
        var session = Show(id).GetProperty("sessions")[1];
        Assert.Equal("succeeded", session.GetProperty("outcome").GetString());
    }

    [Fact(DisplayName = "PROMPT-1/9: a plain resume without --prompt still works exactly as before")]
    public void PlainResumeStillWorksWithoutAPrompt()
    {
        var id = Interrupted();
        var original = Ok("worker", "show", id).GetProperty("sessions")[0].GetProperty("external_session_id").GetString();
        var resumed = Ok("worker", "resume", id);
        Assert.Equal(original, resumed.GetProperty("external_session_id").GetString());
        Status(id, "in_progress");
        var attempts = Show(id).GetProperty("sessions");
        Assert.Equal(2, attempts.GetArrayLength());
        Assert.Equal(attempts[0].GetProperty("external_session_pk").GetString(),
            attempts[1].GetProperty("external_session_pk").GetString());
        // The context file still carries the rejection reasons; only the instruction is absent.
        Assert.Equal(JsonValueKind.Null, Context(ContextReference(id)).GetProperty("operator_instruction").ValueKind);
    }

    public void Dispose() => Directory.Delete(root, true);
}
