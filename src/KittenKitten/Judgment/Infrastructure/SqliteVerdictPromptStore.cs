using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Judgment.Infrastructure;

/// <summary>Persists the prompt written at rejection time. The verdict ledger is not touched:
/// the prompt lives in its own table so the ledger and its hash chain stay immutable.</summary>
public sealed class SqliteVerdictPromptStore(SqliteTicketingDatabase database) : IVerdictPromptStore
{
    public VerdictPrompt InsertPending(Guid verdictId, TicketId ticketId, string prompt, DateTimeOffset now) => database.Run(() =>
    {
        if (verdictId == Guid.Empty) throw new ArgumentException("Verdict ID is required.");
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var time = Utc(now);
        database.Execute("""
            INSERT INTO verdict_prompts(verdict_id,ticket_id,prompt,state,delivered_session_id,created_at,updated_at)
            VALUES($id,$ticket,$prompt,'pending',NULL,$created,$updated)
            """, ("$id", verdictId.ToString("D")), ("$ticket", ticketId.Value), ("$prompt", prompt),
            ("$created", time), ("$updated", time));
        return new VerdictPrompt(verdictId, ticketId, prompt, VerdictPromptState.Pending, null, now, now);
    });

    public VerdictPrompt? GetPending(TicketId ticketId) => database.Run(() =>
        Read("ticket_id=$id AND state='pending'", ticketId.Value).SingleOrDefault());

    public IReadOnlyList<VerdictPrompt> GetByTicket(TicketId ticketId) =>
        database.Run(() => Read("ticket_id=$id", ticketId.Value));

    public void MarkConsumed(Guid verdictId, VerdictPromptState state, string sessionId, DateTimeOffset now) => database.Run(() =>
    {
        if (state == VerdictPromptState.Pending) throw new ArgumentException("A consumed prompt is delivered or superseded.");
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        database.Execute("""
            UPDATE verdict_prompts SET state=$state,delivered_session_id=$session,updated_at=$updated
            WHERE verdict_id=$id
            """, ("$id", verdictId.ToString("D")), ("$state", VerdictPrompt.Token(state)), ("$session", sessionId),
            ("$updated", Utc(now)));
        return true;
    });

    public int SupersedePending(TicketId ticketId, DateTimeOffset now) => database.Run(() =>
    {
        // A supersession by a newer verdict records no session: no run consumed the prompt.
        using var command = database.Command("""
            UPDATE verdict_prompts SET state='superseded',delivered_session_id=NULL,updated_at=$updated
            WHERE ticket_id=$id AND state='pending'
            """, ("$id", ticketId.Value), ("$updated", Utc(now)));
        return command.ExecuteNonQuery();
    });

    private IReadOnlyList<VerdictPrompt> Read(string predicate, string ticketId)
    {
        using var command = database.Command("""
            SELECT verdict_id,ticket_id,prompt,state,delivered_session_id,created_at,updated_at FROM verdict_prompts WHERE
            """ + " " + predicate + " ORDER BY rowid", ("$id", ticketId));
        using var reader = command.ExecuteReader();
        List<VerdictPrompt> result = [];
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), new(reader.GetString(1)),
            reader.GetString(2), VerdictPrompt.Parse(reader.GetString(3)), Optional(reader, 4),
            Time(reader.GetString(5)), Time(reader.GetString(6))));
        return result.AsReadOnly();
    }
}
