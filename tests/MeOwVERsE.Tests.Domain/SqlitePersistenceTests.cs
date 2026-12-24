using MessagePipe;
using MeOwVERsE.Global.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class SqlitePersistenceTests
{
    private static readonly ActorId Actor = new("worker");
    private static readonly ActorId Boss = new("boss");

    [Fact]
    public void RestartRestoresAllAggregateEventAndForceFieldsAndCounters()
    {
        using var file = new DatabaseFile();
        TicketId id;
        TicketId other;
        TicketEvent[] events;
        ForceOperation[] forces;
        Ticket original;
        using (var provider = file.Provider())
        {
            var service = provider.GetRequiredService<TicketingService>();
            id = service.RegisterTicket("永続化 ' ; --", Actor, TicketKind.Design, Boss, "Instructions/ref.md").Value!.Id;
            other = service.RegisterTicket("other", Actor).Value!.Id;
            foreach (var kind in Enum.GetValues<RelationKind>()) Assert.True(service.AddRelation(id, other, kind, Actor).Success);
            Assert.True(service.ForceTransition(id, TicketStatus.InProgress, Actor, "external-auth", Boss, "approved", true).Success);
            Assert.True(service.Transition(id, TicketStatus.Interrupted, Actor).Success);
            Assert.True(service.Transition(id, TicketStatus.InProgress, Actor, sessionRef: "resume-id").Success);
            Assert.True(service.Transition(id, TicketStatus.OnHold, Actor, "waiting", true).Success);
            original = provider.GetRequiredService<ITicketRepository>().Get(id)!;
            events = provider.GetRequiredService<ITicketEventStore>().GetAll().ToArray();
            forces = provider.GetRequiredService<IForceOperationStore>().GetAll().ToArray();
            Assert.Equal("ALT-0001", provider.GetRequiredService<ITicketNumberIssuer>().Next("ALT-").Value);
        }
        using (var provider = file.Provider())
        {
            var restored = provider.GetRequiredService<ITicketRepository>().Get(id)!;
            Assert.Equal(original.Id, restored.Id);
            Assert.Equal(original.Title, restored.Title);
            Assert.Equal(original.Kind, restored.Kind);
            Assert.Equal(original.Status, restored.Status);
            Assert.Equal(TicketStatus.InProgress, restored.PreviousStatus);
            Assert.Equal(original.Assignee, restored.Assignee);
            Assert.Equal(original.InstructionRef, restored.InstructionRef);
            Assert.Equal(original.CreatedAt, restored.CreatedAt);
            Assert.Equal(original.UpdatedAt, restored.UpdatedAt);
            Assert.Equal(original.Relations, restored.Relations);
            Assert.Equal(events, provider.GetRequiredService<ITicketEventStore>().GetAll());
            Assert.Equal(forces, provider.GetRequiredService<IForceOperationStore>().GetAll());
            Assert.True(provider.GetRequiredService<TicketingService>().Transition(id, TicketStatus.InProgress, Actor).Success);
            Assert.Equal("KKT-0003", provider.GetRequiredService<TicketingService>().RegisterTicket("third", Actor).Value!.Id.Value);
            Assert.Equal("ALT-0002", provider.GetRequiredService<ITicketNumberIssuer>().Next("ALT-").Value);
        }
    }

    [Fact]
    public void MigrationIsIdempotentAndCreatesOnlyOwnedTablesWithUtcMetadata()
    {
        using var file = new DatabaseFile();
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        var before = file.Scalar("SELECT group_concat(key || '=' || value,'|') FROM meta ORDER BY key");
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(before, file.Scalar("SELECT group_concat(key || '=' || value,'|') FROM meta ORDER BY key"));
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.EndsWith("Z", file.Scalar("SELECT value FROM meta WHERE key='migration:0001'"));
        Assert.Equal("active_prompt_templates,actors,archive_blobs,archive_entries,archive_snapshots,archives,artifact_versions,branch_strategy,corrections,dev_milestones,events,execution_intent_events,execution_intents,external_refs,external_sessions,force_authorizations,force_operations,generated_prompts,instruction_proposals,manual_operation_notes,memory_items,meta,participant_actors,participants,prompt_templates,reports,session_attempts,sqlite_sequence,ticket_relations,tickets,vcs_authorizations,vcs_links,verdicts,verifications",
            file.Scalar("SELECT group_concat(name,',') FROM (SELECT name FROM sqlite_master WHERE type='table' ORDER BY name)"));
    }

    [Fact]
    public void V13UpgradeAddsAuthorizationForeignKeyPreservesHistoryAndRollsBackOnFailure()
    {
        using var file = new DatabaseFile();
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        // Recreate the pre-FK table, including a historical orphan from the trusted force API.
        file.Execute(LegacySessionSchema.RestoreV16 + """
            DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE force_operations;
            CREATE TABLE force_operations (
                operation_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
                from_status TEXT NOT NULL, to_status TEXT NOT NULL, authorization_id TEXT NOT NULL,
                executed_by TEXT NOT NULL, approved_by TEXT NOT NULL, reason TEXT NOT NULL, executed_at TEXT NOT NULL);
            DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='13' WHERE key='schema_version'; DELETE FROM meta WHERE key='migration:0014';
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0504','legacy force','chore','accepted','2026-11-13','2026-11-13');
            INSERT INTO force_operations VALUES('legacy-op','KKT-0504','new','accepted','legacy-auth','worker','boss','legacy reason','2026-11-13');
            CREATE TABLE force_operations_v14(conflict TEXT);
            """);
        var before = file.Dump("force_operations"); var meta = file.Dump("meta");
        Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(file.ConnectionString));
        Assert.Equal(before, file.Dump("force_operations")); Assert.Equal(meta, file.Dump("meta"));
        Assert.Equal("0", file.Scalar("SELECT COUNT(*) FROM force_authorizations WHERE authorization_id='legacy-auth'"));
        file.Execute("DROP TABLE force_operations_v14");
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(before, file.Dump("force_operations")); Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("1", file.Scalar("SELECT COUNT(*) FROM pragma_foreign_key_list('force_operations') WHERE [table]='force_authorizations' AND [from]='authorization_id'"));
        Assert.Equal("0", file.Scalar("SELECT COUNT(*) FROM pragma_foreign_key_check"));
        Assert.Equal("1", file.Scalar("SELECT json_extract(scope_json,'$.legacy') FROM force_authorizations WHERE authorization_id='legacy-auth'"));
        Assert.Throws<SqliteException>(() => file.Execute("PRAGMA foreign_keys=ON; UPDATE force_operations SET authorization_id='missing'"));
        Assert.Throws<SqliteException>(() => file.Execute("PRAGMA foreign_keys=ON; DELETE FROM force_authorizations WHERE authorization_id='legacy-auth'"));
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(before, file.Dump("force_operations"));
    }

    [Fact]
    public void V12UpgradePreservesExistingMilestoneMembershipAndEventsAndRollsBackOnFailure()
    {
        using var file = new DatabaseFile();
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        file.Execute(LegacySessionSchema.RestoreV16 + """
            DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE active_prompt_templates; DROP TABLE prompt_templates; DROP TABLE branch_strategy; DROP TABLE dev_milestones;
            DELETE FROM meta WHERE key IN ('migration:0013','migration:0014'); DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='12' WHERE key='schema_version';
            INSERT INTO tickets(ticket_id,title,kind,status,milestone_id,created_at,updated_at)
                VALUES('KKT-0502','legacy milestone','chore','new','legacy-DM','2026-11-13','2026-11-13');
            INSERT INTO events VALUES('00000000-0000-0000-0000-000000000502','2026-11-13','boss','KKT-0502','registered','{}',0,0);
            CREATE TABLE prompt_templates(existing TEXT);
            """);
        var tickets = file.Dump("tickets"); var events = file.Dump("events"); var meta = file.Dump("meta");
        Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(file.ConnectionString));
        Assert.Equal(meta, file.Dump("meta"));
        file.Execute("DROP TABLE prompt_templates");
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal(tickets, file.Dump("tickets")); Assert.Equal(events, file.Dump("events"));
        Assert.Equal("0", file.Scalar("SELECT COUNT(*) FROM dev_milestones"));
        Assert.Equal("0", file.Scalar("SELECT COUNT(*) FROM pragma_foreign_key_check"));
    }

    [Fact]
    public void FailedMigrationRollsBackAndFutureVersionIsRejected()
    {
        using var file = new DatabaseFile();
        file.Execute("CREATE TABLE events(existing TEXT)");
        Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(file.ConnectionString));
        Assert.Equal("0", file.Scalar("SELECT count(*) FROM sqlite_master WHERE name IN ('tickets','ticket_relations','meta')"));
        file.Execute("DROP TABLE events; CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT); INSERT INTO meta VALUES('schema_version','999')");
        Assert.Throws<InvalidOperationException>(() => new SqliteTicketingDatabase(file.ConnectionString));
        Assert.Equal("999", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
    }

    [Theory]
    [InlineData("tickets", "NEW.title='second'")]
    [InlineData("events", "(SELECT count(*) FROM events)>=1")]
    public void BatchStorageFailureRollsBackTicketsRelationsEventsAndPublishesNothing(string table, string condition)
    {
        using var file = new DatabaseFile();
        using var provider = file.Provider();
        var service = provider.GetRequiredService<TicketingService>();
        // Materialize the database before installing the failure trigger.
        var repository = provider.GetRequiredService<ITicketRepository>();
        file.Execute($"CREATE TRIGGER injected_failure BEFORE INSERT ON {table} WHEN {condition} BEGIN SELECT RAISE(ABORT,'injected failure'); END");
        var messages = new List<MvMessage>();
        using var subscription = provider.GetRequiredService<ISubscriber<MvMessage>>().Subscribe(messages.Add);
        Assert.Throws<SqliteException>(() => service.RegisterTickets([new("a", "first"), new("b", "second")],
            [new("a", "b", RelationKind.Blocks)], Actor));
        Assert.Empty(repository.GetAll());
        Assert.Empty(provider.GetRequiredService<ITicketEventStore>().GetAll());
        Assert.Equal("0", file.Scalar("SELECT count(*) FROM ticket_relations"));
        Assert.Empty(messages);
        file.Execute("DROP TRIGGER injected_failure");
        Assert.True(service.RegisterTicket("recovery", Actor).Success);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TransitionStorageFailureRollsBackCacheEventsAndForceHistory(bool forceFailure)
    {
        using var file = new DatabaseFile();
        using var provider = file.Provider();
        var service = provider.GetRequiredService<TicketingService>();
        var id = service.RegisterTicket("ticket", Actor).Value!.Id;
        var table = forceFailure ? "force_operations" : "events";
        file.Execute($"CREATE TRIGGER injected_failure BEFORE INSERT ON {table} BEGIN SELECT RAISE(ABORT,'injected failure'); END");
        var messages = new List<MvMessage>();
        using var subscription = provider.GetRequiredService<ISubscriber<MvMessage>>().Subscribe(messages.Add);
        Assert.Throws<SqliteException>(() => service.ForceTransition(id, TicketStatus.Accepted, Actor, "auth", Boss, "reason"));
        Assert.Equal(TicketStatus.New, provider.GetRequiredService<ITicketRepository>().Get(id)!.Status);
        Assert.Single(provider.GetRequiredService<ITicketEventStore>().GetAll());
        Assert.Empty(provider.GetRequiredService<IForceOperationStore>().GetAll());
        Assert.Empty(messages);
    }

    [Fact]
    public async Task SeparateConnectionsIssueUniqueNumbersAndRegisterWithoutLostWrites()
    {
        using var file = new DatabaseFile();
        var providers = Enumerable.Range(0, 4).Select(_ => file.Provider()).ToArray();
        try
        {
            var issuers = providers.Select(p => p.GetRequiredService<ITicketNumberIssuer>()).ToArray();
            var ids = await Task.WhenAll(issuers.Select(issuer => Task.Run(() =>
                Enumerable.Range(0, 50).Select(_ => issuer.Next("PAR-")).ToArray())));
            Assert.Equal(200, ids.SelectMany(x => x).Distinct().Count());
            var services = providers.Select(p => p.GetRequiredService<TicketingService>()).ToArray();
            await Task.WhenAll(services.Select((service, index) => Task.Run(() =>
            {
                for (var i = 0; i < 25; i++) Assert.True(service.RegisterTicket($"{index}:{i}", Actor).Success);
            })));
            Assert.Equal(100, providers[0].GetRequiredService<ITicketRepository>().GetAll().Count);
            Assert.Equal(100, providers[0].GetRequiredService<ITicketEventStore>().GetAll().Count);
        }
        finally { foreach (var provider in providers) provider.Dispose(); }
        using var restarted = file.Provider();
        Assert.Equal("PAR-0201", restarted.GetRequiredService<ITicketNumberIssuer>().Next("PAR-").Value);
    }

    [Fact]
    public async Task SeparateServicesCannotCommitACycleOrDuplicateTransition()
    {
        using var file = new DatabaseFile();
        using var first = file.Provider();
        using var second = file.Provider();
        var one = first.GetRequiredService<TicketingService>();
        var two = second.GetRequiredService<TicketingService>();
        var a = one.RegisterTicket("a", Actor).Value!.Id;
        var b = one.RegisterTicket("b", Actor).Value!.Id;
        var relations = await Task.WhenAll(Task.Run(() => one.AddRelation(a, b, RelationKind.Blocks, Actor)),
            Task.Run(() => two.AddRelation(b, a, RelationKind.Blocks, Actor)));
        Assert.Single(relations, r => r.Success);
        var transitions = await Task.WhenAll(Task.Run(() => one.Transition(a, TicketStatus.Cancelled, Actor, "stop")),
            Task.Run(() => two.Transition(a, TicketStatus.Cancelled, Actor, "stop")));
        Assert.Single(transitions, r => r.Success);
        var events = first.GetRequiredService<ITicketEventStore>().GetAll();
        Assert.Equal(5, events.Count); // Two registrations, one relation event per endpoint, one transition.
        Assert.Equal(2, events.Count(e => e.EventKind == TicketEventKind.RelationAdded));
    }

    [Fact]
    public void IssuerAccountsForImportedIdsAndPrefixCountersAreIndependent()
    {
        using var file = new DatabaseFile();
        using var provider = file.Provider();
        provider.GetRequiredService<ITicketRepository>().Save(new(new("KKT-10000"), "imported", TicketKind.Chore, DateTimeOffset.UtcNow));
        var issuer = provider.GetRequiredService<ITicketNumberIssuer>();
        Assert.Equal("KKT-10001", issuer.Next("KKT-").Value);
        Assert.Equal("OTHER-0001", issuer.Next("OTHER-").Value);
        Assert.Throws<ArgumentException>(() => issuer.Next("bad"));
    }

    [Fact]
    public void EventAppendRejectsDuplicateIdsAndPreservesOriginalEntryAndUtcTime()
    {
        using var file = new DatabaseFile();
        using var provider = file.Provider();
        var service = provider.GetRequiredService<TicketingService>();
        var id = service.RegisterTicket("ticket", Actor).Value!.Id;
        var store = provider.GetRequiredService<ITicketEventStore>();
        var ev = new TicketEvent(Guid.NewGuid(), DateTimeOffset.Parse("2026-11-11T12:34:56.1234567+09:00"), Actor, id,
            TicketEventKind.StatusChanged, TicketStatus.New, TicketStatus.Ready, "reason");
        store.Append(ev);
        Assert.Throws<SqliteException>(() => store.Append(ev with { Reason = "overwritten" }));
        Assert.Equal(ev, store.GetAll()[^1]);
        Assert.Equal(TimeSpan.Zero, store.GetAll()[^1].OccurredAt.Offset);
        Assert.Equal("2026-11-11T03:34:56.1234567Z", file.Scalar("SELECT occurred_at FROM events ORDER BY rowid DESC LIMIT 1"));
    }

    [Fact]
    public void SqliteDiReplacesPreviouslyRegisteredInMemoryPortsAndKeepsConfiguredPrefix()
    {
        using var file = new DatabaseFile();
        var services = new ServiceCollection();
        services.AddTicketing();
        services.AddTicketingSqlite(file.ConnectionString, "CUSTOM-");
        services.AddTicketing();
        using var provider = services.BuildServiceProvider();
        Assert.IsType<SqliteTicketRepository>(provider.GetRequiredService<ITicketRepository>());
        Assert.IsType<SqliteTicketEventStore>(provider.GetRequiredService<ITicketEventStore>());
        Assert.IsType<SqliteTicketNumberIssuer>(provider.GetRequiredService<ITicketNumberIssuer>());
        Assert.IsType<SqliteForceOperationStore>(provider.GetRequiredService<IForceOperationStore>());
        Assert.Same(provider.GetRequiredService<SqliteTicketingDatabase>(), provider.GetRequiredService<ITicketingTransaction>());
        Assert.Equal("CUSTOM-0001", provider.GetRequiredService<TicketingService>().RegisterTicket("ticket", Actor).Value!.Id.Value);
    }

    [Fact]
    public void PublishedBatchCanBeReadThroughAnIndependentConnection()
    {
        using var file = new DatabaseFile();
        using var writer = file.Provider();
        using var reader = file.Provider();
        var repository = reader.GetRequiredService<ITicketRepository>();
        var events = reader.GetRequiredService<ITicketEventStore>();
        var observed = 0;
        using var subscription = writer.GetRequiredService<ISubscriber<MvMessage>>().Subscribe(_ =>
        {
            Assert.Equal(2, repository.GetAll().Count);
            Assert.Equal(3, events.GetAll().Count);
            Assert.Single(repository.GetAll().SelectMany(t => t.Relations));
            observed++;
        });
        Assert.True(writer.GetRequiredService<TicketingService>().RegisterTickets([new("a", "a"), new("b", "b")],
            [new("a", "b", RelationKind.Blocks)], Actor).Success);
        Assert.Equal(4, observed);
    }

    [Fact]
    public void V1UpgradePreservesEveryExistingTableAndMetadataAndDoesNotResetSeeds()
    {
        using var file = new DatabaseFile();
        file.Execute(V1Schema);
        file.Execute("""
            INSERT INTO tickets(ticket_id,title,kind,status,assignee_actor_id,created_at,updated_at,baseline_json,reject_count)
                VALUES('KKT-0042','legacy','chore','new','opaque-worker','2026-11-10T00:00:00Z','2026-11-10T00:00:00Z','{"base":"old"}',2);
            INSERT INTO ticket_relations VALUES('KKT-0042','KKT-0042','relates');
            INSERT INTO events VALUES('00000000-0000-0000-0000-000000000001','2026-11-10T00:00:00Z','opaque-worker',
                'KKT-0042','registered','{}',0,0);
            INSERT INTO force_authorizations VALUES('auth','force','{}','opaque-boss','2026-11-10T00:00:00Z',NULL,'note',NULL);
            INSERT INTO force_operations VALUES('00000000-0000-0000-0000-000000000002','KKT-0042','new','accepted',
                'auth','opaque-worker','opaque-boss','reason','2026-11-10T00:00:00Z');
            INSERT INTO meta VALUES('ticket_number:KKT-','50');
            """);
        string[] tables = ["tickets", "ticket_relations", "events", "force_authorizations", "force_operations"];
        var before = tables.Select(file.Dump).ToArray();
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(before, tables.Select(file.Dump));
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("2026-11-10T00:00:00Z", file.Scalar("SELECT value FROM meta WHERE key='migration:0001'"));
        Assert.EndsWith("Z", file.Scalar("SELECT value FROM meta WHERE key='migration:0002'"));
        Assert.Equal("50", file.Scalar("SELECT value FROM meta WHERE key='ticket_number:KKT-'"));
        Assert.Equal("2", file.Scalar("SELECT count(*) FROM actors WHERE state='excluded'"));
        var metadata = file.Dump("meta");
        // An edited seed must not be reset or duplicated on subsequent initialization.
        file.Execute("UPDATE actors SET display_name='custom seed', state='disabled' WHERE actor_id='gemini'");
        var actors = file.Dump("actors");
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(metadata, file.Dump("meta"));
        Assert.Equal(actors, file.Dump("actors"));
        Assert.Equal(before, tables.Select(file.Dump));
        using var provider = file.Provider();
        Assert.Equal("opaque-worker", provider.GetRequiredService<ITicketRepository>().Get(new("KKT-0042"))!.Assignee!.Value.Value);
        Assert.Equal("KKT-0051", provider.GetRequiredService<ITicketNumberIssuer>().Next("KKT-").Value);
    }

    [Fact]
    public void FailedV2UpgradeLeavesV1DataAndVersionUnchangedAndCanBeRetried()
    {
        using var file = new DatabaseFile();
        file.Execute(V1Schema);
        file.Execute("CREATE TABLE actors(existing TEXT)");
        var meta = file.Dump("meta");
        var schema = file.Dump("sqlite_master");
        Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(file.ConnectionString));
        Assert.Equal(meta, file.Dump("meta"));
        Assert.Equal(schema, file.Dump("sqlite_master"));
        file.Execute("DROP TABLE actors");
        using var db = new SqliteTicketingDatabase(file.ConnectionString);
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("3", file.Scalar("SELECT count(*) FROM actors"));
    }

    [Fact]
    public void V2UpgradePreservesActorsTicketsAndMetadataAndAddsSessionConstraints()
    {
        using var file = new DatabaseFile();
        file.Execute(V1Schema);
        file.Execute(V2ActorsSchema);
        file.Execute("""
            DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='2' WHERE key='schema_version';
            INSERT INTO meta VALUES('migration:0002','2026-11-10T01:00:00Z');
            UPDATE actors SET display_name='custom seed', state='disabled' WHERE actor_id='gemini';
            INSERT INTO tickets(ticket_id,title,kind,status,baseline_json,created_at,updated_at)
                VALUES('KKT-0001','existing','chore','ready','{"head":"old"}',
                    '2026-11-10T00:00:00Z','2026-11-10T00:00:00Z');
            """);
        var actors = file.Dump("actors");
        var tickets = file.Dump("tickets");
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(actors, file.Dump("actors"));
        Assert.Equal(tickets, file.Dump("tickets"));
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("2026-11-10T01:00:00Z", file.Scalar("SELECT value FROM meta WHERE key='migration:0002'"));
        Assert.EndsWith("Z", file.Scalar("SELECT value FROM meta WHERE key='migration:0003'"));
        Assert.Equal("1", file.Scalar("SELECT count(*) FROM sqlite_master WHERE name='session_attempts_active_body' AND sql LIKE '%UNIQUE%WHERE ended_at IS NULL%'"));
        Assert.Equal("6", file.Scalar("SELECT count(*) FROM pragma_foreign_key_list('session_attempts')"));
        file.Execute("""
            INSERT INTO actors(actor_id,actor_kind,cli_kind,state,created_at,updated_at)
                VALUES('fake-worker','cli','fake','disabled','2026-11-11T00:00:00Z','2026-11-11T00:00:00Z');
            """);
        Assert.Equal("fake", file.Scalar("SELECT cli_kind FROM actors WHERE actor_id='fake-worker'"));
    }

    [Fact]
    public void FailedV3UpgradeRollsBackActorRebuildAndCanBeRetried()
    {
        using var file = new DatabaseFile();
        file.Execute(V1Schema);
        file.Execute(V2ActorsSchema);
        file.Execute("DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='2' WHERE key='schema_version'; CREATE TABLE sessions(existing TEXT)");
        var actors = file.Dump("actors");
        var metadata = file.Dump("meta");
        var schema = file.Dump("sqlite_master");
        Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(file.ConnectionString));
        Assert.Equal(actors, file.Dump("actors"));
        Assert.Equal(metadata, file.Dump("meta"));
        Assert.Equal(schema, file.Dump("sqlite_master"));
        file.Execute("DROP TABLE sessions");
        using var db = new SqliteTicketingDatabase(file.ConnectionString);
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal(actors, file.Dump("actors"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V8UpgradePreservesReferencedActorsAndRollsBackOnFailure(bool fail)
    {
        using var file = new DatabaseFile();
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        // Freeze the pre-0304 actors CHECK, with actual dependent rows in the v8 tables.
        file.Execute(LegacySessionSchema.RestoreV16 + """
            CREATE TABLE actors_v8 (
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
            INSERT INTO actors_v8 SELECT * FROM actors;
            DROP TABLE actors;
            ALTER TABLE actors_v8 RENAME TO actors;
            CREATE UNIQUE INDEX actors_single_boss ON actors(is_boss) WHERE is_boss = 1;
            DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE active_prompt_templates; DROP TABLE prompt_templates; DROP TABLE branch_strategy; DROP TABLE dev_milestones; DELETE FROM meta WHERE key IN ('migration:0013','migration:0014'); DROP TABLE vcs_authorizations; DROP TABLE vcs_links; DELETE FROM meta WHERE key='migration:0012'; DROP TRIGGER manual_operation_note_after_event; DROP TABLE manual_operation_notes; DELETE FROM meta WHERE key='migration:0011'; DROP TABLE generated_prompts; DROP TABLE instruction_proposals; DROP TABLE memory_items; DELETE FROM meta WHERE key='migration:0010'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='8' WHERE key='schema_version';
            DELETE FROM meta WHERE key='migration:0009';
            UPDATE actors SET display_name='preserve me', cost_tier='local', max_concurrency=3 WHERE actor_id='gemini';
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0304','fixture','design','interrupted','2026-11-13T00:00:00Z','2026-11-13T00:00:00Z');
            INSERT INTO sessions(session_id,external_session_id,ticket_id,worker_actor_id,cli_kind,model,started_at,capture_provenance)
                VALUES('session','external','KKT-0304','gemini','gemini','fixture','2026-11-13T00:00:00Z','{}');
            INSERT INTO reports VALUES('report','KKT-0304',1,'report.md','[]','gemini','2026-11-13T00:00:00Z');
            INSERT INTO verdicts VALUES('verdict','KKT-0304','stage1','accept',NULL,'fixture',NULL,'gemini','fixture',
                'external','2026-11-13T00:00:00Z',NULL,'','hash');
            """);
        string[] tables = ["actors", "tickets", "sessions", "reports", "verdicts"];
        var before = tables.Select(file.Dump).ToArray();
        if (fail)
        {
            file.Execute("CREATE TABLE actors_v9(existing TEXT)");
            var metadata = file.Dump("meta");
            var schema = file.Dump("sqlite_master");
            Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(file.ConnectionString));
            Assert.Equal(before, tables.Select(file.Dump));
            Assert.Equal(metadata, file.Dump("meta"));
            Assert.Equal(schema, file.Dump("sqlite_master"));
            file.Execute("DROP TABLE actors_v9");
        }
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(before, tables.Select(file.Dump));
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("0", file.Scalar("SELECT count(*) FROM pragma_foreign_key_check"));
        Assert.Equal("1", file.Scalar("SELECT count(*) FROM sqlite_master WHERE name='actors_single_boss'"));
        var migratedMetadata = file.Dump("meta");
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(migratedMetadata, file.Dump("meta"));
        Assert.Equal(before, tables.Select(file.Dump));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V9ConsultMigrationPreservesDataAndRollsBackAtomically(bool fail)
    {
        using var file = new DatabaseFile();
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        file.Execute(LegacySessionSchema.RestoreV16 + """
            DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE active_prompt_templates; DROP TABLE prompt_templates; DROP TABLE branch_strategy; DROP TABLE dev_milestones; DELETE FROM meta WHERE key IN ('migration:0013','migration:0014'); DROP TABLE vcs_authorizations; DROP TABLE vcs_links; DELETE FROM meta WHERE key='migration:0012'; DROP TRIGGER manual_operation_note_after_event; DROP TABLE manual_operation_notes; DELETE FROM meta WHERE key='migration:0011'; DROP TABLE generated_prompts; DROP TABLE instruction_proposals; DROP TABLE memory_items;
            DELETE FROM meta WHERE key='migration:0010'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='9' WHERE key='schema_version';
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0403','existing','implement','new','2026-11-13T00:00:00Z','2026-11-13T00:00:00Z');
            INSERT INTO events VALUES('existing','2026-11-13T00:00:00Z','gemini','KKT-0403','registered','{}',0,0);
            """);
        string[] tables = ["actors", "tickets", "events", "verdicts", "sessions", "reports"];
        var before = tables.Select(file.Dump).ToArray();
        if (fail)
        {
            // Fail after memory_items has been created: the entire migration must roll back.
            file.Execute("CREATE TABLE instruction_proposals(existing TEXT)");
            var meta = file.Dump("meta"); var schema = file.Dump("sqlite_master");
            Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(file.ConnectionString));
            Assert.Equal(meta, file.Dump("meta")); Assert.Equal(schema, file.Dump("sqlite_master"));
            Assert.Equal(before, tables.Select(file.Dump));
            file.Execute("DROP TABLE instruction_proposals");
        }
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(before, tables.Select(file.Dump));
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("0", file.Scalar("SELECT COUNT(*) FROM pragma_foreign_key_check"));
        // Exercise the MV4 vocabulary and the self FK that represents supersession.
        file.Execute("""
            INSERT INTO memory_items VALUES('summary','critical','summary','summary body',NULL,'2026-11-13T00:00:00Z',NULL);
            INSERT INTO memory_items VALUES('old','low','note','old body','source','2026-11-12T00:00:00Z','summary');
            """);
        Assert.Throws<SqliteException>(() => file.Execute("INSERT INTO memory_items VALUES('bad','urgent','note','body',NULL,'date',NULL)"));
        Assert.Throws<SqliteException>(() => file.Execute("INSERT INTO memory_items VALUES('bad','low','other','body',NULL,'date',NULL)"));
        // DatabaseFile.Execute intentionally leaves foreign_keys at SQLite's default; enable for this assertion.
        Assert.Throws<SqliteException>(() => file.Execute("PRAGMA foreign_keys=ON; INSERT INTO memory_items VALUES('bad','low','note','body',NULL,'date','missing')"));
        var migratedMeta = file.Dump("meta"); var memory = file.Dump("memory_items");
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(migratedMeta, file.Dump("meta")); Assert.Equal(memory, file.Dump("memory_items"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V10ManualNotesMigrationBackfillsPreservesAndRollsBack(bool fail)
    {
        using var file = new DatabaseFile();
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        file.Execute(LegacySessionSchema.RestoreV16 + """
            DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE active_prompt_templates; DROP TABLE prompt_templates; DROP TABLE branch_strategy; DROP TABLE dev_milestones; DELETE FROM meta WHERE key IN ('migration:0013','migration:0014'); DROP TABLE vcs_authorizations; DROP TABLE vcs_links; DELETE FROM meta WHERE key='migration:0012'; DROP TRIGGER manual_operation_note_after_event; DROP TABLE manual_operation_notes;
            DELETE FROM meta WHERE key='migration:0011'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='10' WHERE key='schema_version';
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0405','existing','implement','new','2026-11-13','2026-11-13');
            INSERT INTO events VALUES('manual','2026-11-13','gemini','KKT-0405','status_changed','{}',1,0);
            INSERT INTO events VALUES('normal','2026-11-13','gemini','KKT-0405','registered','{}',0,0);
            """);
        var events = file.Dump("events"); var actors = file.Dump("actors"); var tickets = file.Dump("tickets");
        if (fail)
        {
            file.Execute("CREATE TRIGGER manual_operation_note_after_event AFTER INSERT ON events BEGIN SELECT 1; END;");
            var meta = file.Dump("meta"); var schema = file.Dump("sqlite_master");
            Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(file.ConnectionString));
            Assert.Equal(meta, file.Dump("meta")); Assert.Equal(schema, file.Dump("sqlite_master"));
            file.Execute("DROP TRIGGER manual_operation_note_after_event");
        }
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(events, file.Dump("events")); Assert.Equal(actors, file.Dump("actors")); Assert.Equal(tickets, file.Dump("tickets"));
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("1", file.Scalar("SELECT COUNT(*) FROM manual_operation_notes WHERE event_id='manual' AND acknowledged_by IS NULL"));
        Assert.Throws<SqliteException>(() => file.Execute("PRAGMA foreign_keys=ON; UPDATE manual_operation_notes SET acknowledged_by='missing',acknowledged_at='2026-11-13'"));
        Assert.Throws<SqliteException>(() => file.Execute("UPDATE manual_operation_notes SET acknowledged_by='gemini'"));
        Assert.Equal("0", file.Scalar("SELECT COUNT(*) FROM pragma_foreign_key_check"));
        var notes = file.Dump("manual_operation_notes"); var metadata = file.Dump("meta");
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(notes, file.Dump("manual_operation_notes")); Assert.Equal(metadata, file.Dump("meta"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V11VcsMigrationPreservesDataAndRollsBackAtomically(bool fail)
    {
        using var file = new DatabaseFile();
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        file.Execute(LegacySessionSchema.RestoreV16 + """
            DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE active_prompt_templates; DROP TABLE prompt_templates; DROP TABLE branch_strategy; DROP TABLE dev_milestones; DELETE FROM meta WHERE key IN ('migration:0013','migration:0014'); DROP TABLE vcs_authorizations; DROP TABLE vcs_links;
            DELETE FROM meta WHERE key='migration:0012'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='11' WHERE key='schema_version';
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0501','existing','implement','accepted','2026-11-13','2026-11-13');
            INSERT INTO events VALUES('existing','2026-11-13','gemini','KKT-0501','registered','{}',0,0);
            """);
        var tickets = file.Dump("tickets"); var actors = file.Dump("actors"); var events = file.Dump("events");
        if (fail)
        {
            // Fail after vcs_links was created; neither DDL nor metadata may leak.
            file.Execute("CREATE TABLE vcs_authorizations(existing TEXT)");
            var meta = file.Dump("meta"); var schema = file.Dump("sqlite_master");
            Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(file.ConnectionString));
            Assert.Equal(meta, file.Dump("meta")); Assert.Equal(schema, file.Dump("sqlite_master"));
            Assert.Equal(events, file.Dump("events"));
            file.Execute("DROP TABLE vcs_authorizations");
        }
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal("29", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal(tickets, file.Dump("tickets")); Assert.Equal(actors, file.Dump("actors")); Assert.Equal(events, file.Dump("events"));
        Assert.Equal("link_id,ticket_id,host_kind,branch_name,base_branch,pr_url,pr_state,merged_at",
            file.Scalar("SELECT group_concat(name,',') FROM pragma_table_info('vcs_links')"));
        file.Execute("INSERT INTO vcs_links VALUES('link','KKT-0501','gitlab','ticket/KKT-0501','milestone/DM5',NULL,NULL,NULL)");
        Assert.Throws<SqliteException>(() => file.Execute("INSERT INTO vcs_links VALUES('bad','KKT-0501','other','b','main',NULL,NULL,NULL)"));
        Assert.Throws<SqliteException>(() => file.Execute("PRAGMA foreign_keys=ON; INSERT INTO vcs_links VALUES('bad','KKT-9999','github','b','main',NULL,NULL,NULL)"));
        Assert.Equal("0", file.Scalar("SELECT count(*) FROM pragma_foreign_key_check"));
        var links = file.Dump("vcs_links"); var metadata = file.Dump("meta");
        using (var db = new SqliteTicketingDatabase(file.ConnectionString)) { }
        Assert.Equal(links, file.Dump("vcs_links")); Assert.Equal(metadata, file.Dump("meta"));
    }

    // Frozen KKT-0201 v2 migration, applied to the frozen v1 schema below.
    private const string V2ActorsSchema = """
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
        """;

    // Frozen KKT-0105 schema: exercises an actual pre-Registry database, not a v2 DB relabeled v1.
    private const string V1Schema = """
        CREATE TABLE meta (key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL);
        INSERT INTO meta VALUES('schema_version','1'),('migration:0001','2026-11-10T00:00:00Z');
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
        """;

    private sealed class DatabaseFile : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "kkt0105-persistence-" + Guid.NewGuid().ToString("N"));
        public string ConnectionString { get; }
        public DatabaseFile()
        {
            Directory.CreateDirectory(directory);
            ConnectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "tickets.db"), Pooling = false }.ToString();
        }
        public ServiceProvider Provider()
        {
            var services = new ServiceCollection();
            services.AddTicketingSqlite(ConnectionString);
            return services.BuildServiceProvider();
        }
        public void Execute(string sql)
        {
            using var connection = new SqliteConnection(ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        public string Scalar(string sql)
        {
            using var connection = new SqliteConnection(ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
        }
        public string Dump(string table)
        {
            using var connection = new SqliteConnection(ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            // Compare all frozen v1 ticket columns across migrations; v7 adds nullable milestone.
            var columns = table == "tickets" ?
                "ticket_id,title,kind,status,previous_status,assignee_actor_id,instruction_ref,baseline_json,reject_count,last_reject_reason_code,created_at,updated_at" : "*";
            if (table == "sessions") columns = "session_id,external_session_id,ticket_id,worker_actor_id,cli_kind,model,started_at,ended_at,exit_code,error_kind,capture_provenance";
            var isSessionView = false;
            if (table == "sessions")
            {
                command.CommandText = "SELECT type FROM sqlite_master WHERE name='sessions'";
                isSessionView = (string?)command.ExecuteScalar() == "view";
            }
            // These migration comparisons cover pre-0018 actor rows; seed coverage lives in SystemActorTests.
            var filter = table == "actors" ? " WHERE actor_id<>'system:zipdekure'" : "";
            command.CommandText = $"SELECT {columns} FROM {table}{filter} ORDER BY {(isSessionView ? "recorded_order" : "rowid")}";
            using var reader = command.ExecuteReader();
            var rows = new List<object[]>();
            while (reader.Read())
            {
                var values = new object[reader.FieldCount];
                reader.GetValues(values);
                rows.Add(values);
            }
            return System.Text.Json.JsonSerializer.Serialize(rows);
        }
        public void Dispose() => Directory.Delete(directory, true);
    }
}
