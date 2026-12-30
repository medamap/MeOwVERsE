using System.Reflection;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using MeOwVERsE.KittenKitten.Vcs.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// ISSUE-BRIDGE-1: schema v28 gains the external_refs table. The migration is additive:
/// no existing table, column or row is touched, and the tickets of the old database stay
/// readable. The registered values are kept as they were given.
/// </summary>
public sealed class ExternalRefMigrationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "issue-bridge-1-migration-" + Guid.NewGuid());
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public ExternalRefMigrationTests() => Directory.CreateDirectory(directory);
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(directory, true); }

    private void Sql(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private string Rows(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql;
        using var reader = command.ExecuteReader(); var rows = new List<object?[]>();
        while (reader.Read())
        {
            var row = new object[reader.FieldCount]; reader.GetValues(row);
            rows.Add(row.Select(value => value is DBNull ? null : value).ToArray());
        }
        return JsonSerializer.Serialize(rows);
    }
    private string[] Migrations() => (string[])typeof(SqliteTicketingDatabase)
        .GetField("Migrations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    /// <summary>Builds a datastore at schema v28 with an actor and two tickets.</summary>
    private void CreateV28()
    {
        var migrations = Migrations();
        Assert.Equal(29, migrations.Length);
        Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
        foreach (var migration in migrations.Take(28)) Sql(migration);
        Sql("INSERT INTO meta VALUES('schema_version','28')");
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','legacy ticket','implement','ready','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0002','second ticket','chore','new','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            """);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/1: a v28 database migrates to v29 and the old tickets stay readable")]
    public void V28MigratesToV29AndTheOldTicketsStayReadable()
    {
        CreateV28();
        var tickets = Rows("SELECT ticket_id,title,kind,status,created_at,updated_at FROM tickets ORDER BY ticket_id");
        var actors = Rows("SELECT actor_id FROM actors ORDER BY actor_id");

        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[\"29\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0029'"));
        // The migration is additive: the old rows are byte-for-byte what they were.
        Assert.Equal(tickets, Rows("SELECT ticket_id,title,kind,status,created_at,updated_at FROM tickets ORDER BY ticket_id"));
        Assert.Equal(actors, Rows("SELECT actor_id FROM actors ORDER BY actor_id"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='external_refs'"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/2: the migrated database reads the old tickets through the repository")]
    public void TheMigratedDatabaseReadsTheOldTicketsThroughTheRepository()
    {
        CreateV28();
        using var database = new SqliteTicketingDatabase(Connection);
        var repository = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketRepository(database);

        var first = repository.Get(new("KKT-0001"));
        Assert.NotNull(first);
        Assert.Equal("legacy ticket", first!.Title);
        Assert.Equal(TicketKind.Implement, first.Kind);
        Assert.Equal("KKT-0002", repository.Get(new("KKT-0002"))!.Id.Value);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/3: a fresh database is created directly at v29")]
    public void FreshDatabaseIsCreatedAtV29()
    {
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[\"29\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='external_refs'"));
        Assert.Equal("[[0]]", Rows("SELECT count(*) FROM external_refs"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/4: the external_refs table carries the registered values unchanged")]
    public void TheTableCarriesTheRegisteredValuesUnchanged()
    {
        using (var database = new SqliteTicketingDatabase(Connection)) { }
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','legacy ticket','implement','ready','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            """);
        // The URL and the number are not checked against each other: the bridge records
        // what the host said.
        Sql("""
            INSERT INTO external_refs(ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at)
                VALUES('ref-0001','KKT-0001','github','medamap/ohm-kitten',17,
                    'https://example.invalid/not/the/number','reference','boss','2026-12-20T00:00:00.0000000');
            """);

        Assert.Equal("[[\"github\",\"medamap/ohm-kitten\",17,\"https://example.invalid/not/the/number\",\"reference\"]]",
            Rows("SELECT service,repository,number,url,role FROM external_refs"));
        // The service and the role are the only constrained tokens.
        Assert.Throws<SqliteException>(() => Sql("""
            INSERT INTO external_refs(ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at)
                VALUES('ref-0002','KKT-0001','gitea','medamap/ohm-kitten',18,'https://example.invalid/18','reference','boss','2026-12-20T00:00:00.0000000');
            """));
        Assert.Throws<SqliteException>(() => Sql("""
            INSERT INTO external_refs(ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at)
                VALUES('ref-0003','KKT-0001','github','medamap/ohm-kitten',19,'https://example.invalid/19','other','boss','2026-12-20T00:00:00.0000000');
            """));
        // A reference must point at a ticket that exists.
        Assert.Throws<SqliteException>(() => Sql("""
            INSERT INTO external_refs(ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at)
                VALUES('ref-0004','KKT-9999','github','medamap/ohm-kitten',20,'https://example.invalid/20','reference','boss','2026-12-20T00:00:00.0000000');
            """));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/5: the same identity is registered once on a ticket")]
    public void TheSameIdentityIsRegisteredOnceOnATicket()
    {
        using (var database = new SqliteTicketingDatabase(Connection)) { }
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','legacy ticket','implement','ready','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0002','second ticket','chore','new','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            """);
        Sql("""
            INSERT INTO external_refs(ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at)
                VALUES('ref-0001','KKT-0001','github','medamap/ohm-kitten',17,'https://example.invalid/17','reference','boss','2026-12-20T00:00:00.0000000');
            """);

        // The identity is (ticket, service, repository, number, role): the same reference on
        // another ticket is another reference, the same one twice is refused by the database.
        Assert.Throws<SqliteException>(() => Sql("""
            INSERT INTO external_refs(ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at)
                VALUES('ref-0002','KKT-0001','github','medamap/ohm-kitten',17,'https://example.invalid/17','reference','boss','2026-12-20T00:00:00.0000000');
            """));
        Sql("""
            INSERT INTO external_refs(ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at)
                VALUES('ref-0003','KKT-0002','github','medamap/ohm-kitten',17,'https://example.invalid/17','reference','boss','2026-12-20T00:00:00.0000000');
            """);
        // Another role of the same Issue is another reference.
        Sql("""
            INSERT INTO external_refs(ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at)
                VALUES('ref-0004','KKT-0002','github','medamap/ohm-kitten',17,'https://example.invalid/17','bridge_issue','boss','2026-12-20T00:00:00.0000000');
            """);
        Assert.Equal("[[\"ref-0001\"],[\"ref-0003\"],[\"ref-0004\"]]",
            Rows("SELECT ref_id FROM external_refs ORDER BY rowid"));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/6: the store registers the same identity once and finds it by number")]
    public void TheStoreRegistersTheSameIdentityOnceAndFindsItByNumber()
    {
        CreateV28();
        using var database = new SqliteTicketingDatabase(Connection);
        var store = new SqliteExternalRefStore(database);
        var now = DateTimeOffset.Parse("2026-12-24T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind);
        var first = new ExternalRef(Guid.Parse("22222222-3333-4444-8555-666666666661"), new("KKT-0001"),
            VcsHost.Github, "medamap/ohm-kitten", 17, "https://example.invalid/17",
            ExternalRefRole.Reference, new("boss"), now);
        var second = new ExternalRef(Guid.Parse("22222222-3333-4444-8555-666666666662"), new("KKT-0001"),
            VcsHost.Github, "medamap/ohm-kitten", 17, "https://example.invalid/17",
            ExternalRefRole.Reference, new("boss"), now.AddMinutes(5));

        var registered = store.Register(first);
        Assert.Equal(first.RefId, registered.RefId);
        // Registering the same identity again returns the reference that is already there.
        var again = store.Register(second);
        Assert.Equal(first.RefId, again.RefId);
        Assert.Single(store.GetByTicket(new("KKT-0001")));

        Assert.Equal(new[] { new TicketId("KKT-0001") },
            store.FindTickets(VcsHost.Github, "medamap/ohm-kitten", 17));
        Assert.Empty(store.FindTickets(VcsHost.Gitlab, "medamap/ohm-kitten", 17));
        Assert.Empty(store.FindTickets(VcsHost.Github, "medamap/ohm-kitten", 18));
    }
}
