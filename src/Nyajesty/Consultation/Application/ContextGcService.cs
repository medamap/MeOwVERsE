using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Application;

public sealed class ContextGcService(IContextGenerationCollector storage, ITicketEventStore events, IClock clock)
{
    public ContextGcResult Prune(ActorId actor, int keep = 5, double minAgeHours = 24, bool dryRun = false)
    {
        if (keep < 1) throw new ArgumentOutOfRangeException(nameof(keep), "Keep must be at least 1.");
        if (!double.IsFinite(minAgeHours) || minAgeHours < 0)
            throw new ArgumentOutOfRangeException(nameof(minAgeHours), "Minimum age must be finite and nonnegative.");
        ArgumentException.ThrowIfNullOrWhiteSpace(actor.Value);
        return storage.Prune(actor, clock.UtcNow, keep, minAgeHours, dryRun, result =>
            events.Append(new(Guid.NewGuid(), result.OccurredAt, actor, default,
                TicketEventKind.ContextGenerationsPruned, Reason: JsonSerializer.Serialize(result))));
    }
}
