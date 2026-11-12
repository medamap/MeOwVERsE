namespace MeOwVERsE.KittenKitten.Core.Domain;

public interface IManualOperationStore
{
    IReadOnlySet<Guid> ListUnacknowledged();
    IReadOnlySet<Guid> ListManualAfter(long eventSequence);
    void Acknowledge(Guid eventId, ActorId actor, DateTimeOffset at);
}
