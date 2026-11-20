using System.Reflection;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Doctor.Infrastructure;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class SystemActorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "system-actor-" + Guid.NewGuid());
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "project.db"), Pooling = false }.ToString();
    private static readonly ActorId SystemId = new("system:zipdekure");
    public SystemActorTests() => Directory.CreateDirectory(root);
    private void Sql(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
    }
    private string Rows(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = sql; using var r = cmd.ExecuteReader();
        var rows = new List<object[]>();
        while (r.Read()) { var row = new object[r.FieldCount]; r.GetValues(row); rows.Add(row); }
        return JsonSerializer.Serialize(rows);
    }
    private void Legacy()
    {
        var migrations = (string[])typeof(SqliteTicketingDatabase).GetField("Migrations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
        foreach (var migration in migrations.Take(17)) Sql(migration);
        Sql("INSERT INTO meta VALUES('schema_version','17')");
    }
    [Fact]
    public void MigrationPreservesAllActorValuesAndSeedsOnce()
    {
        Legacy();
        Sql("""
            INSERT INTO actors VALUES('legacy','Legacy','manual',NULL,'original path','original probe','["m"]','["skill"]','paid',4,'disabled',0,'created','updated','{"legacy":true}');
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'created','updated');
            """);
        var before = Rows("SELECT * FROM actors ORDER BY actor_id");
        using (var db = new SqliteTicketingDatabase(Connection)) { }
        Assert.Equal(before, Rows("SELECT * FROM actors WHERE actor_id<>'system:zipdekure' ORDER BY actor_id"));
        Assert.Equal("[[\"system:zipdekure\",\"ZipDeKure (system)\",\"system\",\"active\",0]]", Rows("SELECT actor_id,display_name,actor_kind,state,is_boss FROM actors WHERE actor_id='system:zipdekure'"));
        var seeded = Rows("SELECT * FROM actors ORDER BY actor_id");
        using (var db = new SqliteTicketingDatabase(Connection)) { }
        Assert.Equal(seeded, Rows("SELECT * FROM actors ORDER BY actor_id"));
        // Reapplying migration 0018 also preserves an existing seed.
        Sql(LegacySessionSchema.RestoreV19 + "DELETE FROM meta WHERE key='migration:0018'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='17' WHERE key='schema_version'");
        using (var db = new SqliteTicketingDatabase(Connection)) { }
        Assert.Equal(seeded, Rows("SELECT * FROM actors ORDER BY actor_id"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }
    [Fact]
    public void ConflictingSeedRollsBackSchemaRowsAndMeta()
    {
        Legacy();
        Sql("INSERT INTO actors(actor_id,display_name,actor_kind,state,created_at,updated_at) VALUES('system:zipdekure','Collision','manual','disabled','old','old')");
        var schema = Rows("SELECT * FROM sqlite_master ORDER BY rowid");
        var actors = Rows("SELECT * FROM actors ORDER BY actor_id"); var meta = Rows("SELECT * FROM meta");
        Assert.ThrowsAny<Exception>(() => new SqliteTicketingDatabase(Connection));
        Assert.Equal(schema, Rows("SELECT * FROM sqlite_master ORDER BY rowid"));
        Assert.Equal(actors, Rows("SELECT * FROM actors ORDER BY actor_id")); Assert.Equal(meta, Rows("SELECT * FROM meta"));
    }
    [Fact]
    public void SystemCannotRegisterChangeStateAssignJudgeOrActAsBoss()
    {
        var services = new ServiceCollection(); services.AddRegistrySqlite(Connection); services.AddJudgmentSqlite(Connection);
        using var p = services.BuildServiceProvider(); var registry = p.GetRequiredService<RegistryService>();
        var actor = registry.GetActor(SystemId)!;
        Assert.NotNull(actor); Assert.Equal("System", actor.ActorKind.ToString());
        Assert.Throws<InvalidOperationException>(() => registry.RegisterActor(new(new("another-system"), "Other", actor.ActorKind, DateTimeOffset.UtcNow)));
        foreach (var state in Enum.GetValues<ActorState>())
            Assert.Throws<InvalidOperationException>(() => registry.SetState(SystemId, state));
        Assert.Throws<InvalidOperationException>(() => registry.UpdateProbe(SystemId,
            new(MeOwVERsE.KittenKitten.Common.Domain.CliKind.Fake, "test", "valid", [], DateTimeOffset.UtcNow, "test")));
        Assert.Throws<InvalidOperationException>(() => new Actor(SystemId, "System", actor.ActorKind, DateTimeOffset.UtcNow, isBoss: true));
        Assert.Throws<SqliteException>(() => Sql("UPDATE actors SET is_boss=1 WHERE actor_id='system:zipdekure'"));
        Assert.False(registry.CanAssign(SystemId)); Assert.False(registry.IsBoss(SystemId));
        Assert.Throws<UnauthorizedAccessException>(() => registry.RequireBoss(SystemId));
        var commands = new TicketCommandService(registry, p.GetRequiredService<TicketingService>(), p.GetRequiredService<IForceAuthorizationStore>(), p.GetRequiredService<MeOwVERsE.Common.Domain.IClock>(),
            p.GetRequiredService<ITicketRepository>(), p.GetRequiredService<MeOwVERsE.KittenKitten.Core.Infrastructure.SessionIdentityStore>());
        Assert.Throws<InvalidOperationException>(() => commands.RequireActor(SystemId.Value));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active));
        Assert.Throws<InvalidOperationException>(() => commands.Register([new("one", "Forbidden", Assignee: SystemId)], [], new("operator")));
        var ticketing = p.GetRequiredService<TicketingService>();
        Assert.False(ticketing.RegisterTicket("Forbidden direct assignment", new("operator"), assignee: SystemId).Success);
        var ticket = ticketing.RegisterTicket("Allowed", new("operator")).Value!;
        var verdict = new Verdict(Guid.NewGuid(), ticket.Id, VerdictStage.FinalAudit, VerdictDecision.Accept, null, "reason", SystemId, "system", "session", DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => p.GetRequiredService<JudgmentService>().RecordVerdict(verdict));
        Assert.Throws<InvalidOperationException>(() => p.GetRequiredService<IVerdictLedger>().Append(verdict));
        Sql("UPDATE tickets SET status='in_review'");
        Assert.Throws<InvalidOperationException>(() => p.GetRequiredService<JudgmentService>().Submit(verdict));
        Assert.Throws<UnauthorizedAccessException>(() => p.GetRequiredService<IManualOperationStore>().Acknowledge(Guid.NewGuid(), SystemId, DateTimeOffset.UtcNow));
        Assert.Equal("0", Rows("SELECT count(*) FROM pragma_foreign_key_list('events') WHERE [table]='actors'").Trim('[', ']'));
        Assert.Throws<InvalidOperationException>(() => p.GetRequiredService<IGuidanceStore>().RequireActor(SystemId));
        Assert.Equal("active", registry.GetActor(SystemId)!.State.ToString().ToLowerInvariant());
    }
    [Theory]
    [InlineData("DELETE FROM actors WHERE actor_id='system:zipdekure'", "system-actor-missing")]
    [InlineData("UPDATE actors SET state='disabled' WHERE actor_id='system:zipdekure'", "system-actor-invalid")]
    [InlineData("UPDATE actors SET actor_kind='manual' WHERE actor_id='system:zipdekure'", "system-actor-invalid")]
    [InlineData("PRAGMA ignore_check_constraints=ON; UPDATE actors SET is_boss=1 WHERE actor_id='system:zipdekure'", "system-actor-invalid")]
    public void DoctorDetectsMissingOrChangedSeedWithoutWriting(string change, string code)
    {
        using (var db = new SqliteTicketingDatabase(Connection)) { }
        Sql(change);
        var before = File.ReadAllBytes(Path.Combine(root, "project.db"));
        var findings = new SqliteDoctorSource(Connection, root, root).Diagnose(DateTimeOffset.UtcNow);
        Assert.Contains(findings, f => f.Code == code && f.Subject == SystemId.Value);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(root, "project.db")));
    }
    public void Dispose() => Directory.Delete(root, true);
}
