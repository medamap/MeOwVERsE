using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Domain;

namespace MeOwVERsE.KittenKitten.Registry.Infrastructure;

public sealed class InMemoryActorRepository : IActorRepository
{
    private readonly object gate = new();
    private readonly Dictionary<ActorId, Actor> actors = new();
    public Actor? Get(ActorId actorId) { lock (gate) return actors.GetValueOrDefault(actorId); }
    public IReadOnlyList<Actor> GetAll()
    {
        lock (gate) return Array.AsReadOnly(actors.Values.OrderBy(a => a.ActorId.Value, StringComparer.Ordinal).ToArray());
    }
    public void Register(Actor actor)
    {
        lock (gate)
        {
            Validate(actor);
            if (!actors.TryAdd(actor.ActorId, actor)) throw new InvalidOperationException("Actor already exists.");
        }
    }
    public void Update(Actor actor)
    {
        lock (gate)
        {
            Validate(actor);
            if (!actors.ContainsKey(actor.ActorId)) throw new KeyNotFoundException("Actor is not registered.");
            actors[actor.ActorId] = actor;
        }
    }
    private void Validate(Actor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.IsBoss && actors.Values.Any(a => a.IsBoss && a.ActorId != actor.ActorId))
            throw new InvalidOperationException("Only one boss may be registered.");
    }
}
