using MeOwVERsE.KittenKitten.Core.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

/// <summary>
/// PROC-1: schema v25 adds the worker PID column to session_attempts. The trust anchor signs
/// only the evidence tables, so a v25 datastore must still issue and verify a generation.
/// </summary>
public sealed class TrustAnchorV25Tests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "anchor-v25-" + Guid.NewGuid().ToString("N"));
    private string Connection => "Data Source=" + Path.Combine(root, "db");
    private TrustAnchorStore Store => new(Connection, root);

    public TrustAnchorV25Tests()
    {
        Directory.CreateDirectory(root);
        using var db = new SqliteTicketingDatabase(Connection);
        Sql("INSERT INTO actors(actor_id,actor_kind,state,created_at,updated_at) VALUES('operator','human','active','now','now')");
    }

    private void Sql(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
    }
    private string Scalar(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = sql;
        return (string?)cmd.ExecuteScalar() ?? "";
    }

    [Fact(DisplayName = "T-PROC1-05: a v25 datastore issues and verifies a trust anchor generation")]
    public void AV25DatastoreIssuesAndVerifiesAGeneration()
    {
        // The datastore is at the schema version the anchor gates now accept.
        Assert.Equal("27", Scalar("SELECT value FROM meta WHERE key='schema_version'"));

        Store.Initialize("operator");
        Sql("INSERT INTO events VALUES('event-0001','now','operator',NULL,'ProjectStarted','{}',0,0)");
        var generation = Store.Checkpoint("operator");

        // The generation is issued under the current schema version and its chain verifies.
        Assert.Equal(27L, generation.SchemaVersion);
        Assert.Equal(1L, generation.Seq);
        Assert.NotEmpty(generation.AnchorDigest);
        Assert.Empty(Store.Inspect());
        Assert.DoesNotContain(Store.Inspect(), f => f.Code is "anchor-invalid" or "anchor-prefix-mismatch");

        // A second generation extends the chain and still verifies.
        var second = Store.Checkpoint("operator");
        Assert.Equal(2L, second.Seq);
        Assert.Equal(generation.AnchorDigest, second.PrevAnchorDigest);
        Assert.Empty(Store.Inspect());
    }

    [Fact(DisplayName = "T-PROC1-05: the worker PID column does not disturb the anchored evidence")]
    public void TheWorkerPidColumnDoesNotDisturbTheAnchoredEvidence()
    {
        Store.Initialize("operator");
        Sql("INSERT INTO events VALUES('event-0001','now','operator',NULL,'ProjectStarted','{}',0,0)");
        var before = Store.Checkpoint("operator");

        // session_attempts is not anchored evidence, so a recorded attempt with a worker PID
        // neither breaks the chain nor is reported as an uncovered addition.
        Sql("""
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','ticket','implement','ready','now','now');
            INSERT INTO external_sessions(external_session_pk,external_session_id,ticket_id,owner_actor_id,cli_kind,first_observed_at,recorded_at)
                VALUES('body-0001','external-0001','KKT-0001','operator','fake','now','now');
            INSERT INTO session_attempts(attempt_id,external_session_pk,attempt_no,ticket_id,worker_actor_id,cli_kind,model,
                started_at,capture_provenance,operation,outcome,recorded_order,worker_pid)
                VALUES('attempt-0001','body-0001',1,'KKT-0001','operator','fake','fake-model','now','test','spawn','unknown',1,4242);
            """);
        var after = Store.Checkpoint("operator");
        Assert.Equal(before.AnchorDigest, after.PrevAnchorDigest);
        Assert.Empty(Store.Inspect());
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
}
