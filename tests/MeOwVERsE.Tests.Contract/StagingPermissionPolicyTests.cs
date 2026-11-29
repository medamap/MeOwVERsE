using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// PERM-3: the staging directory is a third permitted root for permission grants, and the AGY
/// policy judges the paths the tool ACTS ON: a write is judged by its destination alone, so a
/// script that mentions paths outside every root is still allowed when it lands in staging.
/// </summary>
public sealed class StagingPermissionPolicyTests
{
    private const string WorkingDirectory = "/work/project";
    private const string ScratchDirectory = "/tmp/meowverse-scratch/abcdef012345";
    private const string StagingDirectory = "/project/MewMew/Staging/KKT-0001";
    private static readonly JsonElement Options = JsonSerializer.SerializeToElement(new[]
    {
        new { kind = "allow_always", optionId = "always" },
        new { kind = "allow_once", optionId = "once" },
        new { kind = "reject_once", optionId = "reject" }
    });

    /// <summary>A script that names paths outside every permitted root.</summary>
    private const string OutsideContent = "#!/bin/sh\ncc /usr/local/opt/llvm/bin/clang /opt/sdk/include -o out\n";

    private static JsonElement Write(string path, string? content = null)
    {
        var rawInput = new Dictionary<string, object?> { ["path"] = path };
        if (content is not null) rawInput["content"] = content;
        return JsonSerializer.SerializeToElement(new Dictionary<string, object?>
        {
            ["toolCallId"] = "tc", ["kind"] = "write", ["title"] = "write", ["rawInput"] = rawInput
        });
    }

    private static JsonElement Execute(string command) =>
        JsonSerializer.SerializeToElement(new { toolCallId = "tc", kind = "execute", title = "execute", rawInput = new { command } });

    // ---------- The staging root ----------

    [Fact(DisplayName = "T-PERM3-01: AGY allows a write into the staging directory")]
    public void AgyAllowsAStagingPath()
    {
        var decision = AgyPermissionPolicy.Decide(Write(StagingDirectory + "/reproduce.sh"), Options,
            WorkingDirectory, ScratchDirectory, StagingDirectory);
        Assert.Equal("once", decision.OptionId);
        Assert.Equal("[permission] allow write", decision.LogLine);
    }

    [Fact(DisplayName = "T-PERM3-01: OpenCode allows a write into the staging directory")]
    public void OpenCodeAllowsAStagingPath()
    {
        var tool = JsonSerializer.SerializeToElement(new
        {
            toolCallId = "tc", kind = "write", title = "write",
            rawInput = new { path = StagingDirectory + "/reproduce.sh" }
        });
        var decision = OpenCodePermissionPolicy.Decide(tool, Options, WorkingDirectory, ScratchDirectory, StagingDirectory);
        Assert.Equal("once", decision.OptionId);
        Assert.False(decision.Rejected);
    }

    [Fact(DisplayName = "T-PERM3-01: a staging root outside the working directory is still permitted")]
    public void AStagingRootOutsideTheWorkingDirectoryIsStillPermitted()
    {
        // The MewMew root sits outside the working directory: the staging root does the work.
        var staging = "/elsewhere/MewMew/Staging/KKT-0001";
        var agy = AgyPermissionPolicy.Decide(Write(staging + "/reproduce.sh"), Options,
            WorkingDirectory, ScratchDirectory, staging);
        Assert.Equal("once", agy.OptionId);
        var tool = JsonSerializer.SerializeToElement(new
        {
            toolCallId = "tc", kind = "write", rawInput = new { path = staging + "/reproduce.sh" }
        });
        Assert.Equal("once", OpenCodePermissionPolicy.Decide(tool, Options, WorkingDirectory, ScratchDirectory, staging).OptionId);
    }

    [Fact(DisplayName = "T-PERM3-01: without a staging root the staging path is refused")]
    public void WithoutAStagingRootTheStagingPathIsRefused()
    {
        // The third root is added per run: it is not a permanent widening.
        Assert.Equal("reject", AgyPermissionPolicy.Decide(Write(StagingDirectory + "/reproduce.sh"), Options,
            WorkingDirectory, ScratchDirectory).OptionId);
        var tool = JsonSerializer.SerializeToElement(new
        {
            toolCallId = "tc", kind = "write", rawInput = new { path = StagingDirectory + "/reproduce.sh" }
        });
        Assert.Equal("reject", OpenCodePermissionPolicy.Decide(tool, Options, WorkingDirectory, ScratchDirectory).OptionId);
    }

    // ---------- The TEM-0090 reproduction ----------

    [Fact(DisplayName = "T-PERM3-02: a write into staging whose content names outside paths is allowed")]
    public void AWriteIntoStagingWithOutsideContentIsAllowed()
    {
        // TEM-0090: the destination is permitted, the content only mentions other paths.
        var decision = AgyPermissionPolicy.Decide(Write(StagingDirectory + "/reproduce.sh", OutsideContent), Options,
            WorkingDirectory, ScratchDirectory, StagingDirectory);
        Assert.Equal("once", decision.OptionId);
        Assert.Equal("[permission] allow write", decision.LogLine);
        // The decision was based on the destination alone.
        Assert.Equal(new[] { StagingDirectory + "/reproduce.sh" }, decision.Paths);
    }

    [Fact(DisplayName = "T-PERM3-02: the same content written outside every root is refused")]
    public void TheSameContentWrittenOutsideEveryRootIsRefused()
    {
        // The content mentions only inside paths, but the destination is outside every root.
        var decision = AgyPermissionPolicy.Decide(Write("/outside-secret/file", "see /work/project/file.txt"),
            Options, WorkingDirectory, ScratchDirectory, StagingDirectory);
        Assert.Equal("reject", decision.OptionId);
        Assert.Equal("[permission] deny write", decision.LogLine);
    }

    [Fact(DisplayName = "T-PERM3-02: a write into another ticket's staging directory is refused")]
    public void AWriteIntoAnotherTicketsStagingDirectoryIsRefused()
    {
        var decision = AgyPermissionPolicy.Decide(Write("/project/MewMew/Staging/KKT-0002/reproduce.sh", OutsideContent),
            Options, WorkingDirectory, ScratchDirectory, StagingDirectory);
        Assert.Equal("reject", decision.OptionId);
        Assert.Equal("[permission] deny write", decision.LogLine);
    }

    [Fact(DisplayName = "T-PERM3-02: the project root and the MewMew root as a whole stay refused")]
    public void TheProjectRootAndTheMewMewRootStayRefused()
    {
        // Only this run's staging directory is added: the roots around it are not permitted.
        foreach (var path in new[] { "/project/file.txt", "/project/MewMew/file.txt", "/project/MewMew/Staging/file.txt" })
            Assert.Equal("reject", AgyPermissionPolicy.Decide(Write(path), Options,
                WorkingDirectory, ScratchDirectory, StagingDirectory).OptionId);
    }

    // ---------- Execute ----------

    [Fact(DisplayName = "T-PERM3-03: an execute command that names an outside path is refused")]
    public void AnExecuteCommandThatNamesAnOutsidePathIsRefused()
    {
        var decision = AgyPermissionPolicy.Decide(Execute("cc /opt/sdk/include/thing.c -o out"), Options,
            WorkingDirectory, ScratchDirectory, StagingDirectory);
        Assert.Equal("reject", decision.OptionId);
        Assert.Equal("[permission] deny execute", decision.LogLine);
    }

    [Fact(DisplayName = "T-PERM3-03: an execute command confined to the roots is allowed")]
    public void AnExecuteCommandConfinedToTheRootsIsAllowed()
    {
        foreach (var command in new[]
        {
            "cc " + WorkingDirectory + "/thing.c -o out",
            "cc " + StagingDirectory + "/thing.c -o out",
            "cc " + ScratchDirectory + "/thing.c -o out"
        })
            Assert.Equal("once", AgyPermissionPolicy.Decide(Execute(command), Options,
                WorkingDirectory, ScratchDirectory, StagingDirectory).OptionId);
    }

    // ---------- The fallback ----------

    [Fact(DisplayName = "T-PERM3-04: a tool call with no kind and no structured path is judged by the full scan")]
    public void AToolCallWithoutKindOrStructuredPathIsJudgedByTheFullScan()
    {
        var outside = JsonSerializer.SerializeToElement(new { title = "fallback", note = "see /outside-secret/file" });
        var decision = AgyPermissionPolicy.Decide(outside, Options, WorkingDirectory, ScratchDirectory, StagingDirectory);
        Assert.Equal("reject", decision.OptionId);
        Assert.Equal("[permission] deny fallback", decision.LogLine);
        var inside = JsonSerializer.SerializeToElement(new { title = "fallback", note = "see " + WorkingDirectory + "/file.txt" });
        Assert.Equal("once", AgyPermissionPolicy.Decide(inside, Options,
            WorkingDirectory, ScratchDirectory, StagingDirectory).OptionId);
    }

    [Fact(DisplayName = "T-PERM3-04: an unknown kind is judged by the full scan")]
    public void AnUnknownKindIsJudgedByTheFullScan()
    {
        var tool = JsonSerializer.SerializeToElement(new
        {
            toolCallId = "tc", kind = "teleport", title = "teleport",
            rawInput = new { path = StagingDirectory + "/reproduce.sh", note = "see /outside-secret/file" }
        });
        Assert.Equal("reject", AgyPermissionPolicy.Decide(tool, Options,
            WorkingDirectory, ScratchDirectory, StagingDirectory).OptionId);
    }

    // ---------- Read kinds ----------

    [Fact(DisplayName = "T-PERM3-05: a read is judged by its target")]
    public void AReadIsJudgedByItsTarget()
    {
        var tool = JsonSerializer.SerializeToElement(new
        {
            toolCallId = "tc", kind = "read", title = "read",
            rawInput = new { path = StagingDirectory + "/reproduce.sh", note = "see /outside-secret/file" }
        });
        // The read target is permitted: the note is not a path the read acts on.
        Assert.Equal("once", AgyPermissionPolicy.Decide(tool, Options,
            WorkingDirectory, ScratchDirectory, StagingDirectory).OptionId);
        var outside = JsonSerializer.SerializeToElement(new
        {
            toolCallId = "tc", kind = "read", title = "read",
            rawInput = new { path = "/outside-secret/file" }
        });
        Assert.Equal("reject", AgyPermissionPolicy.Decide(outside, Options,
            WorkingDirectory, ScratchDirectory, StagingDirectory).OptionId);
    }

    // ---------- The staging path itself ----------

    [Fact(DisplayName = "T-PERM3-06: the staging path is deterministic and under the MewMew root")]
    public void TheStagingPathIsDeterministicAndUnderTheMewMewRoot()
    {
        var first = WorkerStagingDirectory.For("/project", "KKT-0001");
        Assert.Equal(first, WorkerStagingDirectory.For("/project/", "KKT-0001"));
        Assert.Equal(first, WorkerStagingDirectory.For(Path.GetFullPath("/project"), "KKT-0001"));
        Assert.Equal(Path.Combine("/project", "MewMew", "Staging", "KKT-0001"), first);
        // A different ticket gets its own staging area.
        Assert.NotEqual(first, WorkerStagingDirectory.For("/project", "KKT-0002"));
        // The helper creates nothing.
        Assert.False(Directory.Exists(first));
        // A ticket ID never reaches outside the staging root.
        Assert.Throws<ArgumentException>(() => WorkerStagingDirectory.For("/project", "../escape"));
        Assert.Throws<ArgumentException>(() => WorkerStagingDirectory.For("/project", "a/b"));
    }
}
