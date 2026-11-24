using System.Reflection;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class OpenCodeMigrationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opencode-migration-" + Guid.NewGuid());
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public OpenCodeMigrationTests() => Directory.CreateDirectory(directory);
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
        using var reader = command.ExecuteReader(); var rows = new List<object[]>();
        while (reader.Read()) { var row = new object[reader.FieldCount]; reader.GetValues(row); rows.Add(row); }
        return JsonSerializer.Serialize(rows);
    }

    private void CreateV22()
    {
        var migrations = (string[])typeof(SqliteTicketingDatabase)
            .GetField("Migrations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Assert.Equal(24, migrations.Length);
        Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
        foreach (var migration in migrations.Take(22)) Sql(migration);
        Sql("INSERT INTO meta VALUES('schema_version','22')");
    }

    [Fact]
    public void V22MigratesToV23PreservingActorsAndOnlyAddsOneMigration()
    {
        CreateV22();
        Sql("""
            INSERT INTO actors VALUES('legacy','Legacy','cli','codex','original path','original probe','["m"]',
                '["skill"]','paid',4,'disabled',0,'created','updated','{"legacy":true}');
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'created','updated');
            """);
        var actors = Rows("SELECT * FROM actors ORDER BY actor_id");

        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal(actors, Rows("SELECT * FROM actors ORDER BY actor_id"));
        Assert.Equal("[[\"24\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0023'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='index' AND name='actors_single_boss'"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact]
    public void V23CheckAcceptsOpenCodeAndRejectsUnknownKinds()
    {
        CreateV22();
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Sql("INSERT INTO actors(actor_id,actor_kind,cli_kind,state,created_at,updated_at) VALUES('open-code','cli','opencode','disabled','now','now')");
        Assert.Throws<SqliteException>(() => Sql("INSERT INTO actors(actor_id,actor_kind,cli_kind,state,created_at,updated_at) VALUES('unknown','cli','unknown','disabled','now','now')"));
    }

    [Fact]
    public void RegisteringOpenCodePersistsTheWireValue()
    {
        CreateV22();
        using var services = new ServiceCollection().AddRegistrySqlite(Connection).BuildServiceProvider();
        var registry = services.GetRequiredService<RegistryService>();
        var actor = registry.RegisterActor(new(new("opencode-worker"), "OpenCode", ActorKind.Cli,
            DateTimeOffset.UtcNow, CliKind.OpenCode, "opencode", "probe"));

        Assert.Equal(CliKind.OpenCode, registry.GetActor(actor.ActorId)!.CliKind);
        Assert.Equal("[[\"opencode\"]]", Rows("SELECT cli_kind FROM actors WHERE actor_id='opencode-worker'"));
    }
}
