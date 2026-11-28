using System.Reflection;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Registry.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class ParticipantMigrationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "participant-migration-" + Guid.NewGuid());
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public ParticipantMigrationTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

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

    private void CreateV23()
    {
        var migrations = Migrations();
        Assert.Equal(26, migrations.Length);
        Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
        foreach (var migration in migrations.Take(23)) Sql(migration);
        Sql("INSERT INTO meta VALUES('schema_version','23')");
    }

    [Fact]
    public void V23MigratesToV24PreservingRowsAndAddingOnlyNewTablesAndColumns()
    {
        CreateV23();
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'created','updated');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','legacy ticket','implement','ready','created','updated');
            """);
        var actors = Rows("SELECT * FROM actors ORDER BY actor_id");
        var tickets = Rows("SELECT ticket_id,title,kind,status,created_at,updated_at FROM tickets ORDER BY ticket_id");

        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal(actors, Rows("SELECT * FROM actors ORDER BY actor_id"));
        Assert.Equal(tickets, Rows("SELECT ticket_id,title,kind,status,created_at,updated_at FROM tickets ORDER BY ticket_id"));
        Assert.Equal("[[\"26\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0024'"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact]
    public void V24CreatesTheParticipantTablesAndTheNewTicketAndArchiveColumns()
    {
        CreateV23();
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='participants'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='participant_actors'"));
        foreach (var column in new[] { "implementer_participant_id", "auditor_participant_id" })
        {
            Assert.Equal("[[1]]", Rows($"SELECT count(*) FROM pragma_table_info('tickets') WHERE name='{column}'"));
            Assert.Equal("[[1]]", Rows($"SELECT count(*) FROM pragma_table_info('archives') WHERE name='{column}'"));
        }
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM pragma_table_info('archives') WHERE name='summary'"));
    }

    [Fact]
    public void FreshDatabaseIsCreatedDirectlyAtV24()
    {
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[\"26\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='participants'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='participant_actors'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0024'"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact]
    public void TheNewTablesCarryNoCheckConstraintsAndTheNewColumnsAreNullable()
    {
        CreateV23();
        Sql("""
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0002','nullable','chore','new','now','now');
            INSERT INTO archives(archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at)
                VALUES('archive-0002','KKT-0002',1,'document','/tmp/archive-0002.zip','hash','manifest','now');
            """);
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        // The participant tokens are validated by the domain layer, not by the database.
        Sql("INSERT INTO participants(participant_id,display_name,kind,created_at,updated_at) VALUES('Any Token','Name','unknown-kind','now','now')");
        Assert.Equal("[[\"Any Token\"]]", Rows("SELECT participant_id FROM participants"));
        Assert.Equal("[[\"unknown-kind\"]]", Rows("SELECT kind FROM participants"));
        foreach (var table in new[] { "participants", "participant_actors" })
            Assert.DoesNotContain("CHECK", Rows($"SELECT sql FROM sqlite_master WHERE type='table' AND name='{table}'"),
                StringComparison.OrdinalIgnoreCase);

        Assert.Equal("[[null,null]]", Rows("SELECT implementer_participant_id,auditor_participant_id FROM tickets ORDER BY ticket_id"));
        Assert.Equal("[[null,null]]", Rows("SELECT implementer_participant_id,auditor_participant_id FROM archives ORDER BY archive_id"));
        Assert.Equal("[[null]]", Rows("SELECT summary FROM archives ORDER BY archive_id"));
    }

    [Fact]
    public void ParticipantActorBindingsAreKeyedByBothIdentifiers()
    {
        CreateV23();
        using var database = new SqliteTicketingDatabase(Connection);
        var actors = new SqliteActorRepository(database);
        var participants = new SqliteParticipantRepository(database);
        var alpha = new ParticipantId("alpha");
        var beta = new ParticipantId("beta");
        var actorA = new ActorId("actor-a");
        var actorB = new ActorId("actor-b");
        var now = DateTimeOffset.Parse("2026-11-24T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind);
        actors.Register(new(actorA, "Actor A", ActorKind.Manual, now, state: ActorState.Active));
        actors.Register(new(actorB, "Actor B", ActorKind.Manual, now, state: ActorState.Active));
        participants.Register(new(alpha, "Alpha", ParticipantKind.Human, now));
        participants.Register(new(beta, "Beta", ParticipantKind.Human, now));

        participants.BindActor(alpha, actorA);
        participants.BindActor(alpha, actorA);
        Assert.Equal(new[] { actorA }, participants.GetActors(alpha));
        Assert.Equal("[[\"alpha\",\"actor-a\"]]", Rows("SELECT participant_id,actor_id FROM participant_actors"));

        participants.BindActor(alpha, actorB);
        participants.BindActor(beta, actorA);
        Assert.Equal(new[] { actorA, actorB }, participants.GetActors(alpha));
        Assert.Equal(new[] { alpha }, participants.GetParticipants(actorB));
        Assert.Equal(new[] { alpha, beta }, participants.GetParticipants(actorA));
        Assert.Equal("[[\"alpha\",\"actor-a\"],[\"alpha\",\"actor-b\"],[\"beta\",\"actor-a\"]]",
            Rows("SELECT participant_id,actor_id FROM participant_actors ORDER BY participant_id,actor_id"));
    }
}
