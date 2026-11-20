using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Microsoft.Extensions.DependencyInjection;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class OpenCodeWorkerAdapterTests : IDisposable
{
    private const string Id = "ses_12345678901234567890123456";
    private readonly string directory = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "KKT-0302 " + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    public OpenCodeWorkerAdapterTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);
    private SpawnRequest Spawn(string model = "test/model") => new("KKT-0302", "instructions.md", directory,
        "workspace-write", model, "--prompt 'quoted' $() `literal` 日本語\\ \"double\"\t\n.txt\n");
    private ResumeRequest Resume(string id = Id) => new(id, directory, "read-only", "test/model", "remember context");
    private OpenCodeWorkerAdapter Adapter(string scenario = "success")
    {
        var script = Path.Combine(directory, Guid.NewGuid() + ".sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "opencode-cli.py");
        File.WriteAllText(script, $"#!/bin/sh\nexport KKT_OPENCODE_SCENARIO='{scenario}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new(script);
    }

    [Fact(DisplayName = "T-ADP01 OpenCode: verbatim prompt, explicit model, JSONL ID, closed stdin")]
    public async Task SpawnPreservesArgumentsAndCapturesId()
    {
        await using var adapter = Adapter();
        var request = Spawn();
        var result = await adapter.SpawnAsync(request).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Equal(Id, result.SessionId);
        Assert.NotNull(result.StartedAt);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        using var json = JsonDocument.Parse(completion.StandardOutput[0]);
        Assert.Equal(new[] { "run", "--format", "json", "--model", request.Model, "--", request.PromptReference },
            json.RootElement.GetProperty("args").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(Path.GetFullPath(directory), json.RootElement.GetProperty("cwd").GetString());
    }

    [Theory(DisplayName = "T-ADP01 OpenCode: never infer an ID")]
    [InlineData("no-session-id")]
    [InlineData("garbled-session-id")]
    public async Task MissingOrInvalidIdFails(string scenario)
    {
        await using var adapter = Adapter(scenario);
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Null(result.SessionId);
        Assert.Null(result.StartedAt);
        Assert.Null(result.Completion);
        Assert.Equal(ErrorKind.unknown, result.Error!.Kind);
    }

    [Fact(DisplayName = "T-ADP02 OpenCode: resume exactly the recorded ID and explicit model")]
    public async Task ResumeUsesRecordedIdOnly()
    {
        await using var adapter = Adapter();
        var result = await adapter.ResumeAsync(Resume()).WaitAsync(Timeout);
        Assert.Equal(Id, result.SessionId);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        using var json = JsonDocument.Parse(completion.StandardOutput[0]);
        Assert.Equal(new[] { "run", "--format", "json", "--model", "test/model", "-s", Id, "--", "remember context" },
            json.RootElement.GetProperty("args").EnumerateArray().Select(a => a.GetString()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("broken")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task InvalidRecordedIdsFailBeforeLaunch(string id)
    {
        await using var adapter = new OpenCodeWorkerAdapter("/missing/executable");
        Assert.Equal("invalid_session_id", (await adapter.ResumeAsync(Resume(id))).Error!.Code);
    }

    [Fact]
    public async Task DifferentSessionCannotBeResumed()
    {
        await using var adapter = Adapter("different-session");
        var result = await adapter.ResumeAsync(Resume()).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal("invalid_session_event", result.Error!.Code);
    }

    [Theory(DisplayName = "T-ADP03 OpenCode: classify all failure kinds from both streams and exit")]
    [InlineData("auth-error", ErrorKind.auth)]
    [InlineData("quota-exceeded", ErrorKind.quota)]
    [InlineData("context-exceeded", ErrorKind.context)]
    [InlineData("model-unavailable", ErrorKind.model_unavailable)]
    [InlineData("network-error", ErrorKind.network)]
    [InlineData("sandbox-error", ErrorKind.sandbox)]
    [InlineData("unknown-crash", ErrorKind.unknown)]
    public async Task ClassifiesFailures(string scenario, ErrorKind kind)
    {
        await using var adapter = Adapter(scenario);
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal(kind, result.Error!.Kind);
        Assert.NotEmpty(Assert.IsType<string>(result.Error.Details));
    }

    [Fact(DisplayName = "T-ADP04 OpenCode: runtime version, ANSI auth and model slugs snapshot")]
    public async Task ProbeProvidesSharedSnapshot()
    {
        await using var adapter = Adapter();
        var probe = await adapter.ProbeAsync().WaitAsync(Timeout);
        Assert.Null(probe.Error);
        Assert.Equal(CliKind.OpenCode, probe.CliKind);
        Assert.Equal("1.19.5", probe.Version);
        Assert.True(probe.IsAuthenticated);
        Assert.Equal(new[] { "test/model", "test/secondary" }, probe.Models);
        Assert.Contains("OpenCode Go", probe.RawSummary);
        Assert.InRange(probe.ProbedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(probe));
        Assert.Equal(new[] { "authStatus", "cliKind", "models", "probedAt", "rawSummary", "version" },
            json.RootElement.EnumerateObject().Select(p => p.Name).Order());
    }

    [Theory]
    [InlineData("auth-error", ErrorKind.auth)]
    [InlineData("malformed-probe", ErrorKind.unknown)]
    public async Task FailedProbeRetainsError(string scenario, ErrorKind kind)
    {
        await using var adapter = Adapter(scenario);
        var probe = await adapter.ProbeAsync().WaitAsync(Timeout);
        Assert.Equal(kind, probe.Error!.Kind);
        if (kind == ErrorKind.auth) Assert.False(probe.IsAuthenticated);
    }

    [Fact(DisplayName = "T-ADP05 OpenCode: requested model unavailable, no fallback")]
    public async Task ModelNeverFallsBack()
    {
        await using var adapter = Adapter();
        var result = await adapter.SpawnAsync(Spawn("nonexistent-model")).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal(ErrorKind.model_unavailable, result.Error!.Kind);
    }

    [Fact]
    public async Task InterruptReapsProcessAndDuplicateDoesNotKillOriginal()
    {
        await using var adapter = Adapter("interruptible");
        var original = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(original.Succeeded);
        var duplicate = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.Equal("session_already_running", duplicate.Error!.Code);
        Assert.False(original.Completion!.IsCompleted);
        Assert.True((await adapter.InterruptAsync(Id).WaitAsync(Timeout)).Succeeded);
        Assert.True((await original.Completion).Interrupted);
        Assert.False((await adapter.InterruptAsync(Id)).Succeeded);
    }

    [Fact]
    public async Task CancellationReapsProcess()
    {
        await using var adapter = Adapter("interruptible");
        using var cancellation = new CancellationTokenSource();
        var result = await adapter.SpawnAsync(Spawn(), cancellation.Token).WaitAsync(Timeout);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.Completion!.WaitAsync(Timeout));
        Assert.False((await adapter.InterruptAsync(Id)).Succeeded);
    }

    [Fact]
    public async Task DisposeReapsProcess()
    {
        var adapter = Adapter("interruptible");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        await adapter.DisposeAsync().AsTask().WaitAsync(Timeout);
        Assert.True((await result.Completion!).Interrupted);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => adapter.SpawnAsync(Spawn()));
    }

    [Fact]
    public async Task CancellationBeforeCaptureReapsPendingProcess()
    {
        await using var adapter = Adapter("pending");
        using var cancellation = new CancellationTokenSource();
        var spawn = adapter.SpawnAsync(Spawn(), cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => spawn.WaitAsync(Timeout));
    }

    [Fact]
    public async Task DisposeBeforeCaptureReapsPendingProcess()
    {
        var adapter = Adapter("pending");
        var spawn = adapter.SpawnAsync(Spawn());
        await adapter.DisposeAsync().AsTask().WaitAsync(Timeout);
        Assert.False((await spawn.WaitAsync(Timeout)).Succeeded);
    }

    [Fact]
    public async Task DualStreamsAreFullyDrained()
    {
        await using var adapter = Adapter("dual-stream");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Contains("stdout 2999", completion.StandardOutput);
        Assert.Contains("stderr 2999", completion.StandardError);
    }

    [Fact]
    public async Task FailureAfterCaptureBelongsToCompletion()
    {
        await using var adapter = Adapter("late-failure");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Equal(ErrorKind.network, (await result.Completion!.WaitAsync(Timeout)).Error!.Kind);
    }

    [Fact]
    public async Task MissingExecutableReturnsOperationalFailures()
    {
        await using var adapter = new OpenCodeWorkerAdapter(Path.Combine(directory, "missing"));
        var result = await adapter.SpawnAsync(Spawn());
        Assert.False(result.Succeeded);
        Assert.Equal(ErrorMapper.UnexpectedError, result.Error);
        Assert.Equal(ErrorMapper.UnexpectedError, (await adapter.ProbeAsync()).Error);
    }

    [Fact]
    public async Task CompositionResolvesOpenCodeAndPreservesFake()
    {
        var services = new ServiceCollection();
        services.AddAgentDispatchSqlite("Data Source=:memory:", new("/missing/fake"));
        await using var provider = services.BuildServiceProvider();
        var resolver = provider.GetRequiredService<IWorkerAdapterResolver>();
        Assert.IsType<OpenCodeWorkerAdapter>(resolver.Resolve(CliKind.OpenCode));
        Assert.IsType<CodexWorkerAdapter>(resolver.Resolve(CliKind.Codex));
        Assert.IsType<FakeWorkerAdapter>(resolver.Resolve(CliKind.Fake));
    }
    [Theory]
    [InlineData("plain text ses_12345678901234567890123456")]
    [InlineData("{\"type\":\"thread.started\",\"thread_id\":\"ses_12345678901234567890123456\"}")]
    [InlineData("{\"type\":\"text\",\"part\":{\"sessionID\":\"ses_12345678901234567890123456\"}}")]
    [InlineData("{\"sessionID\":\"ses_12345678901234567890123456\"}")]
    [InlineData("{\"type\":\"text\",\"sessionID\":null}")]
    [InlineData("{\"type\":\"text\",\"sessionID\":123}")]
    [InlineData("{broken json")]
    [InlineData("[]")]
    public void CaptureNeverGuesses(string line)
    {
        var capture = new OpenCodeSessionIdCapture();
        capture.Observe(line);
        Assert.Null(capture.SessionId);
    }

    [Theory]
    [InlineData("ses_")]
    [InlineData("ses_12345678901234567890123456\n")]
    [InlineData("ses_123456789012345678901234567")]
    [InlineData("ses_1234567890123456789012345-")]
    public void RejectsMalformedSessionIds(string id) => Assert.False(OpenCodeSessionIdCapture.IsValid(id));

    [Fact]
    public void ConflictingIdsInvalidateCapture()
    {
        var capture = new OpenCodeSessionIdCapture();
        capture.Observe(JsonSerializer.Serialize(new { type = "step_start", sessionID = Id }));
        capture.Observe(JsonSerializer.Serialize(new { type = "text", sessionID = Id }));
        Assert.False(capture.Invalid);
        Assert.Equal(Id, capture.SessionId);
        capture.Observe(JsonSerializer.Serialize(new { type = "text", sessionID = "ses_abcdefghijklmnopqrstuvwxyz" }));
        Assert.True(capture.Invalid);
    }

    [Theory]
    [InlineData("conflicting-session", ErrorKind.unknown)]
    [InlineData("event-error", ErrorKind.context)]
    public async Task ProtocolFailuresAfterCaptureAreRetained(string scenario, ErrorKind kind)
    {
        await using var adapter = Adapter(scenario);
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Equal(kind, completion.Error!.Kind);
        if (scenario == "event-error") Assert.Equal(0, completion.ExitCode);
    }

    [Fact]
    public async Task ResumeModelNeverFallsBack()
    {
        await using var adapter = Adapter();
        var result = await adapter.ResumeAsync(Resume() with { Model = "nonexistent-model" }).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal(ErrorKind.model_unavailable, result.Error!.Kind);
    }

    [Fact(DisplayName = "T-ADP04 OpenCode: supervisor persists runtime probe in SQLite registry")]
    public async Task SupervisorStoresProbeSnapshot()
    {
        await using var adapter = Adapter();
        var connectionString = "Data Source=" + Path.Combine(directory, "registry.db");
        var services = new ServiceCollection();
        services.AddRegistrySqlite(connectionString);
        services.AddSingleton(adapter);
        services.AddAgentDispatchSqlite(connectionString, new("/missing/fake"));
        await using (var provider = services.BuildServiceProvider())
        {
            var registry = provider.GetRequiredService<RegistryService>();
            var actorId = new ActorId("opencode-worker");
            registry.RegisterActor(new(actorId, "OpenCode", ActorKind.Cli, DateTimeOffset.UtcNow,
                CliKind.OpenCode, "opencode", "providers list; models"));
            var probe = await provider.GetRequiredService<ExecutionSupervisor>().ProbeActor(actorId).WaitAsync(Timeout);
            Assert.Null(probe.Error);
            Assert.Equal(probe.ProbedAt, registry.GetActor(actorId)!.ProbeSnapshot!.ProbedAt);
            registry.SetState(actorId, ActorState.Active);
        }
        var reopenedServices = new ServiceCollection();
        reopenedServices.AddRegistrySqlite(connectionString);
        await using var reopened = reopenedServices.BuildServiceProvider();
        var stored = reopened.GetRequiredService<RegistryService>().GetActor(new ActorId("opencode-worker"))!;
        Assert.Equal(CliKind.OpenCode, stored.ProbeSnapshot!.CliKind);
        Assert.Equal("1.19.5", stored.ProbeSnapshot.Version);
        Assert.Equal(new[] { "test/model", "test/secondary" }, stored.AllowedModels);
        Assert.True(stored.ProbeSnapshot.IsAuthenticated);
    }

}
