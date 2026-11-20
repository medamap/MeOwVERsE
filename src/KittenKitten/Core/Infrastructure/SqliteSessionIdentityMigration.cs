using System.Text.Json;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed partial class SqliteTicketingDatabase
{
    private const string LegacyColumns = "session_id,external_session_id,ticket_id,worker_actor_id,cli_kind,model,started_at,ended_at,exit_code,error_kind,capture_provenance";
    private sealed record SessionMigrationEvidence(string Sessions, string Events, string Verdicts);

    private string Snapshot(string sql)
    {
        using var command = Command(sql); using var reader = command.ExecuteReader();
        var rows = new List<object?[]>();
        while (reader.Read())
            rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? null : reader.GetValue(i)).ToArray());
        return JsonSerializer.Serialize(rows);
    }

    private SessionMigrationEvidence PrepareSessionIdentityMigration()
    {
        var conflicts = new List<string>();
        using (var command = Command("""
            SELECT s.external_session_id,group_concat(s.session_id),
                count(DISTINCT s.ticket_id),count(DISTINCT s.worker_actor_id),count(DISTINCT s.cli_kind),
                sum(s.ended_at IS NULL),
                sum(NOT EXISTS(SELECT 1 FROM tickets t WHERE t.ticket_id=s.ticket_id)),
                sum(NOT EXISTS(SELECT 1 FROM actors a WHERE a.actor_id=s.worker_actor_id))
            FROM sessions s GROUP BY s.external_session_id
            HAVING count(DISTINCT s.ticket_id)>1 OR count(DISTINCT s.worker_actor_id)>1
                OR count(DISTINCT s.cli_kind)>1 OR sum(s.ended_at IS NULL)>1
                OR sum(NOT EXISTS(SELECT 1 FROM tickets t WHERE t.ticket_id=s.ticket_id))>0
                OR sum(NOT EXISTS(SELECT 1 FROM actors a WHERE a.actor_id=s.worker_actor_id))>0
            ORDER BY min(s.rowid)
            """))
        using (var reader = command.ExecuteReader())
            while (reader.Read()) conflicts.Add($"external_id={JsonSerializer.Serialize(reader.GetString(0))}; attempts={reader.GetString(1)}; tickets={reader.GetInt64(2)}; owners={reader.GetInt64(3)}; clis={reader.GetInt64(4)}; unfinished={reader.GetInt64(5)}; missing_ticket={reader.GetInt64(6)}; missing_owner={reader.GetInt64(7)}");
        using (var command = Command("SELECT ticket_id,group_concat(external_session_id) FROM sessions WHERE ended_at IS NULL GROUP BY ticket_id HAVING count(*)>1"))
        using (var reader = command.ExecuteReader())
            while (reader.Read()) conflicts.Add($"active ticket={reader.GetString(0)}; external_ids={reader.GetString(1)}");
        if (conflicts.Count != 0)
            throw new InvalidOperationException("Migration 0017 session identity conflicts (entire migration rolled back):\n" + string.Join('\n', conflicts));
        return new(Snapshot($"SELECT rowid,{LegacyColumns} FROM sessions ORDER BY rowid"),
            Snapshot("SELECT rowid,* FROM events ORDER BY rowid"), Snapshot("SELECT rowid,* FROM verdicts ORDER BY rowid"));
    }

    private void VerifySessionIdentityMigration(SessionMigrationEvidence before)
    {
        if (before.Sessions != Snapshot($"SELECT recorded_order,{LegacyColumns} FROM sessions ORDER BY recorded_order") ||
            before.Events != Snapshot("SELECT rowid,* FROM events ORDER BY rowid") ||
            before.Verdicts != Snapshot("SELECT rowid,* FROM verdicts ORDER BY rowid"))
            throw new InvalidOperationException("Migration 0017 changed legacy session values, event payloads or verdict chain hashes.");
    }

    private const string SessionIdentitySchema = """
        CREATE TABLE external_sessions (
            external_session_pk TEXT PRIMARY KEY NOT NULL,
            external_session_id TEXT NOT NULL UNIQUE,
            ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            owner_actor_id TEXT NOT NULL REFERENCES actors(actor_id), cli_kind TEXT NOT NULL,
            external_created_at TEXT, first_observed_at TEXT NOT NULL, recorded_at TEXT NOT NULL,
            binding_ref TEXT,
            UNIQUE(external_session_pk,ticket_id,owner_actor_id,cli_kind));
        CREATE TABLE session_attempts (
            attempt_id TEXT PRIMARY KEY NOT NULL, external_session_pk TEXT NOT NULL,
            attempt_no INTEGER NOT NULL CHECK(attempt_no>0),
            ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            worker_actor_id TEXT NOT NULL REFERENCES actors(actor_id), cli_kind TEXT NOT NULL,
            model TEXT NOT NULL, started_at TEXT NOT NULL, ended_at TEXT, exit_code INTEGER,
            error_kind TEXT, capture_provenance TEXT NOT NULL,
            operation TEXT NOT NULL CHECK(operation IN ('spawn','resume','unknown')),
            outcome TEXT NOT NULL CHECK(outcome IN ('succeeded','interrupted','failed','unknown')),
            legacy_order INTEGER, recorded_order INTEGER NOT NULL UNIQUE,
            UNIQUE(external_session_pk,attempt_no),
            FOREIGN KEY(external_session_pk,ticket_id,worker_actor_id,cli_kind)
                REFERENCES external_sessions(external_session_pk,ticket_id,owner_actor_id,cli_kind));
        CREATE UNIQUE INDEX session_attempts_active_body ON session_attempts(external_session_pk) WHERE ended_at IS NULL;
        CREATE UNIQUE INDEX session_attempts_active_ticket ON session_attempts(ticket_id) WHERE ended_at IS NULL;
        CREATE INDEX session_attempts_actor ON session_attempts(worker_actor_id,ended_at);
        INSERT INTO external_sessions(external_session_pk,external_session_id,ticket_id,owner_actor_id,cli_kind,first_observed_at,recorded_at)
            SELECT s.session_id,s.external_session_id,s.ticket_id,s.worker_actor_id,s.cli_kind,s.started_at,
                strftime('%Y-%m-%dT%H:%M:%fZ','now')
            FROM sessions s WHERE s.rowid=(SELECT min(first.rowid) FROM sessions first WHERE first.external_session_id=s.external_session_id)
            ORDER BY s.rowid;
        INSERT INTO session_attempts(attempt_id,external_session_pk,attempt_no,ticket_id,worker_actor_id,cli_kind,
            model,started_at,ended_at,exit_code,error_kind,capture_provenance,operation,outcome,legacy_order,recorded_order)
            SELECT s.session_id,e.external_session_pk,
                row_number() OVER (PARTITION BY s.external_session_id ORDER BY s.rowid),
                s.ticket_id,s.worker_actor_id,s.cli_kind,s.model,s.started_at,s.ended_at,s.exit_code,s.error_kind,
                s.capture_provenance,'unknown','unknown',s.rowid,s.rowid
            FROM sessions s JOIN external_sessions e ON e.external_session_id=s.external_session_id ORDER BY s.rowid;
        DROP TABLE sessions;
        CREATE VIEW sessions AS SELECT a.attempt_id AS session_id,e.external_session_id,a.ticket_id,
            a.worker_actor_id,a.cli_kind,a.model,a.started_at,a.ended_at,a.exit_code,a.error_kind,a.capture_provenance,
            a.external_session_pk,a.attempt_no,a.recorded_order,a.legacy_order,a.operation,a.outcome
            FROM session_attempts a JOIN external_sessions e ON e.external_session_pk=a.external_session_pk;
        """;
}
