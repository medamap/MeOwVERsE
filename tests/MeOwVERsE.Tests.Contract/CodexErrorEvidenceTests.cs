using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// ERR-1: a Codex run that hits its usage limit ends with the dedicated quota code and
/// records the signature that decided it.
/// </summary>
public sealed class CodexErrorEvidenceTests : IDisposable
{
    private const string Id = "11111111-2222-4333-8444-555555555555";
    private readonly string directory = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "KKT-ERR1-CX-" + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public CodexErrorEvidenceTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private CodexWorkerAdapter Adapter(string scenario)
    {
        var script = Path.Combine(directory, Guid.NewGuid() + ".sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "codex-cli.py");
        File.WriteAllText(script, $"#!/bin/sh\nexport KKT_CODEX_SCENARIO='{scenario}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new(script);
    }

    private SpawnRequest Spawn(string model = "fake-model") =>
        new("KKT-ERR1", "instructions.md", directory, "workspace-write", model, "prompt");

    private static JsonElement Facts(IReadOnlyList<string> output)
    {
        var line = Assert.Single(output, l => l.Contains("error_facts"));
        using var json = JsonDocument.Parse(line);
        return json.RootElement.GetProperty("error_facts").Clone();
    }

    [Fact(DisplayName = "T-ERR1-18: a Codex run that hits its usage limit ends with the quota code")]
    public async Task UsageLimitEndsWithTheQuotaCode()
    {
        await using var adapter = Adapter("quota-after-start");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        // A quota exhaustion is not a plain worker failure any more.
        Assert.Equal("worker_stopped_after_quota", completion.Error!.Code);
        Assert.Equal(ErrorKind.quota, completion.Error.Kind);
        var facts = Facts(completion.StandardOutput);
        Assert.Equal("quota", facts.GetProperty("kind").GetString());
        Assert.Equal("stderr", facts.GetProperty("surface").GetString());
        Assert.NotEmpty(facts.GetProperty("pattern").GetString()!);
    }

    [Fact(DisplayName = "T-ERR1-19: a Codex run that succeeds records no error facts")]
    public async Task SuccessfulRunRecordsNoErrorFacts()
    {
        await using var adapter = Adapter("success");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.DoesNotContain(completion.StandardOutput, line => line.Contains("error_facts"));
    }
}
