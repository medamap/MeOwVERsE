using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Doctor.Domain;

namespace MeOwVERsE.KittenKitten.Doctor.Application;

public sealed class DoctorService(IDoctorSource source, IManualOperationStore manual, ITicketEventStore events, IClock clock)
{
    public IReadOnlyList<Diagnostic> Diagnose() => source.Diagnose(clock.UtcNow);
    public IReadOnlyList<StalledTicket> ListStalled(TimeSpan? age = null)
    {
        var duration = age ?? TimeSpan.FromDays(1);
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(age));
        return source.ListStalled(clock.UtcNow - duration);
    }
    public IReadOnlyList<TicketEvent> ListUnacknowledgedManualOps()
    {
        var pending = manual.ListUnacknowledged();
        return events.GetAll().Where(e => pending.Contains(e.EventId)).ToArray();
    }
    public void AcknowledgeManualOp(Guid eventId, ActorId actor) => manual.Acknowledge(eventId, actor, clock.UtcNow);
}
