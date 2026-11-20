using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Registry.Application;

public sealed class ExecutionRegistry(RegistryService registry) : IExecutionRegistry
{
    public ExecutionActor? GetExecutionActor(string actorId)
    {
        var id = new ActorId(actorId);
        var actor = registry.GetActor(id);
        return actor is null ? null : new(actorId, actor.CliKind, registry.CanAssign(id),
            actor.MaxConcurrency, actor.ProbeSnapshot, actor.ActorKind == Domain.ActorKind.System,
            actor.ActorKind == Domain.ActorKind.Api ? actor.ExecutablePath : null);
    }

    public void UpdateProbe(string actorId, ProbeResult probe) => registry.UpdateProbe(new(actorId), probe);
}
