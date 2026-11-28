using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>PROMPT-1: the resume path carries a model override and delivers readable prompt content.</summary>
public sealed class ResumePromptTests : IAsyncDisposable
{
    private static readonly ActorId Worker = new("fake-worker");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private readonly string root = Path.Combine(Path.GetTempPath(), "resume-prompt-" + Guid.NewGuid().ToString("N"));
    private readonly string databasePath = Path.Combine(Path.GetTempPath(), "resume-prompt-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly ServiceProvider provider;
    private RecordingAdapter adapter = null!;

    public ResumePromptTests()
    {
        Directory.CreateDirectory(root);
        Git("init", "--quiet");
        Git("config", "user.email", "test@example.invalid");
        Git("config", "user.name", "KKT test");
        File.WriteAllText(Path.Combine(root, "file.txt"), "initial\n");
        Git("add", "file.txt");
        Git("-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "initial");
        var connection = "Data Source=" + databasePath + ";Pooling=False";
        var services = new ServiceCollection();
        services.AddTicketingSqlite(connection).AddRegistrySqlite(connection);
        services.AddAgentDispatchSqlite(connection, new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh"), "success"));
        // The adapter is the seam the supervisor dispatches through; the test observes what it received.
        services.AddSingleton<IWorkerAdapterResolver>(p =>
        {
            adapter = new RecordingAdapter(p.GetRequiredService<FakeWorkerAdapter>());
            return new WorkerAdapterResolver(new Dictionary<CliKind, IWorkerAdapter> { [CliKind.Fake] = adapter });
        });
        provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<RegistryService>();
        registry.RegisterActor(new(Worker, "Fake", ActorKind.Cli, DateTimeOffset.UtcNow,
            CliKind.Fake, "fake-cli.sh", "probe",
            new ProbeResult(CliKind.Fake, "1.0.0", "valid", ["fake-model", "fake-model-secondary"],
                DateTimeOffset.UtcNow, "fixture"), state: ActorState.Active));
    }

    private TicketingService Ticketing => provider.GetRequiredService<TicketingService>();
    private ISessionRepository Sessions => provider.GetRequiredService<ISessionRepository>();
    private ExecutionSupervisor Supervisor => provider.GetRequiredService<ExecutionSupervisor>();

    private TicketId Ready()
    {
        var id = Ticketing.RegisterTicket("resume", Worker, assignee: Worker, instructionRef: "instruction.md").Value!.Id;
        Assert.True(Ticketing.Transition(id, TicketStatus.Ready, Worker).Success);
        return id;
    }

    private void Git(params string[] args)
    {
        var info = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, stderr.GetAwaiter().GetResult());
    }

    /// <summary>Runs a recorded attempt so a resume has a session to continue.</summary>
    private async Task<(TicketId Id, string SessionId)> Interrupted()
    {
        var id = Ready();
        var started = await Supervisor.StartExecution(id, Worker,
            new(id.Value, "instruction.md", root, "workspace-write", "fake-model", "original prompt")).WaitAsync(Timeout);
        Assert.True(started.Succeeded, started.Error?.Code + ": " + started.Error?.Message);
        await started.Completion!.WaitAsync(Timeout);
        var interrupted = Ticketing.Transition(id, TicketStatus.Interrupted, Worker, "test interruption");
        Assert.True(interrupted.Success, interrupted.Error);
        return (id, started.Session!.ExternalSessionId);
    }

    /// <summary>Writes a context file the resume delivers to the worker.</summary>
    private string ContextFile(TicketId id, string? operatorInstruction)
    {
        var directory = Path.Combine(root, "MewMew", "Context", id.Value);
        Directory.CreateDirectory(directory);
        var reference = Path.Combine(directory, $"resume-{Guid.NewGuid():N}.json");
        File.WriteAllText(reference, JsonSerializer.Serialize(new
        {
            ticket = id.Value,
            instruction_ref = "instruction.md",
            reports = Array.Empty<object>(),
            failure_context = (string?)null,
            rejections = Array.Empty<object>(),
            operator_instruction = operatorInstruction
        }));
        return reference;
    }

    [Fact(DisplayName = "PROMPT-1/4: an allowed model override reaches the adapter and the new attempt")]
    public async Task AllowedModelOverrideReachesTheAdapterAndTheAttempt()
    {
        var (id, _) = await Interrupted();
        var reference = ContextFile(id, null);
        var resumed = await Supervisor.ResumeExecution(id, Worker, promptReference: reference,
            modelOverride: "fake-model-secondary").WaitAsync(Timeout);
        Assert.True(resumed.Succeeded);
        Assert.Equal("fake-model-secondary", adapter.LastResume!.Model);
        Assert.Equal("fake-model-secondary", resumed.Session!.Model);
        // The new attempt's session record shows the model actually used.
        var attempts = Sessions.GetByTicket(id);
        Assert.Equal("fake-model-secondary", attempts[^1].Model);
        using var provenance = JsonDocument.Parse(attempts[^1].CaptureProvenance);
        Assert.Equal("fake-model-secondary", provenance.RootElement.GetProperty("Request").GetProperty("Model").GetString());
    }

    [Fact(DisplayName = "PROMPT-1/4: without an override the recorded model stays in force")]
    public async Task WithoutOverrideTheRecordedModelIsKept()
    {
        var (id, _) = await Interrupted();
        var reference = ContextFile(id, null);
        var resumed = await Supervisor.ResumeExecution(id, Worker, promptReference: reference).WaitAsync(Timeout);
        Assert.True(resumed.Succeeded);
        Assert.Equal("fake-model", adapter.LastResume!.Model);
        Assert.Equal("fake-model", resumed.Session!.Model);
    }

    [Fact(DisplayName = "PROMPT-1/5: a model outside the allowed models fails and launches nothing")]
    public async Task DisallowedModelOverrideFailsWithoutLaunching()
    {
        var (id, _) = await Interrupted();
        var reference = ContextFile(id, null);
        var result = await Supervisor.ResumeExecution(id, Worker, promptReference: reference,
            modelOverride: "not-allowed-model").WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal("resume_model_not_allowed", result.Error!.Code);
        Assert.Equal(0, adapter.ResumeCalls);
        Assert.Single(Sessions.GetByTicket(id));
        Assert.Equal(TicketStatus.Interrupted, provider.GetRequiredService<ITicketRepository>().Get(id)!.Status);
    }

    [Fact(DisplayName = "PROMPT-1/6: replaying an intent with a different model override is a mismatch")]
    public async Task IntentReplayWithAnotherModelOverrideIsAMismatch()
    {
        var (id, _) = await Interrupted();
        const string intent = "stable-resume-intent";
        var reference = ContextFile(id, null);
        var first = await Supervisor.ResumeExecution(id, Worker, promptReference: reference,
            intentId: intent, modelOverride: "fake-model").WaitAsync(Timeout);
        Assert.True(first.Succeeded);
        var replay = await Supervisor.ResumeExecution(id, Worker, promptReference: reference,
            intentId: intent, modelOverride: "fake-model-secondary").WaitAsync(Timeout);
        Assert.False(replay.Succeeded);
        Assert.Equal("intent_request_mismatch", replay.Error!.Code);
        // The same override replays the recorded attempt instead of dispatching again.
        var same = await Supervisor.ResumeExecution(id, Worker, promptReference: reference,
            intentId: intent, modelOverride: "fake-model").WaitAsync(Timeout);
        Assert.True(same.Succeeded);
        Assert.Equal(first.Session!.SessionId, same.Session!.SessionId);
        Assert.Equal(1, adapter.ResumeCalls);
    }

    [Fact(DisplayName = "PROMPT-1/6: an intent recorded with an override rejects a replay with another one")]
    public async Task IntentRecordedWithAnOverrideRejectsAnotherOverride()
    {
        var (id, _) = await Interrupted();
        const string intent = "override-resume-intent";
        var reference = ContextFile(id, null);
        var first = await Supervisor.ResumeExecution(id, Worker, promptReference: reference,
            intentId: intent, modelOverride: "fake-model-secondary").WaitAsync(Timeout);
        Assert.True(first.Succeeded);
        // Another override names another model, so the intent stays bound to the recorded one.
        var replay = await Supervisor.ResumeExecution(id, Worker, promptReference: reference, intentId: intent,
            modelOverride: "fake-model").WaitAsync(Timeout);
        Assert.False(replay.Succeeded);
        Assert.Equal("intent_request_mismatch", replay.Error!.Code);
        Assert.Equal(1, adapter.ResumeCalls);
    }

    [Fact(DisplayName = "PROMPT-1/5: the operator instruction reaches the worker as readable prompt content")]
    public async Task TheOperatorInstructionReachesTheWorkerAsReadableContent()
    {
        var (id, _) = await Interrupted();
        const string instruction = "直した指示：テストを先に直せ";
        var reference = ContextFile(id, instruction);
        var resumed = await Supervisor.ResumeExecution(id, Worker, promptReference: reference).WaitAsync(Timeout);
        Assert.True(resumed.Succeeded);
        // The worker reads the context content, not a bare path to it.
        Assert.Contains(instruction, adapter.LastResume!.PromptContent);
        Assert.Equal(reference, adapter.LastResume.PromptReference);
    }

    private sealed class RecordingAdapter(IWorkerAdapter inner) : IWorkerAdapter
    {
        public int ResumeCalls { get; private set; }
        public ResumeRequest? LastResume { get; private set; }
        public Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
            inner.ProbeAsync(cancellationToken);
        public Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default) =>
            inner.SpawnAsync(request, cancellationToken);
        public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default)
        {
            ResumeCalls++;
            LastResume = request;
            return inner.ResumeAsync(request, cancellationToken);
        }
        public Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default) =>
            inner.InterruptAsync(sessionRef, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await provider.DisposeAsync();
        Directory.Delete(root, true);
        File.Delete(databasePath);
    }
}
