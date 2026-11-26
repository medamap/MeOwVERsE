using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// PERM-2: an unrecovered permission rejection the adapter's own policy issued ends the
/// run with its own code, and the run facts line carries the request count, the refused
/// paths and the permission-side flag so a watcher can classify the ending.
/// </summary>
public sealed class OpenCodePermissionRejectionTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "KKT-PERM2-" + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string Id = "ses_12345678901234567890123456";
    private const string RejectedPath = "/outside/file";

    public OpenCodePermissionRejectionTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private OpenCodeWorkerAdapter Adapter(string scenario)
    {
        var script = Path.Combine(directory, Guid.NewGuid() + ".sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "opencode-cli.py");
        File.WriteAllText(script, $"#!/bin/sh\nexport KKT_OPENCODE_SCENARIO='{scenario}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new(script);
    }

    private SpawnRequest Spawn() => new("ticket", "instructions", directory, "workspace-write", "test/model", "prompt");

    private static JsonElement Facts(IReadOnlyList<string> output)
    {
        var line = Assert.Single(output, l => l.Contains("run_facts"));
        using var json = JsonDocument.Parse(line);
        return json.RootElement.GetProperty("run_facts").Clone();
    }

    private static string[] RejectedPaths(JsonElement facts) =>
        facts.GetProperty("rejected_paths").EnumerateArray().Select(p => p.GetString()!).ToArray();

    [Fact(DisplayName = "T-PERM2-01: a refusal followed by words only ends in the permission code")]
    public async Task RefusalFollowedByWordsOnlyIsAPermissionRejection()
    {
        await using var adapter = Adapter("rejection-message");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        // The run stopped on an unrecovered refusal, not on a plain failure.
        Assert.Equal("worker_stopped_after_permission_rejection", completion.Error!.Code);
        Assert.Null(completion.ExitCode);
        var facts = Facts(completion.StandardOutput);
        Assert.Equal(1, facts.GetProperty("permission_requests").GetInt32());
        Assert.Equal(1, facts.GetProperty("permission_rejections").GetInt32());
        Assert.True(facts.GetProperty("ended_after_permission_rejection").GetBoolean());
        Assert.Contains(RejectedPath, RejectedPaths(facts));
    }

    [Fact(DisplayName = "T-PERM2-02: a refusal followed by a successful tool call recovers")]
    public async Task RefusalFollowedByASuccessfulToolCallRecovers()
    {
        await using var adapter = Adapter("rejection-recovered");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Equal(0, completion.ExitCode);
        var facts = Facts(completion.StandardOutput);
        Assert.Equal(1, facts.GetProperty("permission_rejections").GetInt32());
        Assert.False(facts.GetProperty("ended_after_permission_rejection").GetBoolean());
    }

    [Fact(DisplayName = "T-PERM2-03: a failed tool call without a refusal stays a plain failure")]
    public async Task FailedToolCallWithoutRefusalStaysAPlainFailure()
    {
        await using var adapter = Adapter("tool-failed");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Equal("worker_stopped_after_failure", completion.Error!.Code);
        Assert.Null(completion.ExitCode);
        var facts = Facts(completion.StandardOutput);
        Assert.Equal(0, facts.GetProperty("permission_requests").GetInt32());
        Assert.False(facts.GetProperty("ended_after_permission_rejection").GetBoolean());
    }

    [Fact(DisplayName = "T-PERM2-04: a run without any permission request states none")]
    public async Task RunWithoutPermissionRequestStatesNone()
    {
        await using var adapter = Adapter("success");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Equal(0, completion.ExitCode);
        var facts = Facts(completion.StandardOutput);
        Assert.Equal(0, facts.GetProperty("permission_requests").GetInt32());
        Assert.Equal(0, facts.GetProperty("permission_rejections").GetInt32());
        Assert.Empty(RejectedPaths(facts));
        Assert.False(facts.GetProperty("ended_after_permission_rejection").GetBoolean());
    }

    [Fact(DisplayName = "T-PERM2-05: refused paths are distinct, first seen first, and bounded")]
    public async Task RefusedPathsAreDistinctFirstSeenFirstAndBounded()
    {
        await using var adapter = Adapter("rejection-many");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        var facts = Facts(completion.StandardOutput);
        // Every refusal the policy issued is counted, including the repeated path.
        Assert.Equal(16, facts.GetProperty("permission_requests").GetInt32());
        Assert.Equal(16, facts.GetProperty("permission_rejections").GetInt32());
        var paths = RejectedPaths(facts);
        // The evidence list keeps one entry per distinct path, in the order the paths first appeared.
        Assert.Equal(new[] { RejectedPath, "/outside/a", "/outside/b", "/outside/p0", "/outside/p1", "/outside/p2", "/outside/p3", "/outside/p4", "/outside/p5", "/outside/p6" }, paths);
        Assert.Equal(paths.Distinct(StringComparer.Ordinal).Count(), paths.Length);
        // The list is capped, so it is a sample and not the authoritative count.
        Assert.Equal(10, paths.Length);
        Assert.True(facts.GetProperty("permission_rejections").GetInt32() > paths.Length);
    }

    [Fact(DisplayName = "T-PERM2-06: an interrupted refusal is not converted into an error")]
    public async Task InterruptedRefusalIsNotConvertedIntoAnError()
    {
        await using var adapter = Adapter("rejection-hang");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        // The turn never ends on its own, so the operator stops it.
        Assert.True((await adapter.InterruptAsync(Id).WaitAsync(Timeout)).Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.True(completion.Interrupted);
        Assert.Null(completion.Error);
        // The evidence line still states the refusal that was never recovered.
        var facts = Facts(completion.StandardOutput);
        Assert.Equal(1, facts.GetProperty("permission_rejections").GetInt32());
        Assert.True(facts.GetProperty("ended_after_permission_rejection").GetBoolean());
    }

    [Fact(DisplayName = "T-PERM2-07: a refusal followed by a failed tool call keeps the permission code")]
    public async Task RefusalFollowedByAFailedToolCallKeepsThePermissionCode()
    {
        await using var adapter = Adapter("rejection-tool-failed");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        // The permission side wins over the plain failure side.
        Assert.Equal("worker_stopped_after_permission_rejection", completion.Error!.Code);
        Assert.Null(completion.ExitCode);
        var facts = Facts(completion.StandardOutput);
        // Both facts survive: the failure and the refusal were both still open at the end.
        Assert.True(facts.GetProperty("ended_after_failure").GetBoolean());
        Assert.True(facts.GetProperty("ended_after_permission_rejection").GetBoolean());
    }
}
