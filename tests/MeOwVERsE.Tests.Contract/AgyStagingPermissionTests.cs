using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// PERM-3: through the AGY peer, the staging area is a permitted root and the policy judges the
/// paths the tool acts on. The TEM-0090 reproduction is the headline: a script written into the
/// staging area is allowed even though its content names paths outside every root.
/// </summary>
public sealed class AgyStagingPermissionTests : IDisposable
{
    // The worker runs in the working directory; the project local path holds the MewMew root.
    // They are separate here, so the staging area is permitted by its own root and not by the
    // working-directory root: another ticket's staging area is outside every root.
    private readonly string directory = Path.Combine(Path.GetTempPath(), "KKT-PERM3-AGY-" + Guid.NewGuid());
    private readonly string project = Path.Combine(Path.GetTempPath(), "KKT-PERM3-PROJ-" + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private string Log => Path.Combine(directory, "requests.jsonl");

    public AgyStagingPermissionTests()
    {
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(project);
    }

    public void Dispose()
    {
        Directory.Delete(directory, true);
        Directory.Delete(project, true);
    }

    private AgyAcpWorkerAdapter Adapter(string scenario)
    {
        var path = Path.Combine(directory, "agy.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "agy-acp.py");
        File.WriteAllText(path, $"#!/bin/sh\nexport KKT_AGY_SCENARIO='{scenario}'\nexport KKT_AGY_LOG='{Log}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new(path);
    }

    private JsonElement[] Messages() => File.ReadAllLines(Log).Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToArray();

    /// <summary>The outcome of every permission request the peer made: the reply nests it one
    /// level deeper, as <c>result.outcome</c>.</summary>
    private JsonElement[] Outcomes() => Messages().Where(m => m.TryGetProperty("permissionReply", out _))
        .Select(m => m.GetProperty("permissionReply").GetProperty("result").GetProperty("outcome")).ToArray();

    private string[] OptionIds() => Outcomes().Select(o => o.GetProperty("optionId").GetString()!).ToArray();

    /// <summary>The staging area of the run under test: the project's MewMew root, outside the
    /// working directory the worker runs in.</summary>
    private string Staging => WorkerStagingDirectory.For(project, "KKT-0001");

    private SpawnRequest Request() => new("KKT-0001", "instruction.md", directory, "workspace-write", "model-a",
        "prompt", Staging);

    [Fact(DisplayName = "T-PERM3-07: a script written into the staging area is allowed and the write proceeds")]
    public async Task AScriptWrittenIntoTheStagingAreaIsAllowedAndTheWriteProceeds()
    {
        await using var adapter = Adapter("staging");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        // The destination is permitted; the content mentions paths outside every root.
        Assert.Contains("[permission] allow write-staging", completion.StandardOutput);
        // Every request was answered with a selected option; the option decides the grant.
        Assert.Equal(new[] { "selected", "selected", "selected" }, Outcomes().Select(o => o.GetProperty("outcome").GetString()));
        Assert.Equal(new[] { "allow-id", "reject-id", "reject-id" }, OptionIds());
        // The file was really written into the staging area.
        var written = Assert.Single(Messages(), m => m.TryGetProperty("writtenFile", out _)).GetProperty("writtenFile").GetString();
        Assert.Equal(Path.Combine(Staging, "reproduce.sh"), written);
        Assert.True(File.Exists(written));
        Assert.Contains("/usr/local/opt/llvm/bin/clang", File.ReadAllText(written));
    }

    [Fact(DisplayName = "T-PERM3-07: a write outside every root and one into another ticket's staging are refused")]
    public async Task AWriteOutsideEveryRootAndAnotherTicketsStagingAreRefused()
    {
        await using var adapter = Adapter("staging");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Contains("[permission] deny write-sibling-staging", completion.StandardOutput);
        Assert.Contains("[permission] deny write-outside", completion.StandardOutput);
        // Only the write into this run's staging area was granted.
        Assert.Equal(new[] { "allow-id", "reject-id", "reject-id" }, OptionIds());
        // The refused writes left no file behind.
        Assert.DoesNotContain(Messages(), m => m.TryGetProperty("writtenFile", out _)
            && m.GetProperty("writtenFile").GetString()!.Contains("other.sh", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(Staging)!, "OTHER-TICKET", "other.sh")));
    }

    [Fact(DisplayName = "T-PERM3-07: the staging area is created and exported to the worker process")]
    public async Task TheStagingAreaIsCreatedAndExportedToTheWorkerProcess()
    {
        await using var adapter = Adapter("staging");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        // The staging area exists and is not removed when the run ends.
        Assert.True(Directory.Exists(Staging));
        await result.Completion!.WaitAsync(Timeout);
        Assert.True(Directory.Exists(Staging));
        // The server process inherited the staging location through the environment.
        var inherited = Assert.Single(Messages(), m => m.TryGetProperty("stagingDir", out _))
            .GetProperty("stagingDir").GetString();
        Assert.Equal(Path.GetFullPath(Staging), inherited);
    }

    [Fact(DisplayName = "T-PERM3-08: an execute command that names an outside path is refused")]
    public async Task AnExecuteCommandThatNamesAnOutsidePathIsRefused()
    {
        await using var adapter = Adapter("execute");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Contains("[permission] deny execute-outside", completion.StandardOutput);
        Assert.Contains("[permission] allow execute-inside", completion.StandardOutput);
        Assert.Contains("[permission] allow execute-staging", completion.StandardOutput);
        Assert.Equal(new[] { "reject-id", "allow-id", "allow-id" }, OptionIds());
    }

    [Fact(DisplayName = "T-PERM3-09: a tool call with no kind is judged by the full scan")]
    public async Task AToolCallWithoutKindIsJudgedByTheFullScan()
    {
        await using var adapter = Adapter("fallback");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Contains("[permission] deny fallback-outside", completion.StandardOutput);
        Assert.Contains("[permission] allow fallback-inside", completion.StandardOutput);
        Assert.Equal(new[] { "reject-id", "allow-id" }, OptionIds());
    }

    [Fact(DisplayName = "T-PERM3-07: a resume uses the same staging area")]
    public async Task AResumeUsesTheSameStagingArea()
    {
        await using var adapter = Adapter("staging");
        var result = await adapter.ResumeAsync(new("recorded", directory, "workspace-write", "model-a",
            "prompt", null, Staging)).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Contains("[permission] allow write-staging", completion.StandardOutput);
        Assert.True(Directory.Exists(Staging));
        var inherited = Assert.Single(Messages(), m => m.TryGetProperty("stagingDir", out _))
            .GetProperty("stagingDir").GetString();
        Assert.Equal(Path.GetFullPath(Staging), inherited);
    }

    [Fact(DisplayName = "T-PERM3-07: a run without a staging area keeps the two-root decision")]
    public async Task ARunWithoutAStagingAreaKeepsTheTwoRootDecision()
    {
        await using var adapter = Adapter("staging");
        var result = await adapter.SpawnAsync(new("KKT-0001", "instruction.md", directory, "workspace-write",
            "model-a", "prompt")).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        // Without the third root the staging path is outside every permitted root.
        Assert.Contains("[permission] deny write-staging", completion.StandardOutput);
        // The environment carries no staging location either.
        Assert.DoesNotContain(Messages(), m => m.TryGetProperty("stagingDir", out _));
    }
}
