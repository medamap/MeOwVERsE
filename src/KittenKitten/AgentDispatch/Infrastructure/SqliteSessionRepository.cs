using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

public sealed class SqliteSessionRepository(SqliteTicketingDatabase database) : ISessionRepository
{
    public bool ExternalSessionExists(string externalSessionId) => database.Run(() =>
    {
        using var command = database.Command("SELECT EXISTS(SELECT 1 FROM external_sessions WHERE external_session_id=$external)", ("$external", externalSessionId));
        return (long)command.ExecuteScalar()! != 0;
    });

    public void Create(ExecutionSession session) => database.Run(() =>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(session.ExternalSessionId);
        var body = session.ExternalSessionPk;
        // A resumed process attempt continues the recorded body; a manual attempt owns its own.
        if (session.Operation == "resume" && session.CliKind != CliKind.Manual)
        {
            using var lookup = database.Command("SELECT external_session_id,ticket_id,owner_actor_id,cli_kind FROM external_sessions WHERE external_session_pk=$pk", ("$pk", body));
            using var reader = lookup.ExecuteReader();
            if (!reader.Read() || reader.GetString(0) != session.ExternalSessionId || reader.GetString(1) != session.TicketId.Value ||
                reader.GetString(2) != session.WorkerActorId.Value || reader.GetString(3) != Name(session.CliKind))
                throw new InvalidOperationException("Recorded external session ownership differs or body is missing.");
        }
        else
        {
            if (body is null) body = Guid.NewGuid().ToString();
            database.Execute("""
                INSERT INTO external_sessions(external_session_pk,external_session_id,ticket_id,owner_actor_id,cli_kind,first_observed_at,recorded_at)
                VALUES($pk,$external,$ticket,$actor,$cli,$started,$recorded)
                """, ("$pk", body), ("$external", session.ExternalSessionId), ("$ticket", session.TicketId.Value),
                ("$actor", session.WorkerActorId.Value), ("$cli", Name(session.CliKind)), ("$started", Utc(session.StartedAt)),
                ("$recorded", Utc(DateTimeOffset.UtcNow)));
        }
        // Run uses BEGIN IMMEDIATE (or the caller's shared write transaction): neither counter consumes a value on rollback.
        database.Execute("""
            INSERT INTO session_attempts(attempt_id,external_session_pk,attempt_no,ticket_id,worker_actor_id,cli_kind,model,
                started_at,ended_at,exit_code,error_kind,capture_provenance,operation,outcome,recorded_order,worker_pid)
            VALUES($id,$pk,(SELECT COALESCE(MAX(attempt_no),0)+1 FROM session_attempts WHERE external_session_pk=$pk),
                $ticket,$actor,$cli,$model,$started,$ended,$exit,$error,$provenance,$operation,$outcome,
                (SELECT COALESCE(MAX(recorded_order),0)+1 FROM session_attempts),$pid)
            """, ("$id", session.SessionId.ToString()), ("$pk", body),
            ("$ticket", session.TicketId.Value), ("$actor", session.WorkerActorId.Value),
            ("$cli", Name(session.CliKind)), ("$model", session.Model), ("$started", Utc(session.StartedAt)),
            ("$ended", session.EndedAt is { } end ? Utc(end) : null), ("$exit", session.ExitCode),
            ("$error", session.ErrorKind?.ToString()), ("$provenance", session.CaptureProvenance),
            ("$operation", session.Operation), ("$outcome", session.Outcome), ("$pid", session.WorkerPid));
        return true;
    });

    public void End(Guid sessionId, DateTimeOffset endedAt, int? exitCode, ErrorKind? errorKind, string? outcome = null) => database.Run(() =>
    {
        database.Execute("""
            UPDATE session_attempts SET ended_at=$ended,exit_code=$exit,error_kind=$error,
                outcome=COALESCE($outcome,CASE WHEN $error IS NOT NULL THEN 'failed' WHEN $exit=0 THEN 'succeeded' ELSE 'interrupted' END)
            WHERE attempt_id=$id AND ended_at IS NULL
            """, ("$id", sessionId.ToString()), ("$ended", Utc(endedAt)), ("$exit", exitCode),
            ("$error", errorKind?.ToString()), ("$outcome", outcome));
        return true;
    });

    public ExecutionSession? Get(Guid sessionId) => database.Run(() =>
        Read("session_id=$id", sessionId.ToString()).SingleOrDefault());
    public IReadOnlyList<ExecutionSession> GetByTicket(TicketId ticketId) => database.Run(() =>
        Read("ticket_id=$id", ticketId.Value));
    public IReadOnlyList<ExecutionSession> GetUnfinishedByActor(ActorId actorId) => database.Run(() =>
        Read("worker_actor_id=$id AND ended_at IS NULL", actorId.Value));

    private IReadOnlyList<ExecutionSession> Read(string predicate, string id)
    {
        using var command = database.Command("""
            SELECT session_id,external_session_id,ticket_id,worker_actor_id,cli_kind,model,started_at,
                capture_provenance,ended_at,exit_code,error_kind,external_session_pk,attempt_no,recorded_order,operation,outcome,worker_pid FROM sessions WHERE
            """ + " " + predicate + " ORDER BY recorded_order", ("$id", id));
        using var reader = command.ExecuteReader();
        List<ExecutionSession> result = [];
        while (reader.Read())
        {
            var ended = Optional(reader, 8);
            var error = Optional(reader, 10);
            result.Add(new(Guid.Parse(reader.GetString(0)), reader.GetString(1), new(reader.GetString(2)),
                new(reader.GetString(3)), EnumValue<CliKind>(reader.GetString(4)), reader.GetString(5),
                Time(reader.GetString(6)), reader.GetString(7), ended is null ? null : Time(ended),
                reader.IsDBNull(9) ? null : reader.GetInt32(9), error is null ? null : EnumValue<ErrorKind>(error),
                reader.GetString(11), reader.GetInt32(12), reader.GetInt64(13), reader.GetString(14), reader.GetString(15),
                reader.IsDBNull(16) ? null : reader.GetInt32(16)));
        }
        return result.AsReadOnly();
    }
}
