using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;

using MeOwVERsE.KittenKitten.Registry.Application;

namespace MeOwVERsE.Nyajesty.Common.Application;

public sealed class BossAcceptanceService(RegistryService registry, JudgmentService judgment, IVerdictLedger verdicts, IClock clock, DelegationService? delegations = null)
{
    public RecordedVerdict Accept(TicketId id, ActorId actor, string reason, string session, string? delegation = null, string? project = null)
    {
        if (delegation is null) registry.RequireBoss(actor);
        else delegations?.Reconcile();
        if (verdicts.GetByTicket(id).LastOrDefault() is not { Stage: VerdictStage.FinalAudit, Decision: VerdictDecision.Accept })
            throw new InvalidOperationException("Boss acceptance requires a final audit acceptance.");
        return judgment.Submit(new(Guid.NewGuid(), id, VerdictStage.FinalAudit, VerdictDecision.Accept,
            null, reason, actor, "human", session, clock.UtcNow), finalizeAcceptance: true, delegation: delegation, project: project);
    }
}
