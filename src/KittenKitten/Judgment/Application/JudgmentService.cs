using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Domain;

namespace MeOwVERsE.KittenKitten.Judgment.Application;

public sealed class JudgmentService(IVerdictLedger ledger, ITicketRepository tickets,
    ITicketEventStore events, ITicketingTransaction transactions, TicketingService ticketing,
    IExecutionRegistry? actorRegistry = null, ICorrectionStore? correctionStore = null)
{
    // FinalAudit records an audit opinion. This operation never accepts or transitions a ticket.
    public RecordedVerdict RecordVerdict(Verdict verdict)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        using var transaction = transactions.Begin();
        var result = Append(verdict);
        transaction.Commit();
        return result;
    }

    /// <summary>Records a verdict that carries the correction instruction written with it.
    /// The instruction waits in the prompt store for the next execution of the ticket.</summary>
    /// <param name="prompt">The correction instruction. Only a rejection carries one.</param>
    public RecordedVerdict SubmitWithPrompt(Verdict verdict, string? prompt)
    {
        if (prompt is not null && verdict.Decision != VerdictDecision.Reject)
            throw new ArgumentException("Only a reject verdict carries a correction instruction.");
        var recorded = Submit(verdict);
        ApplyPromptRules(verdict, prompt);
        return recorded;
    }

    /// <summary>Records a verdict with its correction instruction without changing the ticket state.
    /// The prompt rules are the same as for a submitted verdict.</summary>
    public RecordedVerdict RecordVerdictWithPrompt(Verdict verdict, string? prompt = null)
    {
        if (prompt is not null && verdict.Decision != VerdictDecision.Reject)
            throw new ArgumentException("Only a reject verdict carries a correction instruction.");
        RecordedVerdict recorded;
        using (var transaction = transactions.Begin())
        {
            recorded = Append(verdict);
            ApplyPromptRules(verdict, prompt);
            transaction.Commit();
        }
        return recorded;
    }

    /// <summary>A new verdict defines the ground to work from again, so the instruction waiting
    /// for the ticket is superseded before the new one is stored. The session stays null: no run
    /// consumed the superseded instruction.</summary>
    private void ApplyPromptRules(Verdict verdict, string? prompt)
    {
        if (correctionStore is null) return;
        correctionStore.SupersedePending(verdict.TicketId, verdict.DecidedAt);
        if (prompt is not null)
            correctionStore.InsertPending(new Correction(verdict.VerdictId, verdict.TicketId,
                CorrectionSource.Verdict, verdict.VerdictId, verdict.JudgeActorId.Value, verdict.SessionRef,
                prompt, CorrectionState.Pending, null, null, verdict.DecidedAt, verdict.DecidedAt));
    }

    private RecordedVerdict Append(Verdict verdict, string? authorization = null)
    {
        if (actorRegistry?.GetExecutionActor(verdict.JudgeActorId.Value)?.IsSystem == true)
            throw new InvalidOperationException("System actors cannot judge tickets.");
        if (tickets.Get(verdict.TicketId) is null) throw new InvalidOperationException("Ticket does not exist.");
        if (verdict.ReversesVerdictId is { } target &&
            (ledger.Get(target) is not { } original || original.TicketId != verdict.TicketId))
            throw new InvalidOperationException("Reversal target must exist on the same ticket.");
        var result = ledger.Append(verdict);
        var kind = verdict.ReversesVerdictId is not null ? TicketEventKind.VerdictReversed : TicketEventKind.VerdictRegistered;
        var recorded = new TicketEvent(Guid.NewGuid(), verdict.DecidedAt, verdict.JudgeActorId, verdict.TicketId,
            kind, Reason: verdict.Reason, SessionRef: verdict.SessionRef, VerdictId: verdict.VerdictId,
            EscalationWarning: result.EscalationWarning, ReasonCode: verdict.ReasonCode, RejectCount: result.RejectCount, AuthorizationRef: authorization);
        events.Append(recorded);
        if (result.EscalationWarning)
            events.Append(recorded with { EventId = Guid.NewGuid(), EventKind = TicketEventKind.VerdictEscalationWarning });
        return result;
    }

    /// <summary>Writes the signed verdict and its status change in one transaction.</summary>
    public RecordedVerdict Submit(Verdict verdict, bool finalizeAcceptance = false, string? delegation = null, string? project = null)
    {
        if (delegation is not null && (!finalizeAcceptance || verdict.Stage != VerdictStage.FinalAudit || verdict.Decision != VerdictDecision.Accept))
            throw new ArgumentException("Delegation is supported only for final acceptance.");
        void Validate()
        {
            var current = tickets.Get(verdict.TicketId) ?? throw new InvalidOperationException("Ticket does not exist.");
            var expected = verdict.Stage == VerdictStage.Stage1 ? TicketStatus.Processed : TicketStatus.InReview;
            if (current.Status != expected) throw new InvalidOperationException($"Verdict requires {expected}.");
            var previous = ledger.GetByTicket(verdict.TicketId).LastOrDefault();
            if (verdict.Stage == VerdictStage.FinalAudit && previous is { Stage: VerdictStage.FinalAudit } &&
                previous.Decision != verdict.Decision && verdict.ReversesVerdictId is null)
                throw new ArgumentException("Changing a verdict requires --reverses and a reason.");
        }
        // An audit acceptance is an opinion until the boss performs final acceptance.
        if (verdict.Stage == VerdictStage.FinalAudit && verdict.Decision == VerdictDecision.Accept && !finalizeAcceptance)
        {
            using var transaction = transactions.Begin();
            Validate();
            var result = Append(verdict);
            transaction.Commit();
            return result;
        }
        var target = verdict.Stage == VerdictStage.Stage1 ? TicketStatus.InReview : verdict.Decision switch
        {
            VerdictDecision.Accept => TicketStatus.Accepted,
            VerdictDecision.Reject => TicketStatus.Rejected,
            VerdictDecision.Fail => TicketStatus.Failed,
            _ => throw new ArgumentException("A reversal must specify its replacement result.")
        };
        RecordedVerdict? recorded = null;
        if (delegation is not null)
        {
            var delegated = ticketing.TransitionDelegatedWithPersistence(verdict.TicketId, verdict.JudgeActorId,
                delegation, project ?? throw new ArgumentException("Project required."),
                () => { Validate(); recorded = Append(verdict, delegation); }, verdict.Reason, verdict.SessionRef);
            if (!delegated.Success) throw new InvalidOperationException(delegated.Error);
            return recorded!;
        }
        var changed = ticketing.TransitionWithPersistence(verdict.TicketId, target, verdict.JudgeActorId,
            () => { Validate(); recorded = Append(verdict); }, verdict.Reason, verdict.SessionRef, isManual: finalizeAcceptance);
        if (!changed.Success) throw new InvalidOperationException(changed.Error);
        return recorded!;
    }

    public ChainVerificationResult VerifyChain(TicketId? ticketId = null)
    {
        try
        {
            var entries = ticketId is { } id ? ledger.GetByTicket(id) : ledger.GetAll();
            Dictionary<TicketId, string> previous = [];
            Dictionary<Guid, TicketId> seen = [];
            var count = 0;
            foreach (var entry in entries)
            {
                if (entry.PrevHash != previous.GetValueOrDefault(entry.TicketId, "") || entry.EntryHash != entry.ComputeHash())
                    return new(false, count, "Hash mismatch or missing/reordered verdict.", entry.VerdictId);
                if (entry.ReversesVerdictId is { } target && (!seen.TryGetValue(target, out var ticket) || ticket != entry.TicketId))
                    return new(false, count, "Missing or invalid reversal target.", entry.VerdictId);
                previous[entry.TicketId] = entry.EntryHash;
                seen.Add(entry.VerdictId, entry.TicketId);
                count++;
            }
            return new(true, count);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidDataException or OverflowException)
        {
            return new(false, 0, "Invalid stored verdict: " + ex.Message);
        }
    }
}
