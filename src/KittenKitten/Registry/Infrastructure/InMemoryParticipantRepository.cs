using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Domain;

namespace MeOwVERsE.KittenKitten.Registry.Infrastructure;

public sealed class InMemoryParticipantRepository(IActorRepository actors) : IParticipantRepository
{
    private readonly object gate = new();
    private readonly Dictionary<ParticipantId, Participant> participants = new();
    private readonly Dictionary<(ParticipantId Participant, ActorId Actor), bool> bindings = new();

    public Participant Register(Participant participant)
    {
        lock (gate)
        {
            ArgumentNullException.ThrowIfNull(participant);
            // Register-if-absent: the stored participant wins and is never overwritten.
            if (participants.TryGetValue(participant.ParticipantId, out var existing)) return existing;
            participants.Add(participant.ParticipantId, participant);
            return participant;
        }
    }

    public Participant? Get(ParticipantId id)
    {
        lock (gate) return participants.GetValueOrDefault(id);
    }

    public IReadOnlyList<Participant> GetAll()
    {
        lock (gate) return Array.AsReadOnly(participants.Values
            .OrderBy(p => p.ParticipantId.Value, StringComparer.Ordinal).ToArray());
    }

    public void BindActor(ParticipantId id, ActorId actorId)
    {
        lock (gate)
        {
            if (!participants.ContainsKey(id))
                throw new KeyNotFoundException($"Participant '{id}' is not registered.");
            // The actor ledger is authoritative; an unknown actor must fail explicitly.
            if (actors.Get(actorId) is null)
                throw new KeyNotFoundException($"Actor '{actorId}' is not registered.");
            bindings.TryAdd((id, actorId), true);
        }
    }

    public void UnbindActor(ParticipantId id, ActorId actorId)
    {
        lock (gate)
        {
            if (!participants.ContainsKey(id))
                throw new KeyNotFoundException($"Participant '{id}' is not registered.");
            bindings.Remove((id, actorId));
        }
    }

    public IReadOnlyList<ActorId> GetActors(ParticipantId id)
    {
        lock (gate) return Array.AsReadOnly(bindings.Keys.Where(b => b.Participant == id)
            .Select(b => b.Actor).OrderBy(a => a.Value, StringComparer.Ordinal).ToArray());
    }

    public IReadOnlyList<ParticipantId> GetParticipants(ActorId actorId)
    {
        lock (gate) return Array.AsReadOnly(bindings.Keys.Where(b => b.Actor == actorId)
            .Select(b => b.Participant).OrderBy(p => p.Value, StringComparer.Ordinal).ToArray());
    }
}
