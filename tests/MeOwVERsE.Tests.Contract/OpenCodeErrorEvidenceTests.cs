using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// ERR-1: a failed OpenCode run states the signature that decided its completion code,
/// on the surface the signature was actually seen on.
/// </summary>
public sealed class OpenCodeErrorEvidenceTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "KKT-ERR1-OC-" + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public OpenCodeErrorEvidenceTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private OpenCodeWorkerAdapter Adapter(string scenario)
    {
        var script = Path.Combine(directory, Guid.NewGuid() + ".sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "opencode-cli.py");
        File.WriteAllText(script, $"#!/bin/sh\nexport KKT_OPENCODE_SCENARIO='{scenario}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new(script);
    }

    private SpawnRequest Spawn() => new("ticket", "instructions", directory, "workspace-write", "test/model", "prompt");

    private static JsonElement Facts(IReadOnlyList<string> output)
    {
        var line = Assert.Single(output, l => l.Contains("error_facts"));
        using var json = JsonDocument.Parse(line);
        return json.RootElement.GetProperty("error_facts").Clone();
    }

    private static string FactsLine(IReadOnlyList<string> output) =>
        Assert.Single(output, l => l.Contains("error_facts"));

    [Fact(DisplayName = "T-ERR1-12: a server that dies on a quota signature ends with the quota code and the facts")]
    public async Task QuotaSignatureOnStderrEndsWithTheQuotaCode()
    {
        await using var adapter = Adapter("quota");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        // A quota exhaustion is not a plain worker failure any more.
        Assert.Equal("worker_stopped_after_quota", completion.Error!.Code);
        Assert.Equal(ErrorKind.quota, completion.Error.Kind);
        var facts = Facts(completion.StandardOutput);
        Assert.Equal("quota", facts.GetProperty("kind").GetString());
        Assert.Equal("stderr", facts.GetProperty("surface").GetString());
        Assert.NotEmpty(facts.GetProperty("pattern").GetString()!);
        // The recorded line carries exactly the three documented fields.
        using var json = JsonDocument.Parse(FactsLine(completion.StandardOutput));
        Assert.Equal(new[] { "error_facts" }, json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(new[] { "kind", "pattern", "surface" },
            json.RootElement.GetProperty("error_facts").EnumerateObject().Select(p => p.Name).Order());
    }

    [Fact(DisplayName = "T-ERR1-13: a permission rejection keeps its code and still records the quota facts")]
    public async Task PermissionRejectionKeepsItsCodeAndStillRecordsTheFacts()
    {
        await using var adapter = Adapter("rejection-quota");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        // The dedicated permission code is untouched.
        Assert.Equal("worker_stopped_after_permission_rejection", completion.Error!.Code);
        // The evidence beside it is still recorded.
        var facts = Facts(completion.StandardOutput);
        Assert.Equal("quota", facts.GetProperty("kind").GetString());
        Assert.Equal("stderr", facts.GetProperty("surface").GetString());
    }

    [Fact(DisplayName = "T-ERR1-14: a successful run records no error facts")]
    public async Task SuccessfulRunRecordsNoErrorFacts()
    {
        await using var adapter = Adapter("success");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.Equal(0, completion.ExitCode);
        Assert.DoesNotContain(completion.StandardOutput, line => line.Contains("error_facts"));
    }
}
