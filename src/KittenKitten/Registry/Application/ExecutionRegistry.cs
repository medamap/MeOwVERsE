using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Registry.Application;

public sealed class ExecutionRegistry(RegistryService registry) : IExecutionRegistry
{
    public ExecutionActor? GetExecutionActor(string actorId)
    {
        var id = new ActorId(actorId);
        var actor = registry.GetActor(id);
        // The kind lives in the registry domain, so the dispatch class is computed here and
        // projected; the Common layer never references the registry domain.
        var workerClass = actor is null ? WorkerClass.NonWorker : actor.ActorKind switch
        {
            Domain.ActorKind.Cli or Domain.ActorKind.Api => WorkerClass.Process,
            Domain.ActorKind.Manual => WorkerClass.Manual,
            _ => WorkerClass.NonWorker
        };
        return actor is null ? null : new(actorId, actor.CliKind, registry.CanAssign(id),
            actor.MaxConcurrency, actor.ProbeSnapshot, actor.ActorKind == Domain.ActorKind.System,
            actor.ActorKind == Domain.ActorKind.Api ? actor.ExecutablePath : null, workerClass);
    }

    public void UpdateProbe(string actorId, ProbeResult probe) => registry.UpdateProbe(new(actorId), probe);
}
