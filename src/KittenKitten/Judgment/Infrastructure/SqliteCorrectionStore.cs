using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Judgment.Infrastructure;

/// <summary>Persists correction instructions (CORRECT-1). The verdict ledger is not touched:
/// corrections live in their own table so the ledger and its hash chain stay immutable.</summary>
public sealed class SqliteCorrectionStore(SqliteTicketingDatabase database) : ICorrectionStore
{
    public Correction InsertPending(Correction correction) => database.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(correction);
        if (correction.State != CorrectionState.Pending)
            throw new ArgumentException("A stored correction starts out pending.");
        var time = Utc(correction.CreatedAt);
        database.Execute("""
            INSERT INTO corrections(correction_id,ticket_id,source,verdict_id,author,session,prompt,state,
                superseded_by,delivered_session_id,created_at,updated_at)
            VALUES($id,$ticket,$source,$verdict,$author,$session,$prompt,'pending',NULL,NULL,$created,$updated)
            """, ("$id", correction.CorrectionId.ToString("D")), ("$ticket", correction.TicketId.Value),
            ("$source", Correction.SourceToken(correction.Source)),
            ("$verdict", correction.VerdictId?.ToString("D")), ("$author", correction.Author),
            ("$session", correction.Session), ("$prompt", correction.Prompt),
            ("$created", time), ("$updated", time));
        return correction;
    });

    public Correction? GetPending(TicketId ticketId) => database.Run(() =>
        Read("ticket_id=$id AND state='pending'", ticketId.Value).SingleOrDefault());

    public IReadOnlyList<Correction> GetByTicket(TicketId ticketId) =>
        database.Run(() => Read("ticket_id=$id", ticketId.Value));

    public void MarkConsumed(Guid correctionId, CorrectionState state, string sessionId, DateTimeOffset now) => database.Run(() =>
    {
        if (state == CorrectionState.Pending) throw new ArgumentException("A consumed correction is delivered or superseded.");
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        database.Execute("""
            UPDATE corrections SET state=$state,delivered_session_id=$session,updated_at=$updated
            WHERE correction_id=$id
            """, ("$id", correctionId.ToString("D")), ("$state", Correction.Token(state)), ("$session", sessionId),
            ("$updated", Utc(now)));
        return true;
    });

    public int SupersedePending(TicketId ticketId, DateTimeOffset now) => database.Run(() =>
    {
        // A supersession by a newer verdict records no session: no run consumed the correction.
        using var command = database.Command("""
            UPDATE corrections SET state='superseded',delivered_session_id=NULL,updated_at=$updated
            WHERE ticket_id=$id AND state='pending'
            """, ("$id", ticketId.Value), ("$updated", Utc(now)));
        return command.ExecuteNonQuery();
    });

    public void SupersedeOne(Guid correctionId, Guid supersededBy, DateTimeOffset now) => database.Run(() =>
    {
        using var command = database.Command("""
            UPDATE corrections SET state='superseded',superseded_by=$by,updated_at=$updated
            WHERE correction_id=$id AND state='pending'
            """, ("$id", correctionId.ToString("D")), ("$by", supersededBy.ToString("D")), ("$updated", Utc(now)));
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("Only a pending correction can be superseded by name.");
        return true;
    });

    public (int Pending, int Delivered, int Superseded) CountByState(TicketId ticketId) => database.Run(() =>
    {
        using var command = database.Command("""
            SELECT state,COUNT(*) FROM corrections WHERE ticket_id=$id GROUP BY state
            """, ("$id", ticketId.Value));
        using var reader = command.ExecuteReader();
        int pending = 0, delivered = 0, superseded = 0;
        while (reader.Read())
        {
            var count = (int)reader.GetInt64(1);
            switch (Correction.Parse(reader.GetString(0)))
            {
                case CorrectionState.Pending: pending = count; break;
                case CorrectionState.Delivered: delivered = count; break;
                case CorrectionState.Superseded: superseded = count; break;
            }
        }
        return (pending, delivered, superseded);
    });

    private IReadOnlyList<Correction> Read(string predicate, string ticketId)
    {
        using var command = database.Command("""
            SELECT correction_id,ticket_id,source,verdict_id,author,session,prompt,state,superseded_by,
                delivered_session_id,created_at,updated_at FROM corrections WHERE
            """ + " " + predicate + " ORDER BY rowid", ("$id", ticketId));
        using var reader = command.ExecuteReader();
        List<Correction> result = [];
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), new(reader.GetString(1)),
            Correction.ParseSource(reader.GetString(2)), OptionalGuid(reader, 3), reader.GetString(4),
            Optional(reader, 5), reader.GetString(6), Correction.Parse(reader.GetString(7)),
            OptionalGuid(reader, 8), Optional(reader, 9), Time(reader.GetString(10)), Time(reader.GetString(11))));
        return result.AsReadOnly();
    }

    private static Guid? OptionalGuid(Microsoft.Data.Sqlite.SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : Guid.Parse(reader.GetString(index));
}
