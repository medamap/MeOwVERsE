using System.Globalization;
using MessagePipe;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using Microsoft.Data.Sqlite;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

/// <summary>Shared project DB connection, migrations and transaction boundary for Ticketing and Registry.</summary>
public sealed partial class SqliteTicketingDatabase : ITicketingTransaction, IDisposable
{
    private readonly object gate = new();
    private readonly SqliteConnection connection;
    private SqliteTransaction? transaction;
    private bool disposed;
    private readonly bool readOnly;
    private bool eventsChanged;
    private readonly IPublisher<ProjectEventsChanged>? changes;

    internal string DatabasePath => connection.DataSource;

    internal void MarkEventsChanged() => eventsChanged = true;

    public SqliteTicketingDatabase(string connectionString, IPublisher<ProjectEventsChanged>? changes = null, bool readOnly = false)
    {
        this.changes = changes;
        this.readOnly = readOnly;
        var builder = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        if (readOnly) builder.Mode = SqliteOpenMode.ReadOnly;
        connection = new SqliteConnection(builder.ToString());
        try
        {
            connection.Open();
            if (!readOnly) Migrate();
        }
        catch { connection.Dispose(); throw; }
    }

    public ITicketingTransactionScope Begin()
    {
        Monitor.Enter(gate);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (transaction is not null) throw new InvalidOperationException("Nested ticketing transactions are not supported.");
            // Writers acquire the lock before reading; diagnostic connections use deferred read transactions.
            transaction = connection.BeginTransaction(deferred: readOnly);
            return new Scope(this);
        }
        catch { Monitor.Exit(gate); throw; }
    }

    internal T Run<T>(Func<T> action)
    {
        lock (gate)
        {
            if (transaction is not null) return action();
            using var scope = Begin();
            var result = action();
            scope.Commit();
            return result;
        }
    }

    internal SqliteCommand Command(string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    internal void Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(sql, parameters);
        command.ExecuteNonQuery();
    }

    private void Migrate()
    {
        // SQLite parent-table rebuilds require FK enforcement off BEFORE BEGIN.
        // This connection is private during construction. Validate the complete
        // migrated graph before commit, and restore enforcement even on failure.
        Execute("PRAGMA foreign_keys = OFF");
        try { ApplyMigrations(); }
        finally { Execute("PRAGMA foreign_keys = ON"); }
    }

    private void ApplyMigrations()
    {
        using var scope = Begin();
        Execute("CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL)");
        using var versionCommand = Command("SELECT value FROM meta WHERE key = 'schema_version'");
        var version = int.Parse((string?)versionCommand.ExecuteScalar() ?? "0", CultureInfo.InvariantCulture);
        if (version < 0 || version > Migrations.Length)
            throw new InvalidOperationException($"Unsupported ticketing schema version: {version}.");
        for (var next = version + 1; next <= Migrations.Length; next++)
        {
            var evidence = next == 17 ? PrepareSessionIdentityMigration() : null;
            Execute(Migrations[next - 1]);
            if (evidence is not null) VerifySessionIdentityMigration(evidence);
            Execute("INSERT INTO meta(key,value) VALUES($key,$value)",
                ("$key", $"migration:{next:D4}"), ("$value", Utc(DateTimeOffset.UtcNow)));
            Execute("INSERT INTO meta(key,value) VALUES('schema_version',$version) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
                ("$version", next.ToString(CultureInfo.InvariantCulture)));
        }
        using (var check = Command("PRAGMA foreign_key_check"))
        using (var reader = check.ExecuteReader())
            if (reader.Read()) throw new InvalidOperationException("Migration would leave invalid foreign keys.");
        scope.Commit();
    }

    private static readonly string[] Migrations =
    ["""
        CREATE TABLE tickets (
            ticket_id TEXT PRIMARY KEY NOT NULL, title TEXT NOT NULL, kind TEXT NOT NULL,
            status TEXT NOT NULL, previous_status TEXT, assignee_actor_id TEXT, instruction_ref TEXT,
            baseline_json TEXT, reject_count INTEGER NOT NULL DEFAULT 0, last_reject_reason_code TEXT,
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE TABLE ticket_relations (
            from_ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id) DEFERRABLE INITIALLY DEFERRED,
            to_ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id) DEFERRABLE INITIALLY DEFERRED,
            relation_kind TEXT NOT NULL, PRIMARY KEY(from_ticket_id,to_ticket_id,relation_kind));
        CREATE TABLE events (
            event_id TEXT PRIMARY KEY NOT NULL, occurred_at TEXT NOT NULL, actor_id TEXT NOT NULL,
            ticket_id TEXT REFERENCES tickets(ticket_id), event_kind TEXT NOT NULL,
            payload_json TEXT NOT NULL, is_manual INTEGER NOT NULL, is_force INTEGER NOT NULL);
        CREATE INDEX events_ticket_id ON events(ticket_id);
        CREATE TABLE force_authorizations (
            authorization_id TEXT PRIMARY KEY NOT NULL, kind TEXT NOT NULL, scope_json TEXT NOT NULL,
            granted_by TEXT NOT NULL, granted_at TEXT NOT NULL, expires_at TEXT, note TEXT, revoked_at TEXT);
        CREATE TABLE force_operations (
            operation_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            from_status TEXT NOT NULL, to_status TEXT NOT NULL, authorization_id TEXT NOT NULL,
            executed_by TEXT NOT NULL, approved_by TEXT NOT NULL, reason TEXT NOT NULL, executed_at TEXT NOT NULL);
        """,
        """
        CREATE TABLE actors (
            actor_id TEXT PRIMARY KEY NOT NULL, display_name TEXT, actor_kind TEXT NOT NULL
                CHECK(actor_kind IN ('human','cli','api','manual')),
            cli_kind TEXT CHECK(cli_kind IN ('codex','open_code','claude_code','gemini','other')),
            executable_path TEXT, probe_method TEXT, allowed_models_json TEXT NOT NULL DEFAULT '[]',
            skill_tags_json TEXT NOT NULL DEFAULT '[]', cost_tier TEXT,
            max_concurrency INTEGER NOT NULL DEFAULT 1 CHECK(max_concurrency > 0),
            state TEXT NOT NULL CHECK(state IN ('active','disabled','excluded')),
            is_boss INTEGER NOT NULL DEFAULT 0 CHECK(is_boss IN (0,1)),
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL, probe_snapshot_json TEXT,
            CHECK(is_boss = 0 OR actor_kind = 'human'));
        CREATE UNIQUE INDEX actors_single_boss ON actors(is_boss) WHERE is_boss = 1;
        INSERT INTO actors(actor_id,display_name,actor_kind,cli_kind,state,created_at,updated_at)
            VALUES('gemini','Gemini CLI','cli','gemini','excluded',
                strftime('%Y-%m-%dT%H:%M:%fZ','now'),strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            ON CONFLICT(actor_id) DO NOTHING;
        INSERT INTO actors(actor_id,display_name,actor_kind,cli_kind,state,created_at,updated_at)
            VALUES('claude-code','Claude Code','cli','claude_code','excluded',
                strftime('%Y-%m-%dT%H:%M:%fZ','now'),strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            ON CONFLICT(actor_id) DO NOTHING;

        """,
        """
        CREATE TABLE actors_v3 (
            actor_id TEXT PRIMARY KEY NOT NULL, display_name TEXT, actor_kind TEXT NOT NULL
                CHECK(actor_kind IN ('human','cli','api','manual')),
            cli_kind TEXT CHECK(cli_kind IN ('codex','open_code','claude_code','gemini','other','fake')),
            executable_path TEXT, probe_method TEXT, allowed_models_json TEXT NOT NULL DEFAULT '[]',
            skill_tags_json TEXT NOT NULL DEFAULT '[]', cost_tier TEXT,
            max_concurrency INTEGER NOT NULL DEFAULT 1 CHECK(max_concurrency > 0),
            state TEXT NOT NULL CHECK(state IN ('active','disabled','excluded')),
            is_boss INTEGER NOT NULL DEFAULT 0 CHECK(is_boss IN (0,1)),
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL, probe_snapshot_json TEXT,
            CHECK(is_boss = 0 OR actor_kind = 'human'));
        INSERT INTO actors_v3 SELECT * FROM actors;
        DROP TABLE actors;
        ALTER TABLE actors_v3 RENAME TO actors;
        CREATE UNIQUE INDEX actors_single_boss ON actors(is_boss) WHERE is_boss = 1;
        CREATE TABLE sessions (
            session_id TEXT PRIMARY KEY NOT NULL, external_session_id TEXT NOT NULL,
            ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            worker_actor_id TEXT NOT NULL REFERENCES actors(actor_id), cli_kind TEXT NOT NULL,
            model TEXT NOT NULL, started_at TEXT NOT NULL, ended_at TEXT, exit_code INTEGER,
            error_kind TEXT, capture_provenance TEXT NOT NULL);
        -- A resumed invocation reuses the external ID; only live invocations must be unique.
        CREATE UNIQUE INDEX sessions_external_session_id ON sessions(external_session_id) WHERE ended_at IS NULL;
        CREATE UNIQUE INDEX sessions_active_ticket ON sessions(ticket_id) WHERE ended_at IS NULL;
        CREATE INDEX sessions_actor ON sessions(worker_actor_id, ended_at);
        """,
        """
        CREATE TABLE reports (
            report_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            seq INTEGER NOT NULL CHECK(seq > 0), body_ref TEXT NOT NULL, claims_json TEXT NOT NULL,
            submitted_by TEXT NOT NULL REFERENCES actors(actor_id), submitted_at TEXT NOT NULL,
            UNIQUE(ticket_id,seq));
        CREATE TABLE verifications (
            verification_id TEXT PRIMARY KEY NOT NULL, report_id TEXT NOT NULL REFERENCES reports(report_id),
            claim_index INTEGER NOT NULL CHECK(claim_index >= 0), result INTEGER NOT NULL CHECK(result IN (0,1)),
            actual_value TEXT NOT NULL, verified_at TEXT NOT NULL, UNIQUE(report_id,claim_index));
        """,
        """
        CREATE TABLE verdicts (
            verdict_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            stage TEXT NOT NULL CHECK(stage IN ('stage1','final_audit')),
            decision TEXT NOT NULL CHECK(decision IN ('accept','reject','reverse')),
            reason_code TEXT, reason TEXT NOT NULL, reason_location TEXT,
            judge_actor_id TEXT NOT NULL REFERENCES actors(actor_id), model TEXT NOT NULL,
            session_ref TEXT NOT NULL, decided_at TEXT NOT NULL,
            reverses_verdict_id TEXT REFERENCES verdicts(verdict_id), prev_hash TEXT NOT NULL, entry_hash TEXT NOT NULL);
        CREATE UNIQUE INDEX verdicts_entry_hash ON verdicts(entry_hash);
        CREATE INDEX verdicts_ticket_id ON verdicts(ticket_id);
        """,
        """
        CREATE TABLE archives (
            archive_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            seq INTEGER NOT NULL CHECK(seq > 0), action_kind TEXT NOT NULL,
            zip_path TEXT NOT NULL UNIQUE, zip_hash TEXT NOT NULL, manifest_ref TEXT NOT NULL,
            created_at TEXT NOT NULL, UNIQUE(ticket_id,seq));
        """,
        """
        ALTER TABLE tickets ADD COLUMN milestone_id TEXT;
        CREATE INDEX tickets_milestone ON tickets(milestone_id);
        """,
        """
        CREATE TABLE verdicts_v8 (
            verdict_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            stage TEXT NOT NULL CHECK(stage IN ('stage1','final_audit')),
            decision TEXT NOT NULL CHECK(decision IN ('accept','reject','reverse','fail')),
            reason_code TEXT, reason TEXT NOT NULL, reason_location TEXT,
            judge_actor_id TEXT NOT NULL REFERENCES actors(actor_id), model TEXT NOT NULL,
            session_ref TEXT NOT NULL, decided_at TEXT NOT NULL,
            reverses_verdict_id TEXT REFERENCES verdicts_v8(verdict_id), prev_hash TEXT NOT NULL, entry_hash TEXT NOT NULL);
        INSERT INTO verdicts_v8 SELECT * FROM verdicts ORDER BY rowid;
        DROP TABLE verdicts;
        ALTER TABLE verdicts_v8 RENAME TO verdicts;
        CREATE UNIQUE INDEX verdicts_entry_hash ON verdicts(entry_hash);
        CREATE INDEX verdicts_ticket_id ON verdicts(ticket_id);
        """,
        """
        -- Preserve references from sessions/reports/verdicts while widening the CHECK.
        CREATE TABLE actors_v9 (
            actor_id TEXT PRIMARY KEY NOT NULL, display_name TEXT, actor_kind TEXT NOT NULL
                CHECK(actor_kind IN ('human','cli','api','manual')),
            cli_kind TEXT CHECK(cli_kind IN ('codex','open_code','claude_code','gemini','other','fake','open_ai_compatible')),
            executable_path TEXT, probe_method TEXT, allowed_models_json TEXT NOT NULL DEFAULT '[]',
            skill_tags_json TEXT NOT NULL DEFAULT '[]', cost_tier TEXT,
            max_concurrency INTEGER NOT NULL DEFAULT 1 CHECK(max_concurrency > 0),
            state TEXT NOT NULL CHECK(state IN ('active','disabled','excluded')),
            is_boss INTEGER NOT NULL DEFAULT 0 CHECK(is_boss IN (0,1)),
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL, probe_snapshot_json TEXT,
            CHECK(is_boss = 0 OR actor_kind = 'human'));
        INSERT INTO actors_v9 SELECT * FROM actors;
        DROP TABLE actors;
        ALTER TABLE actors_v9 RENAME TO actors;
        CREATE UNIQUE INDEX actors_single_boss ON actors(is_boss) WHERE is_boss = 1;
        """,
        """
        CREATE TABLE memory_items (
            item_id TEXT PRIMARY KEY NOT NULL,
            importance TEXT NOT NULL CHECK(importance IN ('critical','high','normal','low')),
            kind TEXT NOT NULL CHECK(kind IN ('decision','fact','summary','note')),
            body TEXT NOT NULL CHECK(length(trim(body)) > 0), source_ref TEXT, created_at TEXT NOT NULL,
            superseded_by TEXT REFERENCES memory_items(item_id), CHECK(superseded_by IS NULL OR superseded_by <> item_id));
        CREATE TABLE instruction_proposals (
            proposal_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            draft TEXT NOT NULL CHECK(length(trim(draft)) > 0), proposed_by TEXT NOT NULL REFERENCES actors(actor_id),
            proposed_at TEXT NOT NULL, state TEXT NOT NULL CHECK(state IN ('pending','registered','rejected')),
            confirmed_at TEXT, resolved_by TEXT REFERENCES actors(actor_id), instruction_ref TEXT,
            CHECK((state='registered' AND confirmed_at IS NOT NULL AND instruction_ref IS NOT NULL AND resolved_by IS NOT NULL)
                OR (state <> 'registered' AND confirmed_at IS NULL AND instruction_ref IS NULL)));
        CREATE TABLE generated_prompts (
            prompt_id TEXT PRIMARY KEY NOT NULL, proposal_id TEXT NOT NULL REFERENCES instruction_proposals(proposal_id),
            generated_by TEXT NOT NULL REFERENCES actors(actor_id), generated_at TEXT NOT NULL,
            confirmed_at TEXT NOT NULL, instruction_ref TEXT NOT NULL, context_stamp_json TEXT NOT NULL, body TEXT NOT NULL);
        """,
        """
        CREATE TABLE manual_operation_notes (
            note_id TEXT PRIMARY KEY NOT NULL,
            event_id TEXT NOT NULL UNIQUE REFERENCES events(event_id),
            acknowledged_by TEXT REFERENCES actors(actor_id), acknowledged_at TEXT,
            CHECK((acknowledged_by IS NULL AND acknowledged_at IS NULL) OR
                  (acknowledged_by IS NOT NULL AND acknowledged_at IS NOT NULL)));
        INSERT INTO manual_operation_notes(note_id,event_id)
            SELECT event_id,event_id FROM events WHERE is_manual=1;
        CREATE TRIGGER manual_operation_note_after_event AFTER INSERT ON events WHEN NEW.is_manual=1
        BEGIN
            INSERT INTO manual_operation_notes(note_id,event_id) VALUES(NEW.event_id,NEW.event_id);
        END;
        """,
        """
        CREATE TABLE vcs_links (
            link_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            host_kind TEXT NOT NULL CHECK(host_kind IN ('github','gitlab')),
            branch_name TEXT NOT NULL, base_branch TEXT NOT NULL, pr_url TEXT, pr_state TEXT, merged_at TEXT);
        CREATE INDEX vcs_links_ticket ON vcs_links(ticket_id);
        CREATE TABLE vcs_authorizations (
            authorization_id TEXT PRIMARY KEY NOT NULL, link_id TEXT NOT NULL REFERENCES vcs_links(link_id),
            operation TEXT NOT NULL CHECK(operation IN ('push','merge')),
            granted_by TEXT NOT NULL REFERENCES actors(actor_id), granted_at TEXT NOT NULL, reason TEXT NOT NULL,
            repository_path TEXT NOT NULL, consumed_at TEXT, revoked_at TEXT, expires_at TEXT);
        """,
        """
        CREATE TABLE dev_milestones (
            milestone_id TEXT PRIMARY KEY NOT NULL, name TEXT NOT NULL, repo_ref TEXT NOT NULL,
            branch_name TEXT NOT NULL, state TEXT NOT NULL CHECK(state IN ('active','closed')),
            created_at TEXT NOT NULL, closed_at TEXT);
        CREATE TABLE branch_strategy (
            singleton INTEGER PRIMARY KEY CHECK(singleton=1), main_branch TEXT NOT NULL,
            develop_branch TEXT NOT NULL, milestone_pattern TEXT NOT NULL, ticket_pattern TEXT NOT NULL);
        CREATE TABLE prompt_templates (
            template_id TEXT NOT NULL, juncture_kind TEXT NOT NULL, version TEXT NOT NULL,
            body TEXT NOT NULL, updated_at TEXT NOT NULL, PRIMARY KEY(template_id,version));
        CREATE TABLE active_prompt_templates (
            juncture_kind TEXT PRIMARY KEY, template_id TEXT NOT NULL, version TEXT NOT NULL,
            FOREIGN KEY(template_id,version) REFERENCES prompt_templates(template_id,version));
        """,
        """
        -- Historical force evidence predates the authorization FK. Preserve it explicitly.
        INSERT INTO force_authorizations(authorization_id,kind,scope_json,granted_by,granted_at,note)
            SELECT o.authorization_id,'force','{"legacy":true}',o.approved_by,o.executed_at,o.reason
            FROM force_operations o WHERE NOT EXISTS
                (SELECT 1 FROM force_authorizations a WHERE a.authorization_id=o.authorization_id)
            GROUP BY o.authorization_id;
        CREATE TABLE force_operations_v14 (
            operation_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            from_status TEXT NOT NULL, to_status TEXT NOT NULL,
            authorization_id TEXT NOT NULL REFERENCES force_authorizations(authorization_id),
            executed_by TEXT NOT NULL, approved_by TEXT NOT NULL, reason TEXT NOT NULL, executed_at TEXT NOT NULL);
        INSERT INTO force_operations_v14 SELECT * FROM force_operations ORDER BY rowid;
        DROP TABLE force_operations;
        ALTER TABLE force_operations_v14 RENAME TO force_operations;
        """,
        """
        CREATE TABLE archive_blobs (
            hash TEXT PRIMARY KEY NOT NULL CHECK(length(hash)=64 AND hash NOT GLOB '*[^0-9a-f]*'),
            size INTEGER NOT NULL CHECK(size>=0), data BLOB NOT NULL CHECK(length(data)=size));
        CREATE TABLE archive_entries (
            archive_id TEXT NOT NULL REFERENCES archives(archive_id), path TEXT NOT NULL,
            ordinal INTEGER NOT NULL CHECK(ordinal>=0), blob_hash TEXT NOT NULL REFERENCES archive_blobs(hash),
            size INTEGER NOT NULL CHECK(size>=0), PRIMARY KEY(archive_id,path), UNIQUE(archive_id,ordinal));
        CREATE TABLE archive_snapshots (
            archive_id TEXT PRIMARY KEY NOT NULL REFERENCES archives(archive_id),
            manifest_blob_hash TEXT NOT NULL REFERENCES archive_blobs(hash),
            zip_blob_hash TEXT NOT NULL REFERENCES archive_blobs(hash), format_version INTEGER NOT NULL,
            recipe_version TEXT NOT NULL, content_set_hash TEXT NOT NULL);
        """,
        """
        CREATE TABLE artifact_versions (
            ref TEXT NOT NULL, version INTEGER NOT NULL, blob_hash TEXT NOT NULL REFERENCES archive_blobs(hash),
            size INTEGER NOT NULL, captured_at TEXT NOT NULL, captured_by TEXT NOT NULL,
            source TEXT NOT NULL CHECK(source IN ('report','instruction','manual')), PRIMARY KEY(ref,version));
        """,
        SessionIdentitySchema,
        """
        -- A conflicting identity must fail instead of silently claiming an existing actor.
        CREATE TEMP TABLE system_actor_seed_guard (valid INTEGER CHECK(valid=1));
        INSERT INTO system_actor_seed_guard SELECT 0 FROM actors
            WHERE actor_id='system:zipdekure' AND actor_kind<>'system';
        DROP TABLE system_actor_seed_guard;
        CREATE TABLE actors_v18 (
            actor_id TEXT PRIMARY KEY NOT NULL, display_name TEXT, actor_kind TEXT NOT NULL
                CHECK(actor_kind IN ('human','cli','api','manual','system')),
            cli_kind TEXT CHECK(cli_kind IN ('codex','open_code','claude_code','gemini','other','fake','open_ai_compatible')),
            executable_path TEXT, probe_method TEXT, allowed_models_json TEXT NOT NULL DEFAULT '[]',
            skill_tags_json TEXT NOT NULL DEFAULT '[]', cost_tier TEXT,
            max_concurrency INTEGER NOT NULL DEFAULT 1 CHECK(max_concurrency > 0),
            state TEXT NOT NULL CHECK(state IN ('active','disabled','excluded')),
            is_boss INTEGER NOT NULL DEFAULT 0 CHECK(is_boss IN (0,1)),
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL, probe_snapshot_json TEXT,
            CHECK(is_boss = 0 OR actor_kind = 'human'));
        INSERT INTO actors_v18 SELECT * FROM actors;
        DROP TABLE actors;
        ALTER TABLE actors_v18 RENAME TO actors;
        CREATE UNIQUE INDEX actors_single_boss ON actors(is_boss) WHERE is_boss = 1;
        INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
            VALUES('system:zipdekure','ZipDeKure (system)','system','active',0,
                strftime('%Y-%m-%dT%H:%M:%fZ','now'),strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            ON CONFLICT(actor_id) DO NOTHING;
        """, ExecutionIntentSchema,
        """
        ALTER TABLE dev_milestones ADD COLUMN progress_note TEXT;
        ALTER TABLE dev_milestones ADD COLUMN progress_note_at TEXT;
        ALTER TABLE dev_milestones ADD COLUMN progress_note_by TEXT;
        """, "INSERT INTO meta(key,value) VALUES('selection_model','root-identity-v21') ON CONFLICT(key) DO UPDATE SET value=excluded.value;",
        """
        CREATE TABLE actors_v22 (
            actor_id TEXT PRIMARY KEY NOT NULL, display_name TEXT, actor_kind TEXT NOT NULL
                CHECK(actor_kind IN ('human','cli','api','manual','system')),
            cli_kind TEXT CHECK(cli_kind IN ('codex','open_code','claude_code','gemini','other','fake','open_ai_compatible','antigravity')),
            executable_path TEXT, probe_method TEXT, allowed_models_json TEXT NOT NULL DEFAULT '[]',
            skill_tags_json TEXT NOT NULL DEFAULT '[]', cost_tier TEXT,
            max_concurrency INTEGER NOT NULL DEFAULT 1 CHECK(max_concurrency > 0),
            state TEXT NOT NULL CHECK(state IN ('active','disabled','excluded')),
            is_boss INTEGER NOT NULL DEFAULT 0 CHECK(is_boss IN (0,1)),
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL, probe_snapshot_json TEXT,
            CHECK(is_boss = 0 OR actor_kind = 'human'));
        INSERT INTO actors_v22 SELECT * FROM actors;
        DROP TABLE actors;
        ALTER TABLE actors_v22 RENAME TO actors;
        CREATE UNIQUE INDEX actors_single_boss ON actors(is_boss) WHERE is_boss = 1;
        """,
        """
        CREATE TABLE actors_v23 (
            actor_id TEXT PRIMARY KEY NOT NULL, display_name TEXT, actor_kind TEXT NOT NULL
                CHECK(actor_kind IN ('human','cli','api','manual','system')),
            cli_kind TEXT CHECK(cli_kind IN ('codex','open_code','claude_code','gemini','other','fake','open_ai_compatible','antigravity','opencode')),
            executable_path TEXT, probe_method TEXT, allowed_models_json TEXT NOT NULL DEFAULT '[]',
            skill_tags_json TEXT NOT NULL DEFAULT '[]', cost_tier TEXT,
            max_concurrency INTEGER NOT NULL DEFAULT 1 CHECK(max_concurrency > 0),
            state TEXT NOT NULL CHECK(state IN ('active','disabled','excluded')),
            is_boss INTEGER NOT NULL DEFAULT 0 CHECK(is_boss IN (0,1)),
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL, probe_snapshot_json TEXT,
            CHECK(is_boss = 0 OR actor_kind = 'human'));
        INSERT INTO actors_v23 SELECT * FROM actors;
        DROP TABLE actors;
        ALTER TABLE actors_v23 RENAME TO actors;
        CREATE UNIQUE INDEX actors_single_boss ON actors(is_boss) WHERE is_boss = 1;
        """,
        """
        -- Participant registry (design D1/D3/D8). Additive only: no table rebuilds and no
        -- CHECK constraints, so the participant tokens are validated by the domain layer.
        CREATE TABLE participants (
            participant_id TEXT PRIMARY KEY NOT NULL, display_name TEXT NOT NULL, affiliation TEXT,
            kind TEXT NOT NULL, notes TEXT, created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE TABLE participant_actors (
            participant_id TEXT NOT NULL, actor_id TEXT NOT NULL, PRIMARY KEY(participant_id,actor_id));
        ALTER TABLE tickets ADD COLUMN implementer_participant_id TEXT;
        ALTER TABLE tickets ADD COLUMN auditor_participant_id TEXT;
        ALTER TABLE archives ADD COLUMN summary TEXT;
        ALTER TABLE archives ADD COLUMN implementer_participant_id TEXT;
        ALTER TABLE archives ADD COLUMN auditor_participant_id TEXT;
        """,
        """
        -- Worker process PID (design D2). Additive only: one column on session_attempts and
        -- the sessions view is rebuilt with the new column appended at the end, so every
        -- existing column keeps its name and position.
        ALTER TABLE session_attempts ADD COLUMN worker_pid INTEGER;
        DROP VIEW sessions;
        CREATE VIEW sessions AS SELECT a.attempt_id AS session_id,e.external_session_id,a.ticket_id,
            a.worker_actor_id,a.cli_kind,a.model,a.started_at,a.ended_at,a.exit_code,a.error_kind,a.capture_provenance,
            a.external_session_pk,a.attempt_no,a.recorded_order,a.legacy_order,a.operation,a.outcome,a.worker_pid
            FROM session_attempts a JOIN external_sessions e ON e.external_session_pk=a.external_session_pk;
        """,
        """
        -- Verdict prompts (design D1). Additive only: a new table, no existing table is touched,
        -- so the verdicts ledger and its hash chain stay byte-for-byte what they were.
        CREATE TABLE verdict_prompts (
            verdict_id TEXT PRIMARY KEY NOT NULL REFERENCES verdicts(verdict_id),
            ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            prompt TEXT NOT NULL,
            state TEXT NOT NULL CHECK(state IN ('pending','delivered','superseded')),
            delivered_session_id TEXT,
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE INDEX verdict_prompts_ticket_state ON verdict_prompts(ticket_id,state);
        """,
        """
        -- A manual dispatch starts no worker process: it fences no new launch. The partial
        -- unique index must exclude manual intents, or one open manual session blocks every
        -- later spawn at the intent INSERT with a raw constraint violation.
        DROP INDEX IF EXISTS execution_project_active;
        CREATE UNIQUE INDEX execution_project_active ON execution_intents(project_key)
            WHERE state IN ('reserved','launching','accepted','stopping','uncertain') AND cli_kind<>'manual';
        """,
        """
        -- CORRECT-1 (design D-1/D-5): verdict_prompts generalizes into corrections, the single
        -- ledger home for correction instructions. Existing rows keep their identity: the
        -- correction_id is the verdict_id they were stored under, the author and session are
        -- read from the verdict they were written with. The verdicts ledger is not touched.
        CREATE TABLE corrections (
            correction_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            source TEXT NOT NULL CHECK(source IN ('verdict','manual')),
            verdict_id TEXT REFERENCES verdicts(verdict_id),
            author TEXT NOT NULL, session TEXT, prompt TEXT NOT NULL,
            state TEXT NOT NULL CHECK(state IN ('pending','delivered','superseded')),
            superseded_by TEXT, delivered_session_id TEXT,
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
        INSERT INTO corrections(correction_id,ticket_id,source,verdict_id,author,session,prompt,state,
            superseded_by,delivered_session_id,created_at,updated_at)
            SELECT vp.verdict_id, vp.ticket_id, 'verdict', vp.verdict_id, v.judge_actor_id, v.session_ref,
                vp.prompt, vp.state, NULL, vp.delivered_session_id, vp.created_at, vp.updated_at
            FROM verdict_prompts vp JOIN verdicts v ON v.verdict_id = vp.verdict_id;
        DROP TABLE verdict_prompts;
        CREATE INDEX corrections_ticket_state ON corrections(ticket_id,state);
        """,
        """
        -- ISSUE-BRIDGE-1: the external references of a ticket (the GitHub/GitLab Issues it
        -- points at). Additive only: a new table, no existing table, column or row is touched.
        -- The registered values are kept as they were given: the bridge records what the host
        -- said, so the URL and the number are not checked against each other. The identity of
        -- a reference is (service, repository, number, role): registering the same identity
        -- twice on the same ticket is idempotent.
        CREATE TABLE external_refs (
            ref_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
            service TEXT NOT NULL CHECK(service IN ('github','gitlab')),
            repository TEXT NOT NULL, number INTEGER NOT NULL CHECK(number>0), url TEXT NOT NULL,
            role TEXT NOT NULL CHECK(role IN ('bridge_issue','reference')),
            registered_by TEXT NOT NULL, created_at TEXT NOT NULL);
        CREATE INDEX external_refs_ticket ON external_refs(ticket_id);
        CREATE UNIQUE INDEX external_refs_identity ON external_refs(ticket_id,service,repository,number,role);
        CREATE INDEX external_refs_lookup ON external_refs(service,repository,number);
        """];


    internal void RequireNonSystemActor(ActorId actor)
    {
        using var command = Command("SELECT COUNT(*) FROM actors WHERE actor_id=$id AND actor_kind='system'", ("$id", actor.Value));
        if ((long)command.ExecuteScalar()! != 0)
            throw new InvalidOperationException("System actors cannot perform authority operations.");
    }

    /// <summary>A participant slot may only reference a registered participant.</summary>
    internal void RequireRegisteredParticipant(ParticipantId participant)
    {
        using var command = Command("SELECT COUNT(*) FROM participants WHERE participant_id=$id", ("$id", participant.Value));
        if ((long)command.ExecuteScalar()! == 0)
            throw new InvalidOperationException($"Participant '{participant.Value}' is not registered.");
    }

    internal static string Utc(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
    internal static DateTimeOffset Time(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    internal static string Name<T>(T value) where T : struct, Enum =>
        value is MeOwVERsE.KittenKitten.Common.Domain.CliKind.OpenCode ? "opencode" : System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
    internal static T EnumValue<T>(string value) where T : struct, Enum
    {
        // Stored values come from Name<T> (snake_case) or Enum.ToString(). Some enums
        // (ErrorKind) declare their members in snake_case, so stripping underscores
        // from the stored value alone cannot match them. Normalize both sides.
        var normalized = value.Replace("_", "");
        foreach (var name in Enum.GetNames<T>())
            if (string.Equals(name.Replace("_", ""), normalized, StringComparison.OrdinalIgnoreCase))
                return Enum.Parse<T>(name);
        throw new ArgumentException($"Requested value '{value}' was not found.");
    }
    internal static string? Optional(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private sealed class Scope(SqliteTicketingDatabase database) : ITicketingTransactionScope
    {
        private bool finished;
        public void Commit() => Finish(true);
        public void Dispose() => Finish(false);
        private void Finish(bool commit)
        {
            if (finished) return;
            var notify = false;
            try
            {
                if (commit)
                {
                    database.transaction!.Commit();
                    notify = database.eventsChanged;
                }
            }
            finally
            {
                try { database.transaction!.Dispose(); }
                finally
                {
                    database.eventsChanged = false;
                    database.transaction = null;
                    finished = true;
                    Monitor.Exit(database.gate);
                }
            }
            if (notify) database.changes?.Publish(new ProjectEventsChanged());
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            connection.Dispose();
            disposed = true;
        }
    }
}
