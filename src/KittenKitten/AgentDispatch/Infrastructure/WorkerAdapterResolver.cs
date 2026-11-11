using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Only explicitly registered CLI kinds are executable.</summary>
public sealed class WorkerAdapterResolver(IReadOnlyDictionary<CliKind, IWorkerAdapter> adapters) : IWorkerAdapterResolver
{
    public IWorkerAdapter? Resolve(CliKind cliKind) => adapters.GetValueOrDefault(cliKind);
}
