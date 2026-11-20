using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class CodexWorkerAdapterTests : IDisposable
{
    private const string Id = "11111111-2222-4333-8444-555555555555";
    private readonly string directory = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "KKT-0301 " + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    public CodexWorkerAdapterTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);
    private SpawnRequest Spawn(string model = "fake-model") => new("KKT-0301", "instructions.md", directory,
        "workspace-write", model, "--prompt 'quoted' $() `literal` 日本語\\ \"double\"\t\n.txt\n");
    private ResumeRequest Resume(string id = Id) => new(id, directory, "read-only", "recorded-resume-model", "remember context");
    private CodexWorkerAdapter Adapter(string scenario = "success")
    {
        var script = Path.Combine(directory, Guid.NewGuid() + ".sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "codex-cli.py");
        File.WriteAllText(script, $"#!/bin/sh\nexport KKT_CODEX_SCENARIO='{scenario}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new(script);
    }

    [Fact(DisplayName = "T-ADP01 Codex: verbatim prompt, explicit sandbox/model, JSONL ID, closed stdin")]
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
        Assert.Equal(new[] { "exec", "--json", "--skip-git-repo-check", "-s", request.Sandbox,
            "-c", "sandbox_workspace_write.network_access=true", "-m", request.Model, "--", request.PromptReference },
            json.RootElement.GetProperty("args").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(Path.GetFullPath(directory), json.RootElement.GetProperty("cwd").GetString());
    }

    [Theory(DisplayName = "T-ADP01 Codex: never infer an ID")]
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

    [Fact(DisplayName = "T-ADP02 Codex: resume exactly the recorded ID and explicitly reapply configuration")]
    public async Task ResumeUsesRecordedIdAndConfiguration()
    {
        await using var adapter = Adapter();
        var request = Resume();
        var result = await adapter.ResumeAsync(request).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Equal(Id, result.SessionId);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        using var json = JsonDocument.Parse(completion.StandardOutput[0]);
        Assert.Equal(new[] { "exec", "--json", "--skip-git-repo-check", "-s", request.Sandbox,
            "-c", "sandbox_workspace_write.network_access=true", "-m", request.Model,
            "resume", "--", Id, request.PromptReference },
            json.RootElement.GetProperty("args").EnumerateArray().Select(a => a.GetString()));
    }

    [Theory(DisplayName = "RESUME-CONFIG: spawn configuration survives resume without global defaults")]
    [InlineData("gpt-6.1-terra")]
    [InlineData("distinctive-model-A")]
    public async Task ResumePreservesRecordedSpawnConfiguration(string model)
    {
        await using var adapter = Adapter();
        var spawnRequest = Spawn(model);
        var spawned = await adapter.SpawnAsync(spawnRequest).WaitAsync(Timeout);
        Assert.True(spawned.Succeeded);
        var spawnCompletion = await spawned.Completion!.WaitAsync(Timeout);
        Assert.Null(spawnCompletion.Error);
        using var spawnJson = JsonDocument.Parse(spawnCompletion.StandardOutput[0]);
        var spawnArgs = spawnJson.RootElement.GetProperty("args").EnumerateArray().Select(a => a.GetString()).ToArray();
        Assert.Equal("workspace-write", spawnArgs[Array.IndexOf(spawnArgs, "-s") + 1]);
        Assert.Equal(model, spawnArgs[Array.IndexOf(spawnArgs, "-m") + 1]);

        var resumeRequest = new ResumeRequest(spawned.SessionId!, spawnRequest.WorkingDirectory,
            spawnRequest.Sandbox, spawnRequest.Model, "continue recorded session");
        var resumed = await adapter.ResumeAsync(resumeRequest).WaitAsync(Timeout);
        Assert.True(resumed.Succeeded);
        Assert.Equal(spawned.SessionId, resumed.SessionId);
        var resumeCompletion = await resumed.Completion!.WaitAsync(Timeout);
        Assert.Null(resumeCompletion.Error);
        using var resumeJson = JsonDocument.Parse(resumeCompletion.StandardOutput[0]);
        var resumeArgs = resumeJson.RootElement.GetProperty("args").EnumerateArray().Select(a => a.GetString()).ToArray();
        Assert.Equal(spawnArgs[..^2].Concat(new[] { "resume", "--", spawned.SessionId, resumeRequest.PromptReference }),
            resumeArgs);
        Assert.DoesNotContain("gpt-6.1-sol", resumeArgs);
        Assert.DoesNotContain("danger-full-access", resumeArgs);
    }

    [Theory]
    [InlineData("")]
    [InlineData("broken")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task InvalidRecordedIdsFailBeforeLaunch(string id)
    {
        await using var adapter = new CodexWorkerAdapter("/missing/executable");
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

    [Theory(DisplayName = "T-ADP03 Codex: classify all failure kinds from both streams and exit")]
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

    [Fact(DisplayName = "T-ADP04 Codex: runtime version, stderr auth and model slugs snapshot")]
    public async Task ProbeProvidesSharedSnapshot()
    {
        await using var adapter = Adapter();
        var probe = await adapter.ProbeAsync().WaitAsync(Timeout);
        Assert.Null(probe.Error);
        Assert.Equal(CliKind.Codex, probe.CliKind);
        Assert.Equal("codex-cli 0.167.0", probe.Version);
        Assert.True(probe.IsAuthenticated);
        Assert.Equal(new[] { "fake-model", "fake-model-secondary" }, probe.Models);
        Assert.Contains("Logged in using ChatGPT", probe.RawSummary);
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

    [Fact(DisplayName = "T-ADP05 Codex: requested model unavailable, no fallback")]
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
        await using var adapter = new CodexWorkerAdapter(Path.Combine(directory, "missing"));
        var result = await adapter.SpawnAsync(Spawn());
        Assert.False(result.Succeeded);
        Assert.Equal(ErrorMapper.UnexpectedError, result.Error);
        Assert.Equal(ErrorMapper.UnexpectedError, (await adapter.ProbeAsync()).Error);
    }

    [Fact]
    public async Task CompositionResolvesCodexAndPreservesFake()
    {
        var services = new ServiceCollection();
        services.AddAgentDispatchSqlite("Data Source=:memory:", new("/missing/fake"));
        await using var provider = services.BuildServiceProvider();
        var resolver = provider.GetRequiredService<IWorkerAdapterResolver>();
        Assert.IsType<CodexWorkerAdapter>(resolver.Resolve(CliKind.Codex));
        Assert.IsType<FakeWorkerAdapter>(resolver.Resolve(CliKind.Fake));
    }
}
