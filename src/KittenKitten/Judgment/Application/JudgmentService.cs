using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Domain;

namespace MeOwVERsE.KittenKitten.Judgment.Application;

public sealed class JudgmentService(IVerdictLedger ledger, ITicketRepository tickets,
    ITicketEventStore events, ITicketingTransaction transactions)
{
    // FinalAudit records an audit opinion. This operation never accepts or transitions a ticket.
    public RecordedVerdict RecordVerdict(Verdict verdict)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        using var transaction = transactions.Begin();
        if (tickets.Get(verdict.TicketId) is null) throw new InvalidOperationException("Ticket does not exist.");
        if (verdict.ReversesVerdictId is { } target &&
            (ledger.Get(target) is not { } original || original.TicketId != verdict.TicketId))
            throw new InvalidOperationException("Reversal target must exist on the same ticket.");
        var result = ledger.Append(verdict);
        var kind = verdict.ReversesVerdictId is not null ? TicketEventKind.VerdictReversed : TicketEventKind.VerdictRegistered;
        var recorded = new TicketEvent(Guid.NewGuid(), verdict.DecidedAt, verdict.JudgeActorId, verdict.TicketId,
            kind, Reason: verdict.Reason, SessionRef: verdict.SessionRef, VerdictId: verdict.VerdictId,
            EscalationWarning: result.EscalationWarning, ReasonCode: verdict.ReasonCode, RejectCount: result.RejectCount);
        events.Append(recorded);
        if (result.EscalationWarning)
            events.Append(recorded with { EventId = Guid.NewGuid(), EventKind = TicketEventKind.VerdictEscalationWarning });
        transaction.Commit();
        return result;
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
