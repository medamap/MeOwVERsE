using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// PERM-3: the OpenCode policy gains the staging area as a third permitted root, and nothing
/// else: a write outside every root stays refused.
/// </summary>
public sealed class OpenCodeStagingPermissionTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "KKT-PERM3-OC-" + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public OpenCodeStagingPermissionTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private OpenCodeWorkerAdapter Adapter(string scenario)
    {
        var script = Path.Combine(directory, Guid.NewGuid() + ".sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "opencode-cli.py");
        File.WriteAllText(script, $"#!/bin/sh\nexport KKT_OPENCODE_SCENARIO='{scenario}'\nexport KKT_OPENCODE_LOG='{Path.Combine(directory, "requests.jsonl")}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new(script);
    }

    private JsonElement[] Messages() => File.ReadAllLines(Path.Combine(directory, "requests.jsonl"))
        .Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToArray();

    /// <summary>The outcome of every permission request the peer made: the reply nests it one
    /// level deeper, as <c>result.outcome</c>.</summary>
    private JsonElement[] Outcomes() => Messages().Where(m => m.TryGetProperty("permissionReply", out _))
        .Select(m => m.GetProperty("permissionReply").GetProperty("result").GetProperty("outcome")).ToArray();

    private string[] OptionIds() => Outcomes().Select(o => o.GetProperty("optionId").GetString()!).ToArray();

    /// <summary>The staging area of the run under test.</summary>
    private string Staging => Path.Combine(directory, "MewMew", "Staging", "KKT-0001");

    private SpawnRequest Request() => new("KKT-0001", "instruction.md", directory, "workspace-write", "test/model",
        "prompt", Staging);

    [Fact(DisplayName = "T-PERM3-10: a write into the staging area is allowed and one outside is refused")]
    public async Task AWriteIntoTheStagingAreaIsAllowedAndOneOutsideIsRefused()
    {
        await using var adapter = Adapter("staging");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Equal(new[] { "once", "reject" }, OptionIds());
        // The staging area is created and exported to the worker process.
        Assert.True(Directory.Exists(Staging));
        var inherited = Assert.Single(Messages(), m => m.TryGetProperty("stagingDir", out _))
            .GetProperty("stagingDir").GetString();
        Assert.Equal(Path.GetFullPath(Staging), inherited);
    }

    [Fact(DisplayName = "T-PERM3-10: a run without a staging area keeps the two-root decision")]
    public async Task ARunWithoutAStagingAreaKeepsTheTwoRootDecision()
    {
        await using var adapter = Adapter("staging");
        var result = await adapter.SpawnAsync(new("KKT-0001", "instruction.md", directory, "workspace-write",
            "test/model", "prompt")).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        // Without the third root the staging path is outside every permitted root.
        Assert.Equal(new[] { "reject", "reject" }, OptionIds());
    }
}
