using MeOwVERsE.KittenKitten.Common.Domain;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class WorkerAdapterTests : IDisposable
{
    private const string ExistingId = "11111111-2222-4333-8444-555555555555";
    private readonly string directory = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "KKT-0202 " + Guid.NewGuid());
    private static readonly string Script = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    public WorkerAdapterTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, recursive: true);
    private SpawnRequest Spawn(string model = "fake-model") => new("KKT-0202", "instructions with spaces.md",
        directory, "workspace-write", model, "prompt 'quoted' $() `literal` 日本語\\ \"double\"\t\n.txt\n");
    private ResumeRequest Resume(string id = ExistingId) => new(id, directory, "workspace-write", "fake-model", "resume.txt");
    private static FakeWorkerAdapter Adapter(string scenario = "success") => new(new(Script, scenario));

    [Fact(DisplayName = "T-ADP01: Capture only the confirmed session event and preserve request arguments")]
    public async Task SpawnCapturesIdAndArguments()
    {
        await using var adapter = Adapter();
        var request = Spawn();
        var result = await adapter.SpawnAsync(request).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Equal(ExistingId, result.SessionId);
        Assert.NotNull(result.StartedAt);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Equal(0, completion.ExitCode);
        Assert.Null(completion.Error);
        Assert.Contains(completion.StandardOutput, line => line.Contains("fake work output"));
        using var received = JsonDocument.Parse(completion.StandardOutput.First());
        var root = received.RootElement;
        Assert.Equal(request.TicketId, root.GetProperty("ticket").GetString());
        Assert.Equal(request.InstructionReference, root.GetProperty("instruction").GetString());
        Assert.Equal(request.Model, root.GetProperty("model").GetString());
        Assert.Equal(request.Sandbox, root.GetProperty("sandbox").GetString());
        Assert.Equal(request.PromptReference, root.GetProperty("prompt").GetString());
        Assert.Equal(Path.GetFullPath(directory), root.GetProperty("cwd").GetString());
    }

    [Theory(DisplayName = "T-ADP01/T-REG01: Missing and malformed session IDs return failure results")]
    [InlineData("no-session-id")]
    [InlineData("garbled-session-id")]
    public async Task InvalidSpawnReturnsFailure(string scenario)
    {
        await using var adapter = Adapter(scenario);
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Null(result.SessionId);
        Assert.Null(result.StartedAt);
        Assert.Null(result.Completion);
        Assert.Equal(ErrorKind.unknown, result.Error!.Kind);
    }

    [Fact(DisplayName = "T-ADP02: Resume passes exactly the recorded session ID to the CLI")]
    public async Task ResumeUsesOnlyRecordedId()
    {
        await using var adapter = Adapter();
        var result = await adapter.ResumeAsync(Resume()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Equal(ExistingId, result.SessionId);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        using var received = JsonDocument.Parse(completion.StandardOutput.First());
        Assert.Equal("resume", received.RootElement.GetProperty("operation").GetString());
        Assert.Equal(ExistingId, received.RootElement.GetProperty("session_id").GetString());
    }

    [Theory(DisplayName = "T-ADP02/T-REG01: Invalid and nonexistent recorded IDs fail")]
    [InlineData("broken-session-id")]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee")]
    public async Task ResumeRejectsUnknownIds(string id)
    {
        await using var adapter = Adapter();
        var result = await adapter.ResumeAsync(Resume(id)).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Null(result.SessionId);
        Assert.NotNull(result.Error);
    }

    [Theory(DisplayName = "T-ADP03: All error scenarios classify output and exit state")]
    [InlineData("auth-error", ErrorKind.auth)]
    [InlineData("quota-exceeded", ErrorKind.quota)]
    [InlineData("context-exceeded", ErrorKind.context)]
    [InlineData("model-unavailable", ErrorKind.model_unavailable)]
    [InlineData("network-error", ErrorKind.network)]
    [InlineData("sandbox-error", ErrorKind.sandbox)]
    [InlineData("unknown-crash", ErrorKind.unknown)]
    public async Task FailureModesClassified(string scenario, ErrorKind kind)
    {
        await using var adapter = Adapter(scenario);
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal(kind, result.Error!.Kind);
        Assert.Contains("type", Assert.IsType<string>(result.Error.Details));
    }

    [Fact(DisplayName = "T-ADP04: Probe supplies the MV5 snapshot JSON shape")]
    public async Task ProbeReturnsSnapshot()
    {
        await using var adapter = Adapter();
        var result = await adapter.ProbeAsync().WaitAsync(Timeout);
        Assert.Null(result.Error);
        Assert.Equal(CliKind.Fake, result.CliKind);
        Assert.Equal("1.0.0", result.Version);
        Assert.Equal("valid", result.AuthStatus);
        Assert.Equal(["fake-model", "fake-model-secondary"], result.Models);
        Assert.InRange(result.ProbedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.NotEmpty(result.RawSummary);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result));
        Assert.Equal(new[] { "authStatus", "cliKind", "models", "probedAt", "rawSummary", "version" },
            json.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
    }

    [Fact]
    public async Task ProbeFailureDoesNotClaimAuthentication()
    {
        await using var adapter = Adapter("auth-error");
        var result = await adapter.ProbeAsync().WaitAsync(Timeout);
        Assert.Equal(ErrorKind.auth, result.Error!.Kind);
        Assert.Equal("unknown", result.AuthStatus);
        Assert.Empty(result.Models);
    }

    [Fact(DisplayName = "T-ADP05: Unavailable requested model fails without fallback")]
    public async Task NoModelFallback()
    {
        await using var adapter = Adapter();
        var result = await adapter.SpawnAsync(Spawn("nonexistent-model")).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal(ErrorKind.model_unavailable, result.Error!.Kind);
        var resumed = await adapter.ResumeAsync(Resume() with { Model = "nonexistent-model" }).WaitAsync(Timeout);
        Assert.Equal(ErrorKind.model_unavailable, resumed.Error!.Kind);
    }

    [Fact]
    public async Task RunningProcessCanBeInterruptedAndIsReaped()
    {
        await using var adapter = Adapter("interruptible");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.False(result.Completion!.IsCompleted);
        Assert.True((await adapter.InterruptAsync(result.SessionId!).WaitAsync(Timeout)).Succeeded);
        var completion = await result.Completion.WaitAsync(Timeout);
        Assert.True(completion.Interrupted);
        Assert.Null(completion.Error);
        Assert.NotNull(completion.ExitCode);
        Assert.False((await adapter.InterruptAsync(result.SessionId!)).Succeeded);
    }

    [Fact]
    public async Task CancellationAfterIdCaptureTerminatesProcess()
    {
        await using var adapter = Adapter("interruptible");
        using var cancellation = new CancellationTokenSource();
        var result = await adapter.SpawnAsync(Spawn(), cancellation.Token).WaitAsync(Timeout);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.Completion!.WaitAsync(Timeout));
        Assert.False((await adapter.InterruptAsync(ExistingId)).Succeeded);
    }

    [Fact]
    public async Task DisposeTerminatesOutstandingProcess()
    {
        var adapter = Adapter("interruptible");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        await adapter.DisposeAsync().AsTask().WaitAsync(Timeout);
        Assert.True((await result.Completion!).Interrupted);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => adapter.SpawnAsync(Spawn()));
    }

    [Fact]
    public async Task ScriptAndScenarioCanBeOverriddenForEachRequest()
    {
        await using var adapter = new FakeWorkerAdapter(new("/missing/default-script"));
        var result = await adapter.SpawnAsync(Spawn(), new FakeCliInvocation(Script, "quota-exceeded")).WaitAsync(Timeout);
        Assert.Equal(ErrorKind.quota, result.Error!.Kind);
        Assert.Null((await adapter.ProbeAsync(new FakeCliInvocation(Script))).Error);
        var resumed = await adapter.ResumeAsync(Resume(), new FakeCliInvocation(Script)).WaitAsync(Timeout);
        Assert.Equal(ExistingId, resumed.SessionId);
        Assert.Null((await resumed.Completion!).Error);
    }

    [Fact]
    public async Task MissingExecutableReturnsFailure()
    {
        await using var adapter = new FakeWorkerAdapter(new(Path.Combine(directory, "missing")));
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal(ErrorMapper.UnexpectedError, result.Error);
        Assert.Equal(ErrorMapper.UnexpectedError, (await adapter.ProbeAsync().WaitAsync(Timeout)).Error);
    }

    private string CustomScript(string body)
    {
        var path = Path.Combine(directory, "custom fixture.sh");
        File.WriteAllText(path, "#!/bin/sh\nset -eu\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    [Fact]
    public async Task ResumeNeverAcceptsADifferentSessionEvent()
    {
        var path = CustomScript("printf '%s\\n' '{\"type\":\"thread.started\",\"thread_id\":\"aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee\"}'");
        await using var adapter = new FakeWorkerAdapter(new(path));
        var result = await adapter.ResumeAsync(Resume()).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal("invalid_session_event", result.Error!.Code);
    }

    [Fact]
    public async Task StdinIsClosedBeforeWaitingForOutput()
    {
        var path = CustomScript("if read -r input; then exit 1; fi\nprintf '%s\\n' '{\"type\":\"thread.started\",\"thread_id\":\"" + ExistingId + "\"}'");
        await using var adapter = new FakeWorkerAdapter(new(path));
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Null((await result.Completion!.WaitAsync(Timeout)).Error);
    }

    [Fact]
    public async Task DisposeAlsoTerminatesProcessesThatHaveNotEmittedAnId()
    {
        var path = CustomScript("while :; do /bin/sleep 1; done");
        var adapter = new FakeWorkerAdapter(new(path));
        var spawn = adapter.SpawnAsync(Spawn());
        await adapter.DisposeAsync().AsTask().WaitAsync(Timeout);
        Assert.False((await spawn.WaitAsync(Timeout)).Succeeded);
    }

    [Fact]
    public async Task CancellationBeforeIdCaptureTerminatesProcess()
    {
        var path = CustomScript("while :; do /bin/sleep 1; done");
        await using var adapter = new FakeWorkerAdapter(new(path));
        using var cancellation = new CancellationTokenSource();
        var spawn = adapter.SpawnAsync(Spawn(), cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => spawn.WaitAsync(Timeout));
    }

    [Fact]
    public async Task DuplicateRunningIdIsRejectedWithoutInterruptingOriginal()
    {
        await using var adapter = Adapter("interruptible");
        var original = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        var duplicate = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.False(duplicate.Succeeded);
        Assert.Equal("session_already_running", duplicate.Error!.Code);
        Assert.False(original.Completion!.IsCompleted);
        Assert.True((await adapter.InterruptAsync(ExistingId).WaitAsync(Timeout)).Succeeded);
        Assert.True((await original.Completion).Interrupted);
    }

    [Fact(DisplayName = "SI-08: a stale Run handle cannot interrupt a later Run with the same external ID")]
    public async Task CleanupIsOwnedByRunRatherThanExternalId()
    {
        await using var adapter = Adapter("success");
        var old = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        await old.Completion!.WaitAsync(Timeout);
        var next = await adapter.ResumeAsync(new(ExistingId, directory, "workspace-write", "fake-model", "prompt"),
            new FakeCliInvocation(Script, "interruptible")).WaitAsync(Timeout);
        Assert.NotNull(old.InterruptOwnedRun); Assert.NotNull(next.InterruptOwnedRun);
        Assert.True((await old.InterruptOwnedRun!(CancellationToken.None)).Succeeded);
        Assert.False(next.Completion!.IsCompleted);
        Assert.True((await next.InterruptOwnedRun!(CancellationToken.None)).Succeeded);
        Assert.True((await next.Completion).Interrupted);
    }

    [Fact]
    public async Task MalformedProbeReturnsFailureSnapshot()
    {
        var path = CustomScript("printf '%s\\n' '{\"type\":\"probe.completed\",\"result\":{\"cliKind\":\"fake\"}}'");
        await using var adapter = new FakeWorkerAdapter(new(path));
        var probe = await adapter.ProbeAsync().WaitAsync(Timeout);
        Assert.NotNull(probe.Error);
        Assert.Equal("unknown", probe.AuthStatus);
    }

    [Fact]
    public async Task FailureAfterIdCaptureIsReportedByCompletion()
    {
        var path = CustomScript("printf '%s\\n' '{\"type\":\"thread.started\",\"thread_id\":\"" + ExistingId + "\"}'\nprintf '%s\\n' 'network error' >&2\nexit 7");
        await using var adapter = new FakeWorkerAdapter(new(path));
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Equal(7, completion.ExitCode);
        Assert.Equal(ErrorKind.network, completion.Error!.Kind);
    }

    [Theory]
    [InlineData("plain text 11111111-2222-4333-8444-555555555555")]
    [InlineData("{\"type\":\"item.completed\",\"thread_id\":\"11111111-2222-4333-8444-555555555555\"}")]
    [InlineData("{\"type\":\"thread.started\",\"thread_id\":123}")]
    [InlineData("{\"type\":\"thread.started\",\"thread_id\":null}")]
    [InlineData("{\"type\":\"thread.started\",\"thread_id\":\"00000000-0000-0000-0000-000000000000\"}")]
    [InlineData("{broken json")]
    public void CaptureNeverGuessesIds(string line)
    {
        var capture = new CodexSessionIdCapture();
        capture.Observe(line);
        Assert.Null(capture.SessionId);
    }

    [Fact]
    public void ConflictingIdsInvalidateCapture()
    {
        var capture = new CodexSessionIdCapture();
        capture.Observe("{\"type\":\"thread.started\",\"thread_id\":\"" + ExistingId + "\"}");
        capture.Observe("{\"type\":\"thread.started\",\"thread_id\":\"aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee\"}");
        Assert.True(capture.Invalid);
    }

    [Fact]
    public void ClassifierUsesVersionedDefinitionAndExitStatus()
    {
        var path = Path.Combine(directory, "rules.json");
        File.WriteAllText(path, "{\"version\":1,\"rules\":[{\"kind\":\"quota\",\"patterns\":[\"custom marker\"]}]}");
        var classifier = new CliErrorClassifier(path);
        Assert.Equal(ErrorKind.quota, classifier.Classify(1, ["CUSTOM MARKER"], [])!.Kind);
        Assert.Equal(ErrorKind.unknown, classifier.Classify(1, ["authentication failed"], [])!.Kind);
        Assert.Null(classifier.Classify(0, ["custom marker"], []));
        Assert.Equal(8192, Assert.IsType<string>(classifier.Classify(1, [new string('x', 10000)], [])!.Details).Length);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(classifier.Classify(1, ["custom marker"], [])));
        Assert.Equal(new[] { "code", "details", "kind", "message" },
            json.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("quota", json.RootElement.GetProperty("kind").GetString());
    }
}
