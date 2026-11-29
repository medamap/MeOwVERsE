namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed partial class SqliteTicketingDatabase
{
    private const string ExecutionIntentSchema = """
        CREATE TABLE execution_intents (
            intent_id TEXT PRIMARY KEY NOT NULL, project_key TEXT NOT NULL, workspace TEXT NOT NULL,
            ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id), actor_id TEXT NOT NULL REFERENCES actors(actor_id),
            cli_kind TEXT NOT NULL, operation TEXT NOT NULL CHECK(operation IN ('spawn','resume')),
            request_schema INTEGER NOT NULL DEFAULT 1, request_json TEXT NOT NULL, request_hash TEXT NOT NULL,
            ticket_version TEXT NOT NULL, external_session_pk TEXT REFERENCES external_sessions(external_session_pk), expected_external_id TEXT,
            state TEXT NOT NULL CHECK(state IN ('reserved','launching','accepted','stopping','uncertain','finished','abandoned')),
            version INTEGER NOT NULL CHECK(version>0), proposed_attempt_id TEXT NOT NULL UNIQUE,
            attempt_id TEXT UNIQUE REFERENCES session_attempts(attempt_id), observed_external_id TEXT, capture_evidence TEXT,
            owner_nonce TEXT NOT NULL, owner_host TEXT NOT NULL, owner_boot TEXT, owner_pid INTEGER NOT NULL, owner_started_at TEXT NOT NULL,
            child_pid INTEGER, child_started_at TEXT, process_group TEXT, baseline_json TEXT,
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL, launching_at TEXT, id_observed_at TEXT,
            accepted_at TEXT, resolved_at TEXT, process_exit_observed_at TEXT, resolution_kind TEXT, completion_evidence TEXT);
        CREATE UNIQUE INDEX execution_project_active ON execution_intents(project_key)
            WHERE state IN ('reserved','launching','accepted','stopping','uncertain') AND cli_kind<>'manual';
        CREATE TABLE execution_intent_events (
            event_id INTEGER PRIMARY KEY AUTOINCREMENT, intent_id TEXT REFERENCES execution_intents(intent_id),
            attempt_id TEXT REFERENCES session_attempts(attempt_id), occurred_at TEXT NOT NULL,
            from_state TEXT, to_state TEXT, from_version INTEGER, to_version INTEGER,
            actor_id TEXT REFERENCES actors(actor_id), reason TEXT NOT NULL, evidence TEXT);
        CREATE TRIGGER execution_intent_events_no_update BEFORE UPDATE ON execution_intent_events
            BEGIN SELECT RAISE(ABORT,'execution intent events are append only'); END;
        CREATE TRIGGER execution_intent_events_no_delete BEFORE DELETE ON execution_intent_events
            BEGIN SELECT RAISE(ABORT,'execution intent events are append only'); END;
        """;
}
