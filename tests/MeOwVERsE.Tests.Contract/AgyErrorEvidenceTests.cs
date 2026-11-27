using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// ERR-1: an AGY server that dies with its reason on stderr is classified, so the run
/// ends with a dedicated code and the evidence is recorded next to it.
/// </summary>
public sealed class AgyErrorEvidenceTests : IDisposable
{
    private readonly string directory = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "KKT-ERR1-AGY-" + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private string Log => Path.Combine(directory, "requests.jsonl");

    public AgyErrorEvidenceTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private AgyAcpWorkerAdapter Adapter(string scenario)
    {
        var path = Path.Combine(directory, "agy.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "agy-acp.py");
        File.WriteAllText(path, $"#!/bin/sh\nexport KKT_AGY_SCENARIO='{scenario}'\nexport KKT_AGY_LOG='{Log}'\nexec python3 '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new(path);
    }

    private SpawnRequest Request() => new("AGY-ACP", "instruction.md", directory, "workspace-write", "model-a", "prompt");

    private static JsonElement Facts(IReadOnlyList<string> output)
    {
        var line = Assert.Single(output, l => l.Contains("error_facts"));
        using var json = JsonDocument.Parse(line);
        return json.RootElement.GetProperty("error_facts").Clone();
    }

    [Fact(DisplayName = "T-ERR1-15: an AGY server that dies on stderr is classified as an auth failure")]
    public async Task ServerDeathWithAuthSignatureEndsWithTheAuthCode()
    {
        await using var adapter = Adapter("auth-stderr");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        // The server died without an RPC error, but its stderr carries the reason.
        Assert.Equal("auth_required", completion.Error!.Code);
        Assert.Equal(ErrorKind.auth, completion.Error.Kind);
        Assert.Equal("Sign in with agy acp --login.", completion.Error.Message);
        var facts = Facts(completion.StandardOutput);
        Assert.Equal("auth", facts.GetProperty("kind").GetString());
        Assert.Equal("stderr", facts.GetProperty("surface").GetString());
        Assert.NotEmpty(facts.GetProperty("pattern").GetString()!);
    }

    [Fact(DisplayName = "T-ERR1-16: an RPC auth failure keeps its own classification")]
    public async Task RpcAuthFailureKeepsItsOwnClassification()
    {
        await using var adapter = Adapter("auth");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal("auth_required", result.Error!.Code);
        Assert.Equal(ErrorKind.auth, result.Error.Kind);
        Assert.Equal("Sign in with agy acp --login.", result.Error.Message);
    }

    [Fact(DisplayName = "T-ERR1-17: an AGY run that succeeds records no error facts")]
    public async Task SuccessfulRunRecordsNoErrorFacts()
    {
        await using var adapter = Adapter("success");
        var result = await adapter.SpawnAsync(Request()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.DoesNotContain(completion.StandardOutput, line => line.Contains("error_facts"));
    }
}
