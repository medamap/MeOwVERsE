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

public sealed class AntigravityMigrationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "agy-migration-" + Guid.NewGuid());
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();
    public AntigravityMigrationTests() => Directory.CreateDirectory(directory);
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
        using var reader = command.ExecuteReader();
        var rows = new List<object[]>();
        while (reader.Read()) { var row = new object[reader.FieldCount]; reader.GetValues(row); rows.Add(row); }
        return JsonSerializer.Serialize(rows);
    }
    private void CreateV21()
    {
        var migrations = (string[])typeof(SqliteTicketingDatabase)
            .GetField("Migrations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Assert.Equal(27, migrations.Length);
        Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
        foreach (var migration in migrations.Take(21)) Sql(migration);
        Sql("INSERT INTO meta VALUES('schema_version','21')");
    }
    private void RegisterAndCheck()
    {
        var services = new ServiceCollection(); services.AddRegistrySqlite(Connection);
        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<RegistryService>();
        var actor = registry.RegisterActor(new(new("agy-worker"), "Antigravity", ActorKind.Cli,
            DateTimeOffset.UtcNow, CliKind.Antigravity, "agy", "probe"));
        Assert.Equal(CliKind.Antigravity, registry.GetActor(actor.ActorId)!.CliKind);
        Assert.Equal("[[\"27\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[\"antigravity\"]]", Rows("SELECT cli_kind FROM actors WHERE actor_id='agy-worker'"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact]
    public void V21MigratesToCurrentAndRegistersAntigravity()
    {
        CreateV21();
        Assert.Throws<SqliteException>(() => Sql("INSERT INTO actors(actor_id,actor_kind,cli_kind,state,created_at,updated_at) VALUES('rejected','cli','antigravity','disabled','old','old')"));
        RegisterAndCheck();
    }

    [Fact]
    public void RebuildPreservesEveryActorValueAndBossConstraint()
    {
        CreateV21();
        Sql("""
            INSERT INTO actors VALUES('legacy','Legacy','cli','codex','original path','original probe','["m"]',
                '["skill"]','paid',4,'disabled',0,'created','updated','{"legacy":true}');
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'created','updated');
            """);
        var actors = Rows("SELECT * FROM actors ORDER BY actor_id");
        using (var database = new SqliteTicketingDatabase(Connection)) { }
        Assert.Equal(actors, Rows("SELECT * FROM actors ORDER BY actor_id"));
        Assert.Throws<SqliteException>(() => Sql("INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at) VALUES('second-boss','Boss2','human','active',1,'now','now')"));
        using (var database = new SqliteTicketingDatabase(Connection)) { }
        Assert.Equal(actors, Rows("SELECT * FROM actors ORDER BY actor_id"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0022'"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact]
    public void FreshDatabaseReachesV22AndRegistersAntigravity() => RegisterAndCheck();
}
