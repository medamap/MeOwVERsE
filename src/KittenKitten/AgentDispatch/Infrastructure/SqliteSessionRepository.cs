using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

public sealed class SqliteSessionRepository(SqliteTicketingDatabase database) : ISessionRepository
{
    public void Create(ExecutionSession session) => database.Run(() =>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(session.ExternalSessionId);
        database.Execute("""
            INSERT INTO sessions(session_id,external_session_id,ticket_id,worker_actor_id,cli_kind,model,
                started_at,ended_at,exit_code,error_kind,capture_provenance)
            VALUES($id,$external,$ticket,$actor,$cli,$model,$started,$ended,$exit,$error,$provenance)
            """, ("$id", session.SessionId.ToString()), ("$external", session.ExternalSessionId),
            ("$ticket", session.TicketId.Value), ("$actor", session.WorkerActorId.Value),
            ("$cli", Name(session.CliKind)), ("$model", session.Model), ("$started", Utc(session.StartedAt)),
            ("$ended", session.EndedAt is { } end ? Utc(end) : null), ("$exit", session.ExitCode),
            ("$error", session.ErrorKind?.ToString()), ("$provenance", session.CaptureProvenance));
        return true;
    });

    public void End(Guid sessionId, DateTimeOffset endedAt, int? exitCode, ErrorKind? errorKind) => database.Run(() =>
    {
        database.Execute("""
            UPDATE sessions SET ended_at=$ended,exit_code=$exit,error_kind=$error
            WHERE session_id=$id AND ended_at IS NULL
            """, ("$id", sessionId.ToString()), ("$ended", Utc(endedAt)), ("$exit", exitCode),
            ("$error", errorKind?.ToString()));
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
                capture_provenance,ended_at,exit_code,error_kind FROM sessions WHERE
            """ + " " + predicate + " ORDER BY rowid", ("$id", id));
        using var reader = command.ExecuteReader();
        List<ExecutionSession> result = [];
        while (reader.Read())
        {
            var ended = Optional(reader, 8);
            var error = Optional(reader, 10);
            result.Add(new(Guid.Parse(reader.GetString(0)), reader.GetString(1), new(reader.GetString(2)),
                new(reader.GetString(3)), EnumValue<CliKind>(reader.GetString(4)), reader.GetString(5),
                Time(reader.GetString(6)), reader.GetString(7), ended is null ? null : Time(ended),
                reader.IsDBNull(9) ? null : reader.GetInt32(9), error is null ? null : EnumValue<ErrorKind>(error)));
        }
        return result.AsReadOnly();
    }
}
