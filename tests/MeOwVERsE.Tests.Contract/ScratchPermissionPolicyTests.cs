using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// PERM-1: the worker scratch area is a second permitted root for permission grants.
/// Both policies judge a path inside the working directory OR inside the scratch area,
/// and a null scratch directory keeps the pre-change decision exactly.
/// </summary>
public sealed class ScratchPermissionPolicyTests
{
    private const string WorkingDirectory = "/work/project";
    private const string ScratchDirectory = "/tmp/meowverse-scratch/abcdef012345";
    private static readonly JsonElement Options = JsonSerializer.SerializeToElement(new[]
    {
        new { kind = "allow_always", optionId = "always" },
        new { kind = "allow_once", optionId = "once" },
        new { kind = "reject_once", optionId = "reject" }
    });

    private static JsonElement Tool(params string[] paths) =>
        JsonSerializer.SerializeToElement(new { toolCallId = "tc", locations = paths.Select(path => new { path }).ToArray() });

    private static JsonElement RawTool(string path) =>
        JsonSerializer.SerializeToElement(new { toolCallId = "tc", rawInput = new { path } });

    // ---------- OpenCode policy ----------

    [Fact(DisplayName = "T-PERM1-01: OpenCode allows a path inside the scratch directory")]
    public void OpenCodeAllowsAScratchPath()
    {
        var decision = OpenCodePermissionPolicy.Decide(Tool(ScratchDirectory + "/scratch.cpp"), Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("once", decision.OptionId);
        Assert.False(decision.Rejected);
    }

    [Fact(DisplayName = "T-PERM1-01: OpenCode still allows a path inside the working directory")]
    public void OpenCodeStillAllowsAWorkingDirectoryPath()
    {
        var decision = OpenCodePermissionPolicy.Decide(Tool(WorkingDirectory + "/file.txt"), Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("once", decision.OptionId);
        Assert.False(decision.Rejected);
    }

    [Fact(DisplayName = "T-PERM1-01: OpenCode rejects a path outside both roots")]
    public void OpenCodeRejectsAPathOutsideBothRoots()
    {
        var decision = OpenCodePermissionPolicy.Decide(Tool("/outside/file"), Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("reject", decision.OptionId);
        Assert.True(decision.Rejected);
    }

    [Fact(DisplayName = "T-PERM1-01: OpenCode rejects a mix of one inside and one outside")]
    public void OpenCodeRejectsAMixOfInsideAndOutside()
    {
        var decision = OpenCodePermissionPolicy.Decide(Tool(ScratchDirectory + "/scratch.cpp", "/outside/file"), Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("reject", decision.OptionId);
        Assert.True(decision.Rejected);
    }

    [Fact(DisplayName = "T-PERM1-01: OpenCode rejects a prefix sibling of the scratch directory")]
    public void OpenCodeRejectsAScratchPrefixSibling()
    {
        var decision = OpenCodePermissionPolicy.Decide(Tool(ScratchDirectory + "-evil/file"), Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("reject", decision.OptionId);
        Assert.True(decision.Rejected);
    }

    [Fact(DisplayName = "T-PERM1-01: OpenCode without a scratch directory decides exactly as before")]
    public void OpenCodeWithoutScratchDecidesAsBefore()
    {
        // Every pre-change outcome is reproduced when no scratch root is supplied.
        Assert.Equal("once", OpenCodePermissionPolicy.Decide(Tool(WorkingDirectory + "/file.txt"), Options, WorkingDirectory).OptionId);
        Assert.Equal("reject", OpenCodePermissionPolicy.Decide(Tool("/outside/file"), Options, WorkingDirectory).OptionId);
        Assert.Equal("reject", OpenCodePermissionPolicy.Decide(Tool(ScratchDirectory + "/scratch.cpp"), Options, WorkingDirectory).OptionId);
        // No extracted path is still a rejection, even with a scratch root.
        Assert.True(OpenCodePermissionPolicy.Decide(JsonSerializer.SerializeToElement(new { rawInput = new { patterns = new[] { "/*" } } }),
            Options, WorkingDirectory, ScratchDirectory).Rejected);
        // A grant is never allow_always.
        Assert.NotEqual("always", OpenCodePermissionPolicy.Decide(Tool(ScratchDirectory + "/scratch.cpp"), Options, WorkingDirectory, ScratchDirectory).OptionId);
    }

    // ---------- AGY policy ----------

    [Fact(DisplayName = "T-PERM1-02: AGY allows a path inside the scratch directory")]
    public void AgyAllowsAScratchPath()
    {
        var decision = AgyPermissionPolicy.Decide(RawTool(ScratchDirectory + "/scratch.cpp"), Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("once", decision.OptionId);
        Assert.Equal("[permission] allow ", decision.LogLine);
    }

    [Fact(DisplayName = "T-PERM1-02: AGY still allows a path inside the working directory")]
    public void AgyStillAllowsAWorkingDirectoryPath()
    {
        var decision = AgyPermissionPolicy.Decide(RawTool(WorkingDirectory + "/file.txt"), Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("once", decision.OptionId);
    }

    [Fact(DisplayName = "T-PERM1-02: AGY rejects a path outside both roots")]
    public void AgyRejectsAPathOutsideBothRoots()
    {
        var decision = AgyPermissionPolicy.Decide(RawTool("/outside/file"), Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("reject", decision.OptionId);
        Assert.Equal("[permission] deny ", decision.LogLine);
    }

    [Fact(DisplayName = "T-PERM1-02: AGY rejects a mix of one inside and one outside")]
    public void AgyRejectsAMixOfInsideAndOutside()
    {
        // Two separately quoted paths: one inside the scratch area, one outside both roots.
        var tool = JsonSerializer.SerializeToElement(new { value = "write '" + ScratchDirectory + "/scratch.cpp' and '/outside/file'" });
        var decision = AgyPermissionPolicy.Decide(tool, Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("reject", decision.OptionId);
    }

    [Fact(DisplayName = "T-PERM1-02: AGY allows a quoted path inside the scratch directory")]
    public void AgyAllowsAQuotedScratchPath()
    {
        // The same quoted form as the mix case, with every path inside a permitted root.
        var tool = JsonSerializer.SerializeToElement(new { value = "write '" + ScratchDirectory + "/scratch.cpp'" });
        var decision = AgyPermissionPolicy.Decide(tool, Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("once", decision.OptionId);
    }

    [Fact(DisplayName = "T-PERM1-02: AGY rejects a prefix sibling of the scratch directory")]
    public void AgyRejectsAScratchPrefixSibling()
    {
        var decision = AgyPermissionPolicy.Decide(RawTool(ScratchDirectory + "-evil/file"), Options, WorkingDirectory, ScratchDirectory);
        Assert.Equal("reject", decision.OptionId);
    }

    [Fact(DisplayName = "T-PERM1-02: AGY without a scratch directory decides exactly as before")]
    public void AgyWithoutScratchDecidesAsBefore()
    {
        Assert.Equal("once", AgyPermissionPolicy.Decide(RawTool(WorkingDirectory + "/file.txt"), Options, WorkingDirectory).OptionId);
        Assert.Equal("reject", AgyPermissionPolicy.Decide(RawTool("/outside/file"), Options, WorkingDirectory).OptionId);
        Assert.Equal("reject", AgyPermissionPolicy.Decide(RawTool(ScratchDirectory + "/scratch.cpp"), Options, WorkingDirectory).OptionId);
        // The AGY default stays asymmetric: no extractable path falls to the allow side.
        Assert.Equal("once", AgyPermissionPolicy.Decide(JsonSerializer.SerializeToElement(new { value = "no paths" }),
            Options, WorkingDirectory).OptionId);
    }

    // ---------- The scratch path itself ----------

    [Fact(DisplayName = "T-PERM1-03: the scratch path is deterministic and under the OS temp area")]
    public void TheScratchPathIsDeterministicAndUnderTheTempArea()
    {
        var first = WorkerScratchDirectory.For(WorkingDirectory);
        var second = WorkerScratchDirectory.For(WorkingDirectory + "/");
        Assert.Equal(first, second);
        Assert.Equal(first, WorkerScratchDirectory.For(Path.GetFullPath(WorkingDirectory)));
        Assert.StartsWith(Path.Combine(Path.GetTempPath(), WorkerScratchDirectory.RootName), first, StringComparison.Ordinal);
        // The token is twelve hexadecimal characters.
        var token = Path.GetFileName(first);
        Assert.Equal(WorkerScratchDirectory.TokenLength, token.Length);
        Assert.Matches("^[0-9a-f]{12}$", token);
        // A different working directory yields a different scratch area.
        Assert.NotEqual(first, WorkerScratchDirectory.For("/work/other"));
    }
}
