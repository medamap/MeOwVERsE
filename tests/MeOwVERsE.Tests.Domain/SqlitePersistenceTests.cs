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
        Assert.Equal("1", file.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.EndsWith("Z", file.Scalar("SELECT value FROM meta WHERE key='migration:0001'"));
        Assert.Equal("events,force_authorizations,force_operations,meta,ticket_relations,tickets",
            file.Scalar("SELECT group_concat(name,',') FROM (SELECT name FROM sqlite_master WHERE type='table' ORDER BY name)"));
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
        Assert.Equal(4, first.GetRequiredService<ITicketEventStore>().GetAll().Count);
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
        public void Dispose() => Directory.Delete(directory, true);
    }
}
