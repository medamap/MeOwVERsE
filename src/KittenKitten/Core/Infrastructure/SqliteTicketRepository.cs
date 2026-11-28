using MeOwVERsE.KittenKitten.Core.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed class SqliteTicketRepository(SqliteTicketingDatabase database) : ITicketRepository
{
    public void Save(Ticket ticket) => database.Run(() =>
    {
        if (ticket.Assignee is { } assignee) database.RequireNonSystemActor(assignee);
        if (ticket.ImplementerParticipant is { } implementer) database.RequireRegisteredParticipant(implementer);
        if (ticket.AuditorParticipant is { } auditor) database.RequireRegisteredParticipant(auditor);
        database.Execute("""
            INSERT INTO tickets(ticket_id,title,kind,status,previous_status,assignee_actor_id,instruction_ref,created_at,updated_at,baseline_json,milestone_id,implementer_participant_id,auditor_participant_id)
            VALUES($id,$title,$kind,$status,$previous,$assignee,$instruction,$created,$updated,$baseline,$milestone,$implementer,$auditor)
            ON CONFLICT(ticket_id) DO UPDATE SET title=excluded.title,kind=excluded.kind,status=excluded.status,
                previous_status=excluded.previous_status,assignee_actor_id=excluded.assignee_actor_id,
                instruction_ref=excluded.instruction_ref,created_at=excluded.created_at,updated_at=excluded.updated_at,baseline_json=excluded.baseline_json,milestone_id=excluded.milestone_id,
                implementer_participant_id=excluded.implementer_participant_id,auditor_participant_id=excluded.auditor_participant_id
            """, ("$id", ticket.Id.Value), ("$title", ticket.Title), ("$kind", Name(ticket.Kind)),
            ("$status", Name(ticket.Status)), ("$previous", ticket.PreviousStatus is { } previous ? Name(previous) : null),
            ("$assignee", ticket.Assignee?.Value), ("$instruction", ticket.InstructionRef),
            ("$milestone", ticket.Milestone), ("$baseline", ticket.BaselineJson), ("$created", Utc(ticket.CreatedAt)), ("$updated", Utc(ticket.UpdatedAt)),
            ("$implementer", ticket.ImplementerParticipant?.Value), ("$auditor", ticket.AuditorParticipant?.Value));
        database.Execute("DELETE FROM ticket_relations WHERE from_ticket_id=$id", ("$id", ticket.Id.Value));
        foreach (var relation in ticket.Relations)
            database.Execute("INSERT INTO ticket_relations VALUES($from,$to,$kind)",
                ("$from", relation.From.Value), ("$to", relation.To.Value), ("$kind", Name(relation.Kind)));
        return true;
    });

    public Ticket? Get(TicketId id) => database.Run(() => Read(id).SingleOrDefault());
    public IReadOnlyList<Ticket> GetAll() => database.Run(() => Read(null));

    private IReadOnlyList<Ticket> Read(TicketId? id)
    {
        var relations = new List<TicketRelation>();
        using (var command = database.Command("SELECT from_ticket_id,to_ticket_id,relation_kind FROM ticket_relations ORDER BY rowid"))
        using (var reader = command.ExecuteReader())
            while (reader.Read()) relations.Add(new(new(reader.GetString(0)), new(reader.GetString(1)), EnumValue<RelationKind>(reader.GetString(2))));
        var byTicket = relations.ToLookup(r => r.From);
        using var ticketsCommand = database.Command("""
            SELECT ticket_id,title,kind,status,previous_status,assignee_actor_id,instruction_ref,created_at,updated_at,baseline_json,milestone_id,implementer_participant_id,auditor_participant_id
            FROM tickets
            """ + (id is null ? " ORDER BY rowid" : " WHERE ticket_id=$id"), ("$id", id?.Value));
        using var ticketsReader = ticketsCommand.ExecuteReader();
        var tickets = new List<Ticket>();
        while (ticketsReader.Read())
        {
            var ticketId = new TicketId(ticketsReader.GetString(0));
            var previous = Optional(ticketsReader, 4);
            var assignee = Optional(ticketsReader, 5);
            var implementer = Optional(ticketsReader, 11);
            var auditor = Optional(ticketsReader, 12);
            tickets.Add(Ticket.Restore(ticketId, ticketsReader.GetString(1), EnumValue<TicketKind>(ticketsReader.GetString(2)),
                Time(ticketsReader.GetString(7)), assignee is null ? null : new ActorId(assignee), Optional(ticketsReader, 6),
                EnumValue<TicketStatus>(ticketsReader.GetString(3)), previous is null ? null : EnumValue<TicketStatus>(previous),
                Time(ticketsReader.GetString(8)), byTicket[ticketId], Optional(ticketsReader, 9), Optional(ticketsReader, 10),
                implementer is null ? null : new ParticipantId(implementer), auditor is null ? null : new ParticipantId(auditor)));
        }
        return tickets.AsReadOnly();
    }
}
