using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Judgment.Infrastructure;

public sealed class SqliteVerdictLedger(SqliteTicketingDatabase database) : IVerdictLedger
{
    public RecordedVerdict Append(Verdict verdict) => database.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(verdict);
        database.RequireNonSystemActor(verdict.JudgeActorId);
        // BEGIN IMMEDIATE is owned by the shared DB, before any reads, even for direct port callers.
        var history = Read("ticket_id=$id", verdict.TicketId.Value);
        if (verdict.ReversesVerdictId is { } target && !history.Any(v => v.VerdictId == target))
            throw new InvalidOperationException("Reversal target must exist on the same ticket.");
        var linked = verdict.WithPreviousHash(history.LastOrDefault()?.EntryHash ?? "");
        var count = linked.Decision == VerdictDecision.Reject
            ? 1 + history.Reverse().TakeWhile(v => v.Decision == VerdictDecision.Reject && v.ReasonCode == linked.ReasonCode).Count()
            : 0;
        database.Execute("""
            INSERT INTO verdicts(verdict_id,ticket_id,stage,decision,reason_code,reason,reason_location,
                judge_actor_id,model,session_ref,decided_at,reverses_verdict_id,prev_hash,entry_hash)
            VALUES($id,$ticket,$stage,$decision,$code,$reason,$location,$judge,$model,$session,$time,$reverses,$previous,$hash)
            """, ("$id", linked.VerdictId.ToString("D")), ("$ticket", linked.TicketId.Value),
            ("$stage", Name(linked.Stage)), ("$decision", Name(linked.Decision)), ("$code", linked.ReasonCode),
            ("$reason", linked.Reason), ("$location", linked.ReasonLocation), ("$judge", linked.JudgeActorId.Value),
            ("$model", linked.Model), ("$session", linked.SessionRef), ("$time", Utc(linked.DecidedAt)),
            ("$reverses", linked.ReversesVerdictId?.ToString("D")), ("$previous", linked.PrevHash), ("$hash", linked.EntryHash));
        database.Execute("""
            UPDATE tickets SET reject_count=$count,last_reject_reason_code=$code WHERE ticket_id=$ticket
            """, ("$count", count), ("$code", count == 0 ? null : linked.ReasonCode), ("$ticket", linked.TicketId.Value));
        return new RecordedVerdict(linked, count, count >= 2);
    });

    public Verdict? Get(Guid verdictId) => database.Run(() => Read("verdict_id=$id", verdictId.ToString("D")).SingleOrDefault());
    public IReadOnlyList<Verdict> GetByTicket(TicketId ticketId) => database.Run(() => Read("ticket_id=$id", ticketId.Value));
    public IReadOnlyList<Verdict> GetAll() => database.Run(() => Read("1=1", null));
    public string GetLatestHash(TicketId ticketId) => database.Run(() =>
    {
        using var command = database.Command("SELECT entry_hash FROM verdicts WHERE ticket_id=$id ORDER BY rowid DESC LIMIT 1", ("$id", ticketId.Value));
        return (string?)command.ExecuteScalar() ?? "";
    });

    private IReadOnlyList<Verdict> Read(string predicate, string? value)
    {
        using var command = database.Command("""
            SELECT verdict_id,ticket_id,stage,decision,reason_code,reason,judge_actor_id,model,session_ref,
                decided_at,reverses_verdict_id,reason_location,prev_hash,entry_hash FROM verdicts WHERE
            """ + " " + predicate + " ORDER BY rowid", ("$id", value));
        using var reader = command.ExecuteReader();
        List<Verdict> result = [];
        while (reader.Read()) result.Add(Verdict.Restore(Guid.Parse(reader.GetString(0)), new(reader.GetString(1)),
            EnumValue<VerdictStage>(reader.GetString(2)), EnumValue<VerdictDecision>(reader.GetString(3)),
            Optional(reader, 4), reader.GetString(5), new(reader.GetString(6)), reader.GetString(7), reader.GetString(8),
            Time(reader.GetString(9)), Optional(reader, 10) is { } target ? Guid.Parse(target) : null,
            Optional(reader, 11), reader.GetString(12), reader.GetString(13)));
        return result.AsReadOnly();
    }
}
