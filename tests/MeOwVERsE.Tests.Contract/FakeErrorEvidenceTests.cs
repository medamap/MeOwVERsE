using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// ERR-1: the fake adapter follows the same completion-code mapping and records the same
/// evidence as the real adapters, so the fixture is a faithful stand-in for them.
/// </summary>
public sealed class FakeErrorEvidenceTests : IDisposable
{
    private const string ExistingId = "11111111-2222-4333-8444-555555555555";
    private static readonly string Script = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
    private readonly string directory = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "KKT-ERR1-FAKE-" + Guid.NewGuid());
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public FakeErrorEvidenceTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private SpawnRequest Spawn() => new("KKT-ERR1", "instructions.md", directory, "workspace-write", "fake-model", "prompt");
    private static FakeWorkerAdapter Adapter(string scenario) => new(new(Script, scenario));

    private static JsonElement Facts(IReadOnlyList<string> output)
    {
        var line = Assert.Single(output, l => l.Contains("error_facts"));
        using var json = JsonDocument.Parse(line);
        return json.RootElement.GetProperty("error_facts").Clone();
    }

    [Fact(DisplayName = "T-ERR1-20: a fake run that hits its quota ends with the quota code")]
    public async Task QuotaEndsWithTheQuotaCode()
    {
        await using var adapter = Adapter("quota-after-start");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Equal("worker_stopped_after_quota", completion.Error!.Code);
        Assert.Equal(ErrorKind.quota, completion.Error.Kind);
        var facts = Facts(completion.StandardOutput);
        Assert.Equal("quota", facts.GetProperty("kind").GetString());
        Assert.Equal("stderr", facts.GetProperty("surface").GetString());
    }

    [Fact(DisplayName = "T-ERR1-21: a fake run that hits its authentication ends with the auth code")]
    public async Task AuthEndsWithTheAuthCode()
    {
        await using var adapter = Adapter("auth-after-start");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Equal("auth_required", completion.Error!.Code);
        Assert.Equal(ErrorKind.auth, completion.Error.Kind);
        var facts = Facts(completion.StandardOutput);
        Assert.Equal("auth", facts.GetProperty("kind").GetString());
        Assert.Equal("stderr", facts.GetProperty("surface").GetString());
    }

    [Fact(DisplayName = "T-ERR1-22: a fake run that succeeds records no error facts")]
    public async Task SuccessfulRunRecordsNoErrorFacts()
    {
        await using var adapter = Adapter("success");
        var result = await adapter.SpawnAsync(Spawn()).WaitAsync(Timeout);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        Assert.DoesNotContain(completion.StandardOutput, line => line.Contains("error_facts"));
    }
}
