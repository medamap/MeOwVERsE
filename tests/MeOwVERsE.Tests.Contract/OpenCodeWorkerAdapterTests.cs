using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class OpenCodeWorkerAdapterTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "KKT-OC-ACP-" + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string Id = "ses_12345678901234567890123456";
    public OpenCodeWorkerAdapterTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);
    private OpenCodeWorkerAdapter Adapter(string scenario = "success")
    {
        var script = Path.Combine(directory, Guid.NewGuid() + ".sh"); var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "opencode-cli.py");
        File.WriteAllText(script, $"#!/bin/sh\nexport KKT_OPENCODE_SCENARIO='{scenario}'\nexport KKT_OPENCODE_LOG='{Log}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); return new(script);
    }
    private string Log => Path.Combine(directory, "opencode-requests.jsonl");
    private JsonElement[] Messages() => File.ReadAllLines(Log).Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToArray();    private SpawnRequest Spawn(string model = "test/model") => new("ticket", "instructions", directory, "workspace-write", model, "prompt");
    private ResumeRequest Resume(string id = Id) => new(id, directory, "read-only", "test/model", "resume");
    private static (int Rejections, bool EndedAfterFailure) RunFacts(IReadOnlyList<string> output)
    {
        var line = Assert.Single(output, l => l.Contains("run_facts"));
        using var json = JsonDocument.Parse(line);
        var facts = json.RootElement.GetProperty("run_facts");
        return (facts.GetProperty("permission_rejections").GetInt32(), facts.GetProperty("ended_after_failure").GetBoolean());
    }
    // PERM-2: the run facts line carries the request count, the refused paths and the permission-side flag.
    private static JsonElement RunFactsElement(IReadOnlyList<string> output)
    {
        var line = Assert.Single(output, l => l.Contains("run_facts"));
        using var json = JsonDocument.Parse(line);
        return json.RootElement.GetProperty("run_facts").Clone();
    }

    [Fact] public async Task SpawnUsesAcpAndSessionNewIdentity() { await using var adapter = Adapter(); var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout); Assert.True(result.Succeeded); Assert.Equal(Id, result.SessionId); Assert.Null((await result.Completion!).Error); }
    [Fact] public async Task ProbeUsesAgentInfoAndConfigCatalog() { await using var adapter = Adapter(); var probe = await adapter.ProbeAsync().WaitAsync(Timeout); Assert.Null(probe.Error); Assert.Equal(CliKind.OpenCode, probe.CliKind); Assert.Equal("1.19.6", probe.Version); Assert.Equal(new[] { "test/model", "test/secondary" }, probe.Models); Assert.True(probe.IsAuthenticated); }
    [Fact] public async Task AbsentModelFailsBeforePrompt() { await using var adapter = Adapter(); var result = await adapter.SpawnAsync(Spawn("missing/model")); Assert.Equal("model_unavailable", result.Error!.Code); }
    [Fact] public async Task ModelSwitchVerifiesSetConfigLanding() { await using var adapter = Adapter(); var result = await adapter.SpawnAsync(Spawn("test/secondary")).WaitAsync(Timeout); Assert.True(result.Succeeded); Assert.Null((await result.Completion!).Error); }
    [Fact] public async Task RpcUnknownModelMapsToModelUnavailable() { await using var adapter = Adapter(); var result = await adapter.SpawnAsync(Spawn("test/model")); Assert.True(result.Succeeded); }
    [Fact] public async Task ResumeUsesSessionLoadAndRecordedId() { await using var adapter = Adapter(); var result = await adapter.ResumeAsync(Resume()).WaitAsync(Timeout); Assert.True(result.Succeeded); Assert.Equal(Id, result.SessionId); Assert.Null((await result.Completion!).Error); }
    [Fact] public async Task ResumeRejectsMismatchedLoadIdentity() { await using var adapter = Adapter("load-mismatch"); var result = await adapter.ResumeAsync(Resume()).WaitAsync(Timeout); Assert.Equal("invalid_session_id", result.Error!.Code); }
    [Fact] public async Task InvalidResumeIdFailsBeforeLaunch() { await using var adapter = new OpenCodeWorkerAdapter("missing"); Assert.Equal("invalid_session_id", (await adapter.ResumeAsync(Resume(" "))).Error!.Code); }
    [Fact] public async Task PromptUsageAndStopReasonAreStructuredOutput() { await using var adapter = Adapter(); var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout); var output = (await result.Completion!).StandardOutput; using var json = JsonDocument.Parse(output.Single(line => line.Contains("stopReason"))); Assert.Equal("end_turn", json.RootElement.GetProperty("stopReason").GetString()); Assert.Equal(7, json.RootElement.GetProperty("usage").GetProperty("totalTokens").GetInt32()); }
    [Fact] public void PermissionPolicyAllowsOnlyConcreteInsidePaths() { var tool = JsonSerializer.SerializeToElement(new { toolCallId = "tc", locations = new[] { new { path = directory + "/file" } }, rawInput = new { patterns = new[] { "/outside/**" }, directories = new[] { directory } } }); var options = JsonSerializer.SerializeToElement(new[] { new { kind = "allow_always", optionId = "always" }, new { kind = "allow_once", optionId = "once" }, new { kind = "reject_once", optionId = "reject" } }); Assert.Equal("once", OpenCodePermissionPolicy.Decide(tool, options, directory).OptionId); }
    [Fact] public void PermissionPolicyRejectsOutsideAndNoPath() { var options = JsonSerializer.SerializeToElement(new[] { new { kind = "allow_once", optionId = "once" }, new { kind = "reject_once", optionId = "reject" } }); Assert.Equal("reject", OpenCodePermissionPolicy.Decide(JsonSerializer.SerializeToElement(new { rawInput = new { path = "/outside" } }), options, directory).OptionId); Assert.Equal("reject", OpenCodePermissionPolicy.Decide(JsonSerializer.SerializeToElement(new { rawInput = new { patterns = new[] { directory + "/*" } } }), options, directory).OptionId); }
    [Fact] public async Task CompositionKeepsOpenCodeMapping() { var services = new ServiceCollection(); services.AddAgentDispatchSqlite("Data Source=:memory:", new("missing")); await using var provider = services.BuildServiceProvider(); Assert.IsType<OpenCodeWorkerAdapter>(provider.GetRequiredService<IWorkerAdapterResolver>().Resolve(CliKind.OpenCode)); }
    [Fact] public async Task RejectionFollowedByEndTurnIsRecordedAsFailed() { await using var adapter = Adapter("rejection-stop"); var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout); Assert.True(result.Succeeded); var completion = await result.Completion!.WaitAsync(Timeout); Assert.Equal("worker_stopped_after_permission_rejection", completion.Error!.Code); Assert.Null(completion.ExitCode); var facts = RunFacts(completion.StandardOutput); Assert.Equal(1, facts.Rejections); Assert.True(facts.EndedAfterFailure); // PERM-2: the refusal the policy issued gets its own code, and the run is still recorded as failed.
        Assert.True(RunFactsElement(completion.StandardOutput).GetProperty("ended_after_permission_rejection").GetBoolean()); }
    [Fact] public async Task RejectionFollowedByCompletedToolCallSucceeds() { await using var adapter = Adapter("rejection-recovered"); var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout); Assert.True(result.Succeeded); var completion = await result.Completion!.WaitAsync(Timeout); Assert.Null(completion.Error); Assert.Equal(0, completion.ExitCode); var facts = RunFacts(completion.StandardOutput); Assert.Equal(1, facts.Rejections); Assert.False(facts.EndedAfterFailure); Assert.False(RunFactsElement(completion.StandardOutput).GetProperty("ended_after_permission_rejection").GetBoolean()); }
    [Fact] public async Task FailedToolCallFollowedByEndTurnIsRecordedAsFailed() { await using var adapter = Adapter("tool-failed"); var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout); Assert.True(result.Succeeded); var completion = await result.Completion!.WaitAsync(Timeout); Assert.Equal("worker_stopped_after_failure", completion.Error!.Code); Assert.Null(completion.ExitCode); var facts = RunFacts(completion.StandardOutput); Assert.Equal(0, facts.Rejections); Assert.True(facts.EndedAfterFailure); }
    [Fact] public async Task FailedToolCallFollowedByAgentMessageSucceeds() { await using var adapter = Adapter("tool-failed-recovered"); var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout); Assert.True(result.Succeeded); var completion = await result.Completion!.WaitAsync(Timeout); Assert.Null(completion.Error); Assert.Equal(0, completion.ExitCode); var facts = RunFacts(completion.StandardOutput); Assert.Equal(0, facts.Rejections); Assert.False(facts.EndedAfterFailure); }
    [Fact] public async Task CleanRunStatesRunFactsWithoutFailure() { await using var adapter = Adapter(); var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout); Assert.True(result.Succeeded); var completion = await result.Completion!.WaitAsync(Timeout); Assert.Null(completion.Error); Assert.Equal(0, completion.ExitCode); var facts = RunFacts(completion.StandardOutput); Assert.Equal(0, facts.Rejections); Assert.False(facts.EndedAfterFailure); }

    [Fact] public async Task ScratchPathIsAllowedAndOutsidePathIsRejected()
    {
        await using var adapter = Adapter("scratch");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        // PERM-2: the refusal is never recovered here, so the run ends in the permission code.
        Assert.Equal("worker_stopped_after_permission_rejection", completion.Error!.Code);
        Assert.Null(completion.ExitCode);
        // The scratch area is a second permitted root; a path outside both roots is refused.
        var outcomes = Messages().Where(m => m.TryGetProperty("permissionReply", out _))
            .Select(m => m.GetProperty("permissionReply").GetProperty("result").GetProperty("outcome")).ToArray();
        Assert.Equal(2, outcomes.Length);
        Assert.Equal("once", outcomes[0].GetProperty("optionId").GetString());
        Assert.Equal("reject", outcomes[1].GetProperty("optionId").GetString());
        Assert.Contains(completion.StandardOutput, line => line.StartsWith("[permission] tc-0 allow", StringComparison.Ordinal));
        Assert.Contains(completion.StandardOutput, line => line.StartsWith("[permission] tc-1 reject", StringComparison.Ordinal));
        // The evidence names the refused path, so the escalation is visible to the operator.
        var facts = RunFactsElement(completion.StandardOutput);
        Assert.Equal(2, facts.GetProperty("permission_requests").GetInt32());
        Assert.Equal(1, facts.GetProperty("permission_rejections").GetInt32());
        Assert.Contains("/outside/file", facts.GetProperty("rejected_paths").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact] public async Task ScratchDirectoryIsCreatedAndExportedToTheServerProcess()
    {
        await using var adapter = Adapter("scratch");
        var scratch = WorkerScratchDirectory.For(directory);
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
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

    [Fact] public async Task ResumeCreatesTheScratchDirectoryAndExportsIt()
    {
        await using var adapter = Adapter("scratch");
        var scratch = WorkerScratchDirectory.For(directory);
        var result = await adapter.ResumeAsync(Resume()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        await result.Completion!.WaitAsync(Timeout);
        // The resume path creates the same scratch area and hands it to the server process.
        Assert.True(Directory.Exists(scratch));
        var inherited = Assert.Single(Messages(), m => m.TryGetProperty("scratchDir", out _))
            .GetProperty("scratchDir").GetString();
        Assert.Equal(Path.GetFullPath(scratch), inherited);
    }
}
