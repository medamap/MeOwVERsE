using System.Reflection;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Judgment.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// CORRECT-1: schema v28 generalizes verdict_prompts into corrections. Rows written before
/// the migration keep their identity, state and delivery record; the author and session are
/// read from the verdict each row was written with. The verdicts ledger is not touched.
/// </summary>
public sealed class CorrectionMigrationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "correct1-migration-" + Guid.NewGuid());
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public CorrectionMigrationTests() => Directory.CreateDirectory(directory);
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

    private static readonly Guid PendingVerdict = Guid.Parse("11111111-2222-4333-8444-555555555551");
    private static readonly Guid DeliveredVerdict = Guid.Parse("11111111-2222-4333-8444-555555555552");
    private static readonly Guid SupersededVerdict = Guid.Parse("11111111-2222-4333-8444-555555555553");

    /// <summary>Builds a datastore at schema v27 with three verdicts and one stored prompt each:
    /// pending, delivered and superseded.</summary>
    private void CreateV27()
    {
        var migrations = Migrations();
        Assert.Equal(28, migrations.Length);
        Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
        foreach (var migration in migrations.Take(27)) Sql(migration);
        Sql("INSERT INTO meta VALUES('schema_version','27')");
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('auditor','Auditor','human','active',0,'created','updated');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','legacy ticket','implement','rejected','created','updated');
            """);
        SeedVerdict(PendingVerdict, "");
        SeedVerdict(DeliveredVerdict, "");
        SeedVerdict(SupersededVerdict, "");
        Sql($"""
            INSERT INTO verdict_prompts(verdict_id,ticket_id,prompt,state,delivered_session_id,created_at,updated_at)
                VALUES('{PendingVerdict:D}','KKT-0001','pending instruction','pending',NULL,'2026-01-01T00:00:00.0000000','2026-01-01T00:00:00.0000000');
            INSERT INTO verdict_prompts(verdict_id,ticket_id,prompt,state,delivered_session_id,created_at,updated_at)
                VALUES('{DeliveredVerdict:D}','KKT-0001','delivered instruction','delivered','session-0009','2026-01-02T00:00:00.0000000','2026-01-02T00:00:00.0000000');
            INSERT INTO verdict_prompts(verdict_id,ticket_id,prompt,state,delivered_session_id,created_at,updated_at)
                VALUES('{SupersededVerdict:D}','KKT-0001','superseded instruction','superseded',NULL,'2026-01-03T00:00:00.0000000','2026-01-03T00:00:00.0000000');
            """);
    }

    private void SeedVerdict(Guid verdictId, string prevHash)
    {
        var verdict = new MeOwVERsE.KittenKitten.Judgment.Domain.Verdict(verdictId, new("KKT-0001"),
            MeOwVERsE.KittenKitten.Judgment.Domain.VerdictStage.FinalAudit,
            MeOwVERsE.KittenKitten.Judgment.Domain.VerdictDecision.Reject, "missing_file", "no file",
            new("auditor"), "model", "session",
            DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            reasonLocation: "ghost.txt");
        Sql($"""
            INSERT INTO verdicts(verdict_id,ticket_id,stage,decision,reason_code,reason,reason_location,
                judge_actor_id,model,session_ref,decided_at,reverses_verdict_id,prev_hash,entry_hash)
                VALUES('{verdict.VerdictId:D}','KKT-0001','final_audit','reject','missing_file','no file','ghost.txt',
                'auditor','model','session','{verdict.DecidedAt.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}',NULL,'{prevHash}', '{verdict.EntryHash}');
            """);
    }

    [Fact(DisplayName = "CORRECT-1/1: a v27 database migrates to v28 and the prompts become corrections")]
    public void V27MigratesToV28AndThePromptsBecomeCorrections()
    {
        CreateV27();
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[\"28\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0028'"));
        // The old table is gone; the new one holds the three rows with their identity kept.
        Assert.Equal("[[0]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='verdict_prompts'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='corrections'"));
        var rows = Rows("SELECT correction_id,source,verdict_id,author,session,state,delivered_session_id FROM corrections ORDER BY rowid");
        Assert.Contains(PendingVerdict.ToString("D"), rows);
        Assert.Contains("\"verdict\"", rows);
        Assert.Contains("\"auditor\"", rows);
        Assert.Contains("\"session\"", rows);
        Assert.Contains("\"pending\"", rows);
        Assert.Contains("\"delivered\"", rows);
        Assert.Contains("\"session-0009\"", rows);
        Assert.Contains("\"superseded\"", rows);
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact(DisplayName = "CORRECT-1/1: the migrated corrections read back through the store")]
    public void TheMigratedCorrectionsReadBackThroughTheStore()
    {
        CreateV27();
        using var database = new SqliteTicketingDatabase(Connection);
        var store = new SqliteCorrectionStore(database);
        var ticket = new TicketId("KKT-0001");

        var all = store.GetByTicket(ticket);
        Assert.Equal(3, all.Count);
        Assert.Equal((1, 1, 1), store.CountByState(ticket));
        var pending = store.GetPending(ticket);
        Assert.NotNull(pending);
        Assert.Equal(PendingVerdict, pending!.CorrectionId);
        Assert.Equal("pending instruction", pending.Prompt);
        var delivered = all.Single(c => c.State == MeOwVERsE.KittenKitten.Judgment.Domain.CorrectionState.Delivered);
        Assert.Equal("session-0009", delivered.DeliveredSessionId);
    }

    [Fact(DisplayName = "CORRECT-1/1: a fresh database is created directly at v28")]
    public void FreshDatabaseIsCreatedAtV28()
    {
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[\"28\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='corrections'"));
        Assert.Equal("[[0]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='verdict_prompts'"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }
}
