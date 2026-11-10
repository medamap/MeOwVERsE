using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Domain;

namespace MeOwVERsE.KittenKitten.Registry.Application;

public sealed class RegistryService(IActorRepository repository, IClock clock, ITicketingTransaction? transaction = null)
{
    private readonly object gate = new();

    public Actor RegisterActor(Actor actor) => Write(() =>
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.State == ActorState.Active) actor.RequireActivation();
        RequireSingleBoss(actor);
        repository.Register(actor);
        return actor;
    });

    public Actor UpdateProbe(ActorId actorId, ProbeResult probe) => Write(() =>
    {
        var updated = Required(actorId).WithProbe(probe, clock.UtcNow);
        repository.Update(updated);
        return updated;
    });

    public Actor SetState(ActorId actorId, ActorState state) => Write(() =>
    {
        var updated = Required(actorId).WithState(state, clock.UtcNow);
        repository.Update(updated);
        return updated;
    });

    public Actor? GetActor(ActorId actorId) => repository.Get(actorId);
    public IReadOnlyList<Actor> ListActors() => repository.GetAll();
    public bool CanAssign(ActorId actorId) => GetActor(actorId)?.State == ActorState.Active;
    public bool IsBoss(ActorId actorId) => GetActor(actorId) is
        { IsBoss: true, ActorKind: ActorKind.Human, State: ActorState.Active };
    public void RequireBoss(ActorId actorId)
    {
        if (!IsBoss(actorId)) throw new UnauthorizedAccessException("An active human boss is required.");
    }

    private Actor Required(ActorId actorId) => repository.Get(actorId) ??
        throw new KeyNotFoundException($"Actor '{actorId}' is not registered.");

    private void RequireSingleBoss(Actor actor)
    {
        if (actor.IsBoss && repository.GetAll().Any(a => a.IsBoss && a.ActorId != actor.ActorId))
            throw new InvalidOperationException("Only one boss may be registered.");
    }

    private T Write<T>(Func<T> action)
    {
        lock (gate)
        {
            using var scope = transaction?.Begin();
            var result = action();
            scope?.Commit();
            return result;
        }
    }
}
