using System.Reflection;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Judgment.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// PROMPT-2: schema v26 adds the verdict prompt table. The migration is additive only, so the
/// verdicts ledger and its hash chain are exactly what they were before it ran.
/// </summary>
public sealed class VerdictPromptMigrationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "prompt2-migration-" + Guid.NewGuid());
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public VerdictPromptMigrationTests() => Directory.CreateDirectory(directory);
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

    /// <summary>Builds a datastore at schema v25 with one recorded verdict and its hash chain.</summary>
    private void CreateV25()
    {
        var migrations = Migrations();
        Assert.Equal(28, migrations.Length);
        Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
        foreach (var migration in migrations.Take(25)) Sql(migration);
        Sql("INSERT INTO meta VALUES('schema_version','25')");
        // The hash is the one the ledger itself would compute, so the chain verifies.
        var verdict = new Verdict(Guid.Parse("11111111-2222-4333-8444-555555555555"), new("KKT-0001"),
            VerdictStage.FinalAudit, VerdictDecision.Reject, "missing_file", "no file", new("auditor"),
            "model", "session", DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            reasonLocation: "ghost.txt");
        Sql($"""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('auditor','Auditor','human','active',0,'created','updated');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','legacy ticket','implement','rejected','created','updated');
            INSERT INTO verdicts(verdict_id,ticket_id,stage,decision,reason_code,reason,reason_location,
                judge_actor_id,model,session_ref,decided_at,reverses_verdict_id,prev_hash,entry_hash)
                VALUES('{verdict.VerdictId:D}','KKT-0001','final_audit','reject','missing_file','no file','ghost.txt',
                'auditor','model','session','{verdict.DecidedAt.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}',NULL,'', '{verdict.EntryHash}');
            """);
    }

    [Fact(DisplayName = "PROMPT-2/1: a v25 database migrates to v26 and the new table starts empty")]
    public void V25MigratesToV26AndTheNewTableStartsEmpty()
    {
        CreateV25();
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[\"28\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0026'"));
        // CORRECT-1 (v28) generalized the table: verdict_prompts is gone, corrections holds the rows.
        Assert.Equal("[[0]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='verdict_prompts'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='corrections'"));
        Assert.Equal("[]", Rows("SELECT * FROM corrections"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact(DisplayName = "PROMPT-2/1: the migration leaves the verdicts ledger and its chain untouched")]
    public void TheMigrationLeavesTheVerdictsLedgerAndItsChainUntouched()
    {
        CreateV25();
        var before = Rows("SELECT verdict_id,ticket_id,stage,decision,reason_code,reason,reason_location," +
            "judge_actor_id,model,session_ref,decided_at,reverses_verdict_id,prev_hash,entry_hash FROM verdicts ORDER BY rowid");
        var columns = Rows("SELECT name FROM pragma_table_info('verdicts') ORDER BY cid");

        using (var database = new SqliteTicketingDatabase(Connection)) { }

        // The verdict row and every column of the ledger are exactly what they were.
        Assert.Equal(before, Rows("SELECT verdict_id,ticket_id,stage,decision,reason_code,reason,reason_location," +
            "judge_actor_id,model,session_ref,decided_at,reverses_verdict_id,prev_hash,entry_hash FROM verdicts ORDER BY rowid"));
        Assert.Equal(columns, Rows("SELECT name FROM pragma_table_info('verdicts') ORDER BY cid"));
        // The hash chain still verifies after the migration.
        using var database2 = new SqliteTicketingDatabase(Connection);
        var ledger = new SqliteVerdictLedger(database2);
        var verification = new MeOwVERsE.KittenKitten.Judgment.Application.JudgmentService(ledger,
            new SqliteTicketRepository(database2), new SqliteTicketEventStore(database2), database2, null!);
        var result = verification.VerifyChain(new TicketId("KKT-0001"));
        Assert.True(result.IsValid);
        Assert.Equal(1, result.CheckedCount);
    }

    [Fact(DisplayName = "PROMPT-2/1: a fresh database is created directly at v26")]
    public void FreshDatabaseIsCreatedAtV26()
    {
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[\"28\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0026'"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact(DisplayName = "CORRECT-1/1: the correction store round-trips the pending, delivered and superseded states")]
    public void ThePromptStoreRoundTripsTheStates()
    {
        using var database = new SqliteTicketingDatabase(Connection);
        var store = new SqliteCorrectionStore(database);
        var ticket = new TicketId("KKT-0001");
        var verdictId = Guid.NewGuid();
        SeedVerdict(ticket, verdictId);

        var stored = store.InsertPending(new Correction(verdictId, ticket, CorrectionSource.Verdict, verdictId,
            "auditor", "session", "直した指示：テストを先に直せ", CorrectionState.Pending, null, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        Assert.Equal(CorrectionState.Pending, stored.State);
        Assert.Null(stored.DeliveredSessionId);

        var pending = store.GetPending(ticket);
        Assert.NotNull(pending);
        Assert.Equal(verdictId, pending!.VerdictId);
        Assert.Equal("直した指示：テストを先に直せ", pending.Prompt);

        store.MarkConsumed(verdictId, CorrectionState.Delivered, "session-0001", DateTimeOffset.UtcNow);
        Assert.Null(store.GetPending(ticket));
        var delivered = Assert.Single(store.GetByTicket(ticket));
        Assert.Equal(CorrectionState.Delivered, delivered.State);
        Assert.Equal("session-0001", delivered.DeliveredSessionId);
    }

    [Fact(DisplayName = "CORRECT-1/1: superseding a pending correction records no session")]
    public void SupersedingAPendingPromptRecordsNoSession()
    {
        using var database = new SqliteTicketingDatabase(Connection);
        var store = new SqliteCorrectionStore(database);
        var ticket = new TicketId("KKT-0001");
        var first = Guid.NewGuid();
        SeedVerdict(ticket, first);
        store.InsertPending(new Correction(first, ticket, CorrectionSource.Verdict, first,
            "auditor", "session", "first", CorrectionState.Pending, null, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));

        Assert.Equal(1, store.SupersedePending(ticket, DateTimeOffset.UtcNow));

        var superseded = Assert.Single(store.GetByTicket(ticket));
        Assert.Equal(CorrectionState.Superseded, superseded.State);
        // No run consumed it: the session stays null.
        Assert.Null(superseded.DeliveredSessionId);
        Assert.Equal(first, superseded.VerdictId);
        // A superseded correction is no longer pending.
        Assert.Null(store.GetPending(ticket));
    }

    /// <summary>Records a verdict and its ticket, so a prompt can reference the verdict.</summary>
    private void SeedVerdict(TicketId ticket, Guid verdictId)
    {
        var verdict = new Verdict(verdictId, ticket, VerdictStage.FinalAudit, VerdictDecision.Reject,
            "missing_file", "no file", new("auditor"), "model", "session",
            DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            reasonLocation: "ghost.txt");
        Sql($"""
            INSERT OR IGNORE INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('auditor','Auditor','human','active',0,'created','updated');
            INSERT OR IGNORE INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('{ticket.Value}','legacy ticket','implement','rejected','created','updated');
            INSERT INTO verdicts(verdict_id,ticket_id,stage,decision,reason_code,reason,reason_location,
                judge_actor_id,model,session_ref,decided_at,reverses_verdict_id,prev_hash,entry_hash)
                VALUES('{verdict.VerdictId:D}','{ticket.Value}','final_audit','reject','missing_file','no file','ghost.txt',
                'auditor','model','session','{verdict.DecidedAt.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}',NULL,'','{verdict.EntryHash}');
            """);
    }
}
