using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class AgyAcpWorkerAdapterTests : IDisposable
{
    private readonly string directory = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "agy-contract-" + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private string Log => Path.Combine(directory, "requests.jsonl");
    public AgyAcpWorkerAdapterTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);
    private SpawnRequest Request(string model = "model-a", string sandbox = "workspace-write") =>
        new("AGY-ACP", "instruction.md", directory, sandbox, model, "verbatim prompt 日本語\n$() `literal`");
    private AgyAcpWorkerAdapter Adapter(string scenario = "success")
    {
        var path = Path.Combine(directory, "agy.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "agy-acp.py");
        File.WriteAllText(path, $"#!/bin/sh\nexport KKT_AGY_SCENARIO='{scenario}'\nexport KKT_AGY_LOG='{Log}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new(path);
    }
    private JsonElement[] Messages() => File.ReadAllLines(Log).Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToArray();
    private JsonElement Method(string method) => Assert.Single(Messages(), m => m.TryGetProperty("method", out var name) && name.GetString() == method);
    private JsonElement[] Methods(string method) => Messages().Where(m => m.TryGetProperty("method", out var name) && name.GetString() == method).ToArray();

    [Fact]
    public async Task ReturnsOpaqueIdentityBeforePromptCompletes()
    {
        await using var adapter = Adapter("gated");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Equal("opaque-session", result.SessionId);
        Assert.NotNull(result.StartedAt);
        Assert.NotNull(result.InterruptOwnedRun);
        Assert.False(result.Completion!.IsCompleted);
        File.WriteAllText(Log + ".release", "go");
        var completion = await result.Completion.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Equal(0, completion.ExitCode);
        Assert.Contains("hello world", completion.StandardOutput);
        Assert.Contains("last", completion.StandardOutput);
        Assert.Contains("[tool] write", completion.StandardOutput);
        Assert.Contains("[tool] done", completion.StandardOutput);
        Assert.Contains("server stderr", completion.StandardError);
        Assert.Equal(new[] { "acp", "--sandbox" }, Messages()[0].GetProperty("args").EnumerateArray().Select(x => x.GetString()));
        var init = Method("initialize").GetProperty("params");
        Assert.Equal(1, init.GetProperty("protocolVersion").GetInt32());
        Assert.Equal("meowverse-kittenkitten", init.GetProperty("clientInfo").GetProperty("name").GetString());
        Assert.False(init.GetProperty("clientCapabilities").GetProperty("fs").GetProperty("readTextFile").GetBoolean());
        Assert.False(init.GetProperty("clientCapabilities").GetProperty("fs").GetProperty("writeTextFile").GetBoolean());
        Assert.False(init.GetProperty("clientCapabilities").GetProperty("terminal").GetBoolean());
        Assert.Equal(Request().PromptReference, Method("session/prompt").GetProperty("params").GetProperty("prompt")[0].GetProperty("text").GetString());
        Method("session/close");
    }

    [Fact]
    public async Task PermissionsAndUnknownClientRequestsAreAnswered()
    {
        await using var adapter = Adapter("permissions");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Contains("[permission] allow write-0", completion.StandardOutput);
        Assert.Contains("[permission] deny write-1", completion.StandardOutput);
        var outcomes = Messages().Where(m => m.TryGetProperty("permissionReply", out _))
            .Select(m => m.GetProperty("permissionReply").GetProperty("result").GetProperty("outcome")).ToArray();
        Assert.Equal("allow-id", outcomes[0].GetProperty("optionId").GetString());
        Assert.Equal("reject-id", outcomes[1].GetProperty("optionId").GetString());
        var unknown = Assert.Single(Messages(), m => m.TryGetProperty("unsupportedReply", out _));
        Assert.Equal(-32601, unknown.GetProperty("unsupportedReply").GetProperty("error").GetProperty("code").GetInt32());
    }

    [Theory]
    [InlineData("missing", "model_not_available")]
    [InlineData("model-b", null)]
    [InlineData("", null)]
    public async Task SelectsRequestedModelWithoutFallback(string model, string? error)
    {
        await using var adapter = Adapter();
        var result = await adapter.SpawnAsync(Request(model)).WaitAsync(Timeout);
        Assert.Equal(error, result.Error?.Code);
        if (error is not null)
        {
            Assert.Contains("model-a", Assert.IsType<string[]>(result.Error!.Details));
            Method("session/close");
        }
        else
        {
            Assert.Null((await result.Completion!.WaitAsync(Timeout)).Error);
            if (model == "model-b")
            {
                Assert.Equal(model, Method("session/set_model").GetProperty("params").GetProperty("modelId").GetString());
                // The applied model is verified by reading the catalog back with a load.
                var calls = Messages().Where(m => m.TryGetProperty("method", out var name))
                    .Select(m => m.GetProperty("method").GetString()).ToList();
                var setModel = calls.IndexOf("session/set_model");
                var load = calls.IndexOf("session/load");
                Assert.True(setModel >= 0);
                Assert.True(load > setModel);
            }
            else Assert.DoesNotContain(Messages(), m => m.TryGetProperty("method", out var name) && name.GetString() == "session/set_model");
        }
    }

    [Fact]
    public async Task TransportThatNeverAppliesTheModelFailsSpawn()
    {
        await using var adapter = Adapter("set-model-noop");
        var result = await adapter.SpawnAsync(Request("model-b")).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal("model_selection_failed", result.Error!.Code);
    }

    [Theory]
    [InlineData("auth", "auth_required")]
    [InlineData("model-error", "model_selection_failed")]
    [InlineData("no-id", "invalid_session_id")]
    public async Task HandshakeFailuresAreOperational(string scenario, string code)
    {
        await using var adapter = Adapter(scenario);
        var result = await adapter.SpawnAsync(Request("model-b")).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal(code, result.Error!.Code);
    }

    [Theory]
    [InlineData("top-level-models")]
    [InlineData("missing-current-model")]
    [InlineData("missing-available-models")]
    [InlineData("invalid-model-id")]
    public async Task InvalidNestedCatalogFailsSpawnResumeAndProbe(string scenario)
    {
        await using var adapter = Adapter(scenario);
        // An empty requested model must still validate the protocol catalog.
        var spawn = await adapter.SpawnAsync(Request("")).WaitAsync(Timeout);
        Assert.Equal("invalid_model_catalog", spawn.Error!.Code);
        Assert.Equal(ErrorKind.unknown, spawn.Error.Kind);
        var resume = await adapter.ResumeAsync(new("recorded", directory, "workspace-write", "", "continue")).WaitAsync(Timeout);
        Assert.Equal("invalid_model_catalog", resume.Error!.Code);
        var probe = await adapter.ProbeAsync().WaitAsync(Timeout);
        Assert.Equal("invalid_model_catalog", probe.Error!.Code);
        Assert.Empty(probe.Models);
    }

    [Fact]
    public async Task ResumeLoadsExactlyTheRecordedIdAndDrainsReplay()
    {
        await using var adapter = Adapter();
        var result = await adapter.ResumeAsync(new("recorded/opaque-id", directory, "danger-full-access", "model-b", "continue")).WaitAsync(Timeout);
        Assert.Equal("recorded/opaque-id", result.SessionId);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Contains("replay", completion.StandardOutput);
        // Every load carries exactly the recorded id, including the model read-back load.
        Assert.NotEmpty(Methods("session/load"));
        Assert.All(Methods("session/load"), m => Assert.Equal("recorded/opaque-id", m.GetProperty("params").GetProperty("sessionId").GetString()));
        Assert.Equal("recorded/opaque-id", Method("session/prompt").GetProperty("params").GetProperty("sessionId").GetString());
        Assert.Equal(new[] { "acp" }, Messages()[0].GetProperty("args").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task LoadErrorAndEmptyRecordedIdFail()
    {
        await using var adapter = Adapter("load-error");
        Assert.Equal("invalid_session_id", (await adapter.ResumeAsync(new("", directory, "workspace-write", "", ""))).Error!.Code);
        Assert.False(File.Exists(Log));
        Assert.Equal("session_load_failed", (await adapter.ResumeAsync(new("recorded", directory, "workspace-write", "", "")).WaitAsync(Timeout)).Error!.Code);
    }

    [Fact]
    public async Task AuthenticationOutranksOperationSpecificCodes()
    {
        // A load that fails on authentication is an auth failure, not a load failure.
        await using (var adapter = Adapter("load-auth"))
        {
            var result = await adapter.ResumeAsync(new("recorded", directory, "workspace-write", "", "")).WaitAsync(Timeout);
            Assert.False(result.Succeeded);
            Assert.Equal("auth_required", result.Error!.Code);
            Assert.Equal(ErrorKind.auth, result.Error.Kind);
            Assert.Equal("Sign in with agy acp --login.", result.Error.Message);
        }
        // A new session that fails on authentication keeps the same classification.
        await using (var adapter = Adapter("auth"))
        {
            var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
            Assert.False(result.Succeeded);
            Assert.Equal("auth_required", result.Error!.Code);
            Assert.Equal(ErrorKind.auth, result.Error.Kind);
        }
        // A load that fails for another reason keeps its operation-specific code.
        await using (var adapter = Adapter("load-error"))
        {
            var result = await adapter.ResumeAsync(new("recorded", directory, "workspace-write", "", "")).WaitAsync(Timeout);
            Assert.Equal("session_load_failed", result.Error!.Code);
            Assert.Equal(ErrorKind.unknown, result.Error.Kind);
        }
    }

    [Theory]
    [InlineData("stop-max_tokens", "acp_stop_max_tokens")]
    [InlineData("stop-cancelled", "acp_stop_cancelled")]
    [InlineData("prompt-error", "acp_rpc_error")]
    public async Task PromptFailuresBelongToCompletion(string scenario, string code)
    {
        await using var adapter = Adapter(scenario);
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.ExitCode);
        Assert.False(completion.Interrupted);
        Assert.Equal(code, completion.Error!.Code);
    }

    [Theory]
    [InlineData("success", null)]
    [InlineData("auth", "auth_required")]
    public async Task ProbeReportsVersionModelsAndAuthentication(string scenario, string? code)
    {
        await using var adapter = Adapter(scenario);
        var probe = await adapter.ProbeAsync().WaitAsync(Timeout);
        Assert.Equal(CliKind.Antigravity, probe.CliKind);
        Assert.Equal("agy 1.5.12-fake", probe.Version);
        Assert.Equal(code, probe.Error?.Code);
        Assert.Equal(code is null, probe.IsAuthenticated);
        if (code is null) Assert.Equal(new[] { "model-a", "model-b" }, probe.Models);
        else Assert.Contains("agy acp --login", probe.Error!.Message);
    }

    [Fact]
    public async Task InterruptAndDuplicateOwnershipAreSafe()
    {
        await using var adapter = Adapter("interruptible");
        var original = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        var duplicate = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        Assert.Equal("session_already_running", duplicate.Error!.Code);
        Assert.False(original.Completion!.IsCompleted);
        Assert.True((await adapter.InterruptAsync(original.SessionId!).WaitAsync(Timeout)).Succeeded);
        Assert.True((await original.Completion.WaitAsync(Timeout)).Interrupted);
        Assert.Equal("session_not_running", (await adapter.InterruptAsync(original.SessionId!)).Error!.Code);
    }

    [Theory]
    [InlineData("interruptible")]
    [InlineData("pending")]
    public async Task DisposeKillsActiveAndPendingRuns(string scenario)
    {
        var adapter = Adapter(scenario);
        var spawn = adapter.SpawnAsync(Request());
        SpawnResult? result = scenario == "interruptible" ? await spawn.WaitAsync(Timeout) : null;
        await adapter.DisposeAsync().AsTask().WaitAsync(Timeout);
        if (result is not null) Assert.True((await result.Completion!).Interrupted);
        else Assert.False((await spawn.WaitAsync(Timeout)).Succeeded);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => adapter.SpawnAsync(Request()));
    }

    [Theory]
    [InlineData("interruptible")]
    [InlineData("pending")]
    public async Task CancellationReapsRuns(string scenario)
    {
        await using var adapter = Adapter(scenario);
        using var cancellation = new CancellationTokenSource();
        var spawn = adapter.SpawnAsync(Request(), cancellation.Token);
        var result = scenario == "interruptible" ? await spawn.WaitAsync(Timeout) : null;
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result is null ? spawn.WaitAsync(Timeout) : result.Completion!.WaitAsync(Timeout));
    }

    [Fact]
    public async Task MissingExecutableMapsLikeCodexAndCompositionResolves()
    {
        await using var adapter = new AgyAcpWorkerAdapter(Path.Combine(directory, "missing"));
        Assert.Equal(ErrorMapper.UnexpectedError, (await adapter.SpawnAsync(Request())).Error);
        Assert.Equal(ErrorMapper.UnexpectedError, (await adapter.ProbeAsync()).Error);
        var services = new ServiceCollection();
        services.AddAgentDispatchSqlite("Data Source=:memory:", new("/missing/fake"));
        await using var provider = services.BuildServiceProvider();
        Assert.IsType<AgyAcpWorkerAdapter>(provider.GetRequiredService<IWorkerAdapterResolver>().Resolve(CliKind.Antigravity));
    }

    [Theory]
    [InlineData("/work/project/file", true)]
    [InlineData("cat /work/project/../secret", false)]
    [InlineData("/work/project-other/file", false)]
    [InlineData("no paths", true)]
    public void PolicyNormalizesAndChecksDirectoryBoundary(string value, bool allow)
    {
        var tool = JsonSerializer.SerializeToElement(new { title = "tool", nested = new[] { new { value } } });
        var options = JsonSerializer.SerializeToElement(new[] {
            new { kind = "allow_always", optionId = "always" }, new { kind = "allow_once", optionId = "once" },
            new { kind = "reject_once", optionId = "reject" } });
        var decision = AgyPermissionPolicy.Decide(tool, options, "/work/project");
        Assert.Equal(allow ? "once" : "reject", decision.OptionId);
        Assert.Equal($"[permission] {(allow ? "allow" : "deny")} tool", decision.LogLine);
    }

    [Theory]
    [InlineData("/work/my project/file name", true)]
    [InlineData("write '/work/my project/file name'", true)]
    [InlineData("/work/my project/file name/../../../outside", false)]
    [InlineData("write '/work/my project/file name/../../../outside'", false)]
    [InlineData("read /work/my project/file and /outside", false)]
    [InlineData("/", false)]
    public void PolicyHandlesSpacesAndEveryReferencedPath(string value, bool allow)
    {
        var decision = AgyPermissionPolicy.Decide(JsonSerializer.SerializeToElement(new { value }),
            JsonSerializer.SerializeToElement(new[] { new { kind = "allow_once", optionId = "allow" },
                new { kind = "reject_once", optionId = "reject" } }), "/work/my project");
        Assert.Equal(allow ? "allow" : "reject", decision.OptionId);
    }

    [Fact]
    public void PolicyCancelsWhenNoSuitableOptionExists()
    {
        var decision = AgyPermissionPolicy.Decide(JsonSerializer.SerializeToElement(new { path = "/outside" }),
            JsonSerializer.SerializeToElement(new[] { new { kind = "allow_once", optionId = "allow" } }), "/work");
        Assert.Null(decision.OptionId);
        Assert.Equal("[permission] deny ", decision.LogLine);
    }

    [Fact]
    public async Task ScratchPathIsAllowedAndOutsidePathIsRejected()
    {
        await using var adapter = Adapter("scratch");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        // The scratch area is a second permitted root; a path outside both roots is refused.
        Assert.Contains("[permission] allow write-0", completion.StandardOutput);
        Assert.Contains("[permission] deny write-1", completion.StandardOutput);
        var outcomes = Messages().Where(m => m.TryGetProperty("permissionReply", out _))
            .Select(m => m.GetProperty("permissionReply").GetProperty("result").GetProperty("outcome")).ToArray();
        Assert.Equal(2, outcomes.Length);
        Assert.Equal("allow-id", outcomes[0].GetProperty("optionId").GetString());
        Assert.Equal("reject-id", outcomes[1].GetProperty("optionId").GetString());
    }

    [Fact]
    public async Task ScratchDirectoryIsCreatedAndExportedToTheServerProcess()
    {
        await using var adapter = Adapter("scratch");
        var scratch = WorkerScratchDirectory.For(directory);
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        // The scratch area exists and is not removed when the run ends.
        Assert.True(Directory.Exists(scratch));
        await result.Completion!.WaitAsync(Timeout);
        Assert.True(Directory.Exists(scratch));
        // The server process inherited the scratch location through the environment.
        var inherited = Assert.Single(Messages(), m => m.TryGetProperty("scratchDir", out _))
            .GetProperty("scratchDir").GetString();
        Assert.Equal(Path.GetFullPath(scratch), inherited);
    }
}
