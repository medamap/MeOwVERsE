using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

// Shared predicate for Doctor, Board, ContextFiles and handoff; pre-v11 snapshots remain readable.
public static class ManualOperationQuery
{
    public static string Predicate(bool hasNotes = true) => "e.is_manual=1" + (hasNotes
        ? " AND NOT EXISTS (SELECT 1 FROM manual_operation_notes n WHERE n.event_id=e.event_id AND n.acknowledged_by IS NOT NULL AND n.acknowledged_at IS NOT NULL)" : "");
}

public sealed class SqliteManualOperationStore(SqliteTicketingDatabase database, ITicketEventStore events) : IManualOperationStore
{
    public IReadOnlySet<Guid> ListUnacknowledged() => database.Run(() =>
    {
        using var command = database.Command("SELECT e.event_id FROM events e WHERE " + ManualOperationQuery.Predicate());
        using var reader = command.ExecuteReader();
        var ids = new HashSet<Guid>();
        while (reader.Read()) ids.Add(Guid.Parse(reader.GetString(0)));
        return (IReadOnlySet<Guid>)ids;
    });

    public IReadOnlySet<Guid> ListManualAfter(long eventSequence) => database.Run(() =>
    {
        using var command = database.Command("SELECT event_id FROM events WHERE is_manual=1 AND rowid>$sequence", ("$sequence", eventSequence));
        using var reader = command.ExecuteReader();
        var ids = new HashSet<Guid>();
        while (reader.Read()) ids.Add(Guid.Parse(reader.GetString(0)));
        return (IReadOnlySet<Guid>)ids;
    });

    public void Acknowledge(Guid eventId, ActorId actor, DateTimeOffset at) => database.Run(() =>
    {
        using var actorCheck = database.Command("SELECT 1 FROM actors WHERE actor_id=$actor AND state='active' AND actor_kind<>'system'", ("$actor", actor.Value));
        if (actorCheck.ExecuteScalar() is null) throw new UnauthorizedAccessException("An active registered auditor/operator is required.");
        var source = events.GetAll().SingleOrDefault(e => e.EventId == eventId && e.IsManual)
            ?? throw new ArgumentException("Manual event not found.");
        if (!ListUnacknowledged().Contains(eventId)) return false;
        database.Execute("INSERT INTO manual_operation_notes(note_id,event_id,acknowledged_by,acknowledged_at) VALUES($id,$id,$actor,$at) ON CONFLICT(event_id) DO UPDATE SET acknowledged_by=excluded.acknowledged_by,acknowledged_at=excluded.acknowledged_at",
            ("$actor", actor.Value), ("$at", SqliteTicketingDatabase.Utc(at)), ("$id", eventId.ToString("D")));
        events.Append(new(Guid.NewGuid(), at, actor, source.TicketId, TicketEventKind.ManualOperationAcknowledged,
            Reason: $"acknowledged manual event:{eventId:D}"));
        return true;
    });
}
