using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Interface-only placeholder: no HTTP client, vault access or history store.</summary>
public sealed class OpenAiCompatibleWorkerAdapter : IOpenAiCompatibleWorkerAdapter
{
    public ApiActorBinding? Binding => null;

    private static AdapterError Unsupported() => new("api_adapter_not_supported", ErrorKind.unknown,
        "OpenAI-compatible API execution is not implemented.", "KKT-0304 defines interfaces only.");

    public Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ProbeResult(CliKind.OpenAiCompatible, "unknown", "unsupported",
            [], DateTimeOffset.UtcNow, "API probe unsupported; endpoint, credentials and models not observed.")
            { Error = Unsupported() });
    }

    public async Task<ApiProbeResult> ProbeApiAsync(CancellationToken cancellationToken = default) =>
        new(await ProbeAsync(cancellationToken), ApiObservation.Unsupported, ApiObservation.Unsupported,
            null, null);

    public Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(SpawnResult.Failed(Unsupported()));
    }

    public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(SpawnResult.Failed(Unsupported()));
    }

    public Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new InterruptResult(false, Unsupported()));
    }
}
