using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Domain;

public sealed record ContextGcResult(ActorId Actor, DateTimeOffset OccurredAt, bool DryRun,
    IReadOnlyList<string> Kept, IReadOnlyList<string> Deleted, IReadOnlyList<string> RecoveredTrash);

public interface IContextGenerationCollector
{
    // Inspect, rename and delete under the publication lock; audit before releasing it.
    ContextGcResult Prune(ActorId actor, DateTimeOffset now, int keep, double minAgeHours,
        bool dryRun, Action<ContextGcResult> audit);
}
