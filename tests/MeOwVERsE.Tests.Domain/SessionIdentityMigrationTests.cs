using System.Reflection;
using System.Globalization;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Judgment.Infrastructure;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class SessionIdentityMigrationTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), "session-identity-" + Guid.NewGuid() + ".db");
    private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
    public SessionIdentityMigrationTests()
    {
        var migrations = (string[])typeof(SqliteTicketingDatabase).GetField("Migrations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
        foreach (var migration in migrations.Take(16)) Sql(migration);
        Sql("INSERT INTO meta VALUES('schema_version','16'); INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at) VALUES('SI-0001','test','chore','ready','now','now'),('other','test','chore','ready','now','now');");
    }
    private void Sql(string sql) { using var c = new SqliteConnection(ConnectionString); c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
    private string Rows(string sql)
    {
        using var c = new SqliteConnection(ConnectionString); c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql;
        using var r = cmd.ExecuteReader(); var rows = new List<object[]>();
        while (r.Read()) { var row = new object[r.FieldCount]; r.GetValues(row); rows.Add(row); }
        return JsonSerializer.Serialize(rows);
    }
    private void Seed() => Sql("""
        INSERT INTO sessions(rowid,session_id,external_session_id,ticket_id,worker_actor_id,cli_kind,model,started_at,ended_at,exit_code,error_kind,capture_provenance) VALUES
        (2,'old-not-uuid',' raw ID ','SI-0001','gemini','gemini','one','2026-11-12','2026-11-13',0,NULL,'broken provenance'),
        (9,'second',' raw ID ','SI-0001','gemini','gemini','two','2026-11-10','2026-11-11',NULL,'quota','{}'),
        (15,'last',' raw ID ','SI-0001','gemini','gemini','three','2026-11-10',NULL,NULL,NULL,'original'),
        (20,'case',' raw id ','other','gemini','gemini','one','2026-11-10','2026-11-11',0,NULL,'original');
        """);

    [Fact(DisplayName = "SI-10/12: raw grouping, legacy values, gaps and append order survive migration and reopen")]
    public void PreservesLegacyRowsAndDeterministicIdentity()
    {
        Seed();
        var before = Rows("SELECT * FROM sessions ORDER BY rowid");
        using (var db = new SqliteTicketingDatabase(ConnectionString)) { }
        Assert.Equal(before, Rows("SELECT session_id,external_session_id,ticket_id,worker_actor_id,cli_kind,model,started_at,ended_at,exit_code,error_kind,capture_provenance FROM sessions ORDER BY recorded_order"));
        Assert.Equal("[[\"old-not-uuid\",1,2,\"unknown\",\"unknown\"],[\"old-not-uuid\",2,9,\"unknown\",\"unknown\"],[\"old-not-uuid\",3,15,\"unknown\",\"unknown\"],[\"case\",1,20,\"unknown\",\"unknown\"]]", Rows("SELECT external_session_pk,attempt_no,recorded_order,operation,outcome FROM session_attempts ORDER BY recorded_order"));
        Assert.Equal("[[\"2026-11-12\",{}]]", Rows("SELECT first_observed_at,external_created_at FROM external_sessions WHERE external_session_pk='old-not-uuid'"));
        var migrated = Rows("SELECT * FROM session_attempts ORDER BY recorded_order");
        using (var db = new SqliteTicketingDatabase(ConnectionString)) { }
        Assert.Equal(migrated, Rows("SELECT * FROM session_attempts ORDER BY recorded_order"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Theory(DisplayName = "SI-11/12: ambiguous identity rolls back the entire migration and reports conflicts")]
    [InlineData("ticket_id='other'")]
    [InlineData("worker_actor_id='claude-code'")]
    [InlineData("cli_kind='other'")]
    [InlineData("ended_at=NULL")]
    [InlineData("worker_actor_id='missing'")]
    public void ConflictRollsBackAndRetryIsDeterministic(string change)
    {
        Seed(); Sql("PRAGMA foreign_keys=OFF; DROP INDEX sessions_external_session_id; DROP INDEX sessions_active_ticket; UPDATE sessions SET " + change + " WHERE session_id='second'");
        var schema = Rows("SELECT * FROM sqlite_master ORDER BY rowid"); var rows = Rows("SELECT rowid,* FROM sessions ORDER BY rowid"); var meta = Rows("SELECT * FROM meta");
        var error = Assert.Throws<InvalidOperationException>(() => new SqliteTicketingDatabase(ConnectionString));
        Assert.Contains(" raw ID ", error.Message);
        Assert.Equal(schema, Rows("SELECT * FROM sqlite_master ORDER BY rowid")); Assert.Equal(rows, Rows("SELECT rowid,* FROM sessions ORDER BY rowid")); Assert.Equal(meta, Rows("SELECT * FROM meta"));
        Sql("UPDATE sessions SET ticket_id='SI-0001',worker_actor_id='gemini',cli_kind='gemini',ended_at='2026-11-11' WHERE session_id='second'");
        using var db = new SqliteTicketingDatabase(ConnectionString);
        Assert.Equal("[[\"old-not-uuid\",1],[\"old-not-uuid\",2],[\"old-not-uuid\",3],[\"case\",1]]", Rows("SELECT external_session_pk,attempt_no FROM session_attempts ORDER BY recorded_order"));
    }

    [Fact(DisplayName = "SI-11: every conflicting raw identity is listed without partial migration")]
    public void ReportsAllConflicts()
    {
        Seed();
        Sql("PRAGMA foreign_keys=OFF; UPDATE sessions SET ticket_id='other' WHERE session_id='second'; UPDATE sessions SET worker_actor_id='missing' WHERE session_id='case'");
        var before = Rows("SELECT rowid,* FROM sessions ORDER BY rowid");
        var error = Assert.Throws<InvalidOperationException>(() => new SqliteTicketingDatabase(ConnectionString));
        Assert.Contains(" raw ID ", error.Message); Assert.Contains(" raw id ", error.Message);
        Assert.Equal(before, Rows("SELECT rowid,* FROM sessions ORDER BY rowid"));
        Assert.Equal("[[\"16\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
    }

    [Fact(DisplayName = "SI-12/13: DDL failure preserves session refs, event payloads, hash chain and metadata")]
    public void FailureAndRetryPreserveSignedEvidence()
    {
        Seed();
        Sql("""
            INSERT INTO events VALUES('handoff','now','gemini','SI-0001','handoff_confirmed','{"session_ref":"human-session","manifest_hash":"original"}',0,0);
            CREATE TABLE session_attempts(conflict TEXT);
            """);
        var time = DateTimeOffset.Parse("2026-11-15T00:00:00Z", CultureInfo.InvariantCulture);
        var first = new Verdict(Guid.Parse("11111111-2222-4333-8444-555555555555"), new("SI-0001"), VerdictStage.Stage1,
            VerdictDecision.Accept, null, "reason", new("gemini"), "human", " raw ID ", time);
        var second = new Verdict(Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee"), new("SI-0001"), VerdictStage.FinalAudit,
            VerdictDecision.Reverse, null, "reverse", new("gemini"), "audit", "human-session", time, first.VerdictId, prevHash: first.EntryHash);
        foreach (var v in new[] { first, second })
        {
            var reversal = v.ReversesVerdictId is { } target ? "'" + target + "'" : "NULL";
            Sql($"INSERT INTO verdicts VALUES('{v.VerdictId}','SI-0001','{(v.Stage == VerdictStage.Stage1 ? "stage1" : "final_audit")}','{(v.Decision == VerdictDecision.Accept ? "accept" : "reverse")}',NULL,'{v.Reason}',NULL,'gemini','{v.Model}','{v.SessionRef}','{time:O}',{reversal},'{v.PrevHash}','{v.EntryHash}')");
            Assert.Equal(v.EntryHash, v.ComputeHash());
        }
        var events = Rows("SELECT rowid,* FROM events ORDER BY rowid"); var verdicts = Rows("SELECT rowid,* FROM verdicts ORDER BY rowid"); var meta = Rows("SELECT * FROM meta");
        Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(ConnectionString));
        Assert.Equal(meta, Rows("SELECT * FROM meta")); Assert.Equal("[]", Rows("SELECT name FROM sqlite_master WHERE name='external_sessions'"));
        Sql("DROP TABLE session_attempts"); using var db = new SqliteTicketingDatabase(ConnectionString);
        Assert.Equal(events, Rows("SELECT rowid,* FROM events ORDER BY rowid")); Assert.Equal(verdicts, Rows("SELECT rowid,* FROM verdicts ORDER BY rowid"));
        var chain = new SqliteVerdictLedger(db).GetByTicket(new("SI-0001"));
        Assert.Equal(2, chain.Count); Assert.Equal("", chain[0].PrevHash); Assert.Equal(chain[0].EntryHash, chain[1].PrevHash);
        Assert.All(chain, v => Assert.Equal(v.EntryHash, v.ComputeHash()));
        Assert.Equal(new[] { " raw ID ", "human-session" }, chain.Select(v => v.SessionRef));
        Assert.Throws<SqliteException>(() => Sql("UPDATE sessions SET ended_at='changed'"));
    }
    public void Dispose() => File.Delete(path);
}
