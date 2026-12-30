namespace MeOwVERsE.Tests.Domain;

// Historical fixtures remove the 0018 seed/metadata and undo 0017 before replay.
internal static class LegacySessionSchema
{
    // Undo the external reference migration so a replay from an older schema can run again.
    // The new table is dropped and the migration marker is removed.
    internal const string RestoreV28 = """
        DROP TABLE IF EXISTS external_refs;
        DELETE FROM meta WHERE key='migration:0029';
        """;
    // Undo the corrections migration so a replay from an older schema can run again.
    // verdict_prompts is restored empty, corrections is dropped, the marker is removed.
    internal const string RestoreV27 = RestoreV28 + """
        CREATE TABLE verdict_prompts (
            verdict_id TEXT PRIMARY KEY NOT NULL REFERENCES verdicts(verdict_id),
            ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            prompt TEXT NOT NULL,
            state TEXT NOT NULL CHECK(state IN ('pending','delivered','superseded')),
            delivered_session_id TEXT,
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE INDEX verdict_prompts_ticket_state ON verdict_prompts(ticket_id,state);
        DROP TABLE IF EXISTS corrections;
        DELETE FROM meta WHERE key='migration:0028';
        """;
    // Undo the verdict prompt migration so a replay from an older schema can run again.
    // The new table is dropped and the migration marker is removed.
    internal const string RestoreV25 = RestoreV27 + """
        DROP TABLE IF EXISTS verdict_prompts;
        DELETE FROM meta WHERE key='migration:0027'; DELETE FROM meta WHERE key='migration:0026';
        """;
    // Undo the worker PID migration so a replay from an older schema can run again.
    // The sessions view is rebuilt without the new column and the attempt table loses it.
    internal const string RestoreV24 = RestoreV25 + """
        DROP VIEW sessions;
        CREATE VIEW sessions AS SELECT a.attempt_id AS session_id,e.external_session_id,a.ticket_id,
            a.worker_actor_id,a.cli_kind,a.model,a.started_at,a.ended_at,a.exit_code,a.error_kind,a.capture_provenance,
            a.external_session_pk,a.attempt_no,a.recorded_order,a.legacy_order,a.operation,a.outcome
            FROM session_attempts a JOIN external_sessions e ON e.external_session_pk=a.external_session_pk;
        ALTER TABLE session_attempts DROP COLUMN worker_pid;
        DELETE FROM meta WHERE key='migration:0025';
        """;
    // Undo the participant registry migration so a replay from an older schema can run again.
    internal const string RestoreV23 = RestoreV24 + """
        DROP TABLE IF EXISTS participant_actors;
        DROP TABLE IF EXISTS participants;
        ALTER TABLE tickets DROP COLUMN implementer_participant_id;
        ALTER TABLE tickets DROP COLUMN auditor_participant_id;
        ALTER TABLE archives DROP COLUMN summary;
        ALTER TABLE archives DROP COLUMN implementer_participant_id;
        ALTER TABLE archives DROP COLUMN auditor_participant_id;
        DELETE FROM meta WHERE key='migration:0024';
        """;
    internal const string RestoreV19 = RestoreV23 + """
        ALTER TABLE dev_milestones DROP COLUMN progress_note;
        ALTER TABLE dev_milestones DROP COLUMN progress_note_at;
        ALTER TABLE dev_milestones DROP COLUMN progress_note_by;
        DELETE FROM meta WHERE key IN ('migration:0020','migration:0021','migration:0022','migration:0023','selection_model');
        """;
    internal const string RestoreV16 = RestoreV19 + """
        DELETE FROM actors WHERE actor_id='system:zipdekure';
        CREATE TABLE sessions_legacy (
            session_id TEXT PRIMARY KEY NOT NULL, external_session_id TEXT NOT NULL,
            ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            worker_actor_id TEXT NOT NULL REFERENCES actors(actor_id), cli_kind TEXT NOT NULL,
            model TEXT NOT NULL, started_at TEXT NOT NULL, ended_at TEXT, exit_code INTEGER,
            error_kind TEXT, capture_provenance TEXT NOT NULL);
        INSERT INTO sessions_legacy SELECT session_id,external_session_id,ticket_id,worker_actor_id,cli_kind,
            model,started_at,ended_at,exit_code,error_kind,capture_provenance FROM sessions ORDER BY recorded_order;
        DROP VIEW sessions;
        DROP TABLE session_attempts;
        DROP TABLE external_sessions;
        ALTER TABLE sessions_legacy RENAME TO sessions;
        CREATE UNIQUE INDEX sessions_external_session_id ON sessions(external_session_id) WHERE ended_at IS NULL;
        CREATE UNIQUE INDEX sessions_active_ticket ON sessions(ticket_id) WHERE ended_at IS NULL;
        CREATE INDEX sessions_actor ON sessions(worker_actor_id,ended_at);
        DELETE FROM meta WHERE key IN ('migration:0017','migration:0018');
        DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='16' WHERE key='schema_version';

        """;
}
