using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed class SqliteTicketEventStore(SqliteTicketingDatabase database) : ITicketEventStore
{
    // Primitive payload fields preserve the complete 0104 event without serializing aggregate internals.
    private sealed record Payload(TicketStatus? From, TicketStatus? To, string? Reason, string? AuthorizationRef,
        string? ApprovedBy, string? SessionRef, string? RelationFrom, string? RelationTo, RelationKind? RelationKind, Guid? ReportId = null, Guid? VerdictId = null,
        bool EscalationWarning = false, string? ReasonCode = null, int? RejectCount = null, Guid? ArchiveId = null, HandoffEvidence? Handoff = null, VcsEvidence? Vcs = null, GuidanceEvidence? Guidance = null, DelegationEvidence? Delegation = null, ProgressEvidence? Progress = null);

    public void Append(TicketEvent ticketEvent) => database.Run(() =>
    {
        var payload = new Payload(ticketEvent.From, ticketEvent.To, ticketEvent.Reason, ticketEvent.AuthorizationRef,
            ticketEvent.ApprovedBy?.Value, ticketEvent.SessionRef, ticketEvent.Relation?.From.Value,
            ticketEvent.Relation?.To.Value, ticketEvent.Relation?.Kind, ticketEvent.ReportId, ticketEvent.VerdictId,
            ticketEvent.EscalationWarning, ticketEvent.ReasonCode, ticketEvent.RejectCount, ticketEvent.ArchiveId, ticketEvent.Handoff, ticketEvent.Vcs, ticketEvent.Guidance, ticketEvent.Delegation, ticketEvent.Progress);
        database.Execute("""
            INSERT INTO events(event_id,occurred_at,actor_id,ticket_id,event_kind,payload_json,is_manual,is_force)
            VALUES($id,$time,$actor,$ticket,$kind,$payload,$manual,$force)
            """, ("$id", ticketEvent.EventId.ToString("D")), ("$time", Utc(ticketEvent.OccurredAt)),
            ("$actor", ticketEvent.ActorId.Value), ("$ticket", ticketEvent.TicketId.Value), ("$kind", Name(ticketEvent.EventKind)),
            ("$payload", JsonSerializer.Serialize(payload)), ("$manual", ticketEvent.IsManual), ("$force", ticketEvent.IsForce));
        database.MarkEventsChanged();
        return true;
    });

    public IReadOnlyList<TicketEvent> GetAll() => database.Run(() =>
    {
        using var command = database.Command("SELECT event_id,occurred_at,actor_id,ticket_id,event_kind,payload_json,is_manual,is_force FROM events ORDER BY rowid");
        using var reader = command.ExecuteReader();
        var result = new List<TicketEvent>();
        while (reader.Read())
        {
            var payload = JsonSerializer.Deserialize<Payload>(reader.GetString(5)) ?? throw new InvalidDataException("Missing ticket event payload.");
            result.Add(new(Guid.Parse(reader.GetString(0)), Time(reader.GetString(1)), new(reader.GetString(2)),
                reader.IsDBNull(3) ? default : new(reader.GetString(3)), EnumValue<TicketEventKind>(reader.GetString(4)), payload.From, payload.To, payload.Reason,
                reader.GetBoolean(6), reader.GetBoolean(7), payload.AuthorizationRef,
                payload.ApprovedBy is null ? null : new ActorId(payload.ApprovedBy), payload.SessionRef,
                payload.RelationFrom is null ? null : new TicketRelation(new(payload.RelationFrom), new(payload.RelationTo!), payload.RelationKind!.Value), payload.ReportId,
                payload.VerdictId, payload.EscalationWarning, payload.ReasonCode, payload.RejectCount, payload.ArchiveId, payload.Handoff, payload.Vcs, payload.Guidance, payload.Delegation, payload.Progress));
        }
        return (IReadOnlyList<TicketEvent>)result.AsReadOnly();
    });
}
