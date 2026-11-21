using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class JudgmentTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), "kkt0205-" + Guid.NewGuid() + ".db");
    private static readonly ActorId Judge = new("gemini");
    private static readonly DateTimeOffset Now = new(2026, 11, 11, 0, 0, 0, TimeSpan.Zero);
    private string Connection => "Data Source=" + path + ";Pooling=False";
    private ServiceProvider Provider() => new ServiceCollection().AddJudgmentSqlite(Connection).BuildServiceProvider();
    private static TicketId Ticket(ServiceProvider p) => p.GetRequiredService<TicketingService>().RegisterTicket("judgment", Judge).Value!.Id;
    private static Verdict Create(TicketId id, VerdictDecision decision = VerdictDecision.Accept,
        string? code = null, Guid? reverses = null, VerdictStage stage = VerdictStage.Stage1) =>
        new(Guid.NewGuid(), id, stage, decision, code, "Correct boundary check at specified location", Judge,
            "model", "Sessions/judge.md", Now, reverses, decision == VerdictDecision.Reject ? "src/test.cs:12" : null);
    private static RecordedVerdict Record(ServiceProvider p, Verdict v) => p.GetRequiredService<JudgmentService>().RecordVerdict(v);
    private void Execute(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private string Scalar(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("model")]
    [InlineData("session")]
    [InlineData("time")]
    [InlineData("reason")]
    [InlineData("id")]
    [InlineData("ticket")]
    [InlineData("stage")]
    [InlineData("decision")]
    public void T_REG04_MissingSignatureOrInvalidIdentityCannotBeCreatedOrRegistered(string missing)
    {
        using var p = Provider(); var id = Ticket(p);
        Assert.ThrowsAny<ArgumentException>(() => Record(p, new Verdict(missing == "id" ? Guid.Empty : Guid.NewGuid(),
            missing == "ticket" ? default : id, missing == "stage" ? (VerdictStage)99 : VerdictStage.Stage1,
            missing == "decision" ? (VerdictDecision)99 : VerdictDecision.Accept, null,
            missing == "reason" ? " " : "reason", missing == "actor" ? default : Judge,
            missing == "model" ? " " : "model", missing == "session" ? " " : "session", missing == "time" ? default : Now)));
        Assert.Empty(p.GetRequiredService<IVerdictLedger>().GetAll());
    }

    [Fact]
    public void T_REG04_ReversalRequiresExistingTargetAndReasonAndPreservesOriginal()
    {
        using var p = Provider(); var id = Ticket(p);
        var first = Record(p, Create(id)).Verdict;
        Assert.Throws<ArgumentException>(() => Create(id, VerdictDecision.Reverse));
        Assert.Throws<ArgumentException>(() => new Verdict(Guid.NewGuid(), id, VerdictStage.Stage1,
            VerdictDecision.Reverse, null, " ", Judge, "model", "session", Now, first.VerdictId));
        Assert.Throws<InvalidOperationException>(() => Record(p, Create(id, VerdictDecision.Reverse, reverses: Guid.NewGuid())));
        Assert.Throws<InvalidOperationException>(() => Record(p, Create(Ticket(p), reverses: first.VerdictId)));
        var reversed = Record(p, Create(id, VerdictDecision.Reverse, reverses: first.VerdictId)).Verdict;
        var acceptedReversal = Record(p, Create(id, reverses: reversed.VerdictId)).Verdict;
        Assert.Equal(first.EntryHash, reversed.PrevHash);
        Assert.Equal(reversed.EntryHash, acceptedReversal.PrevHash);
        Assert.Equal(first.EntryHash, p.GetRequiredService<IVerdictLedger>().Get(first.VerdictId)!.EntryHash);
        Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain().IsValid);
        Assert.Equal(2, p.GetRequiredService<ITicketEventStore>().GetAll().Count(e => e.EventKind == TicketEventKind.VerdictReversed));
    }

    [Theory]
    [InlineData(null, "src/a:1")]
    [InlineData(" ", "src/a:1")]
    [InlineData("BUG", null)]
    [InlineData("BUG", " ")]
    public void T_REG08_RejectRequiresReasonCodeAndSpecificLocation(string? code, string? location)
    {
        using var p = Provider(); var id = Ticket(p);
        Assert.ThrowsAny<ArgumentException>(() => Record(p, new Verdict(Guid.NewGuid(), id, VerdictStage.Stage1,
            VerdictDecision.Reject, code, "reason", Judge, "model", "session", Now, reasonLocation: location)));
        Assert.Empty(p.GetRequiredService<IVerdictLedger>().GetAll());
    }

    [Fact]
    public void T_REG08_SecondConsecutiveReasonWarnsAndMetadataAndEventsSurviveRestart()
    {
        TicketId id; Guid verdictId;
        using (var p = Provider())
        {
            id = Ticket(p);
            Assert.False(Record(p, Create(id, VerdictDecision.Reject, "BUG")).EscalationWarning);
            // A different ticket does not break this ticket's streak.
            Record(p, Create(Ticket(p), VerdictDecision.Reject, "OTHER"));
            var result = Record(p, Create(id, VerdictDecision.Reject, "BUG", stage: VerdictStage.FinalAudit));
            verdictId = result.Verdict.VerdictId;
            Assert.True(result.EscalationWarning); Assert.Equal(2, result.RejectCount);
            Assert.Equal(TicketStatus.New, p.GetRequiredService<ITicketRepository>().Get(id)!.Status);
        }
        using (var p = Provider())
        {
            Assert.Equal("2:BUG", Scalar($"SELECT reject_count || ':' || last_reject_reason_code FROM tickets WHERE ticket_id='{id}'"));
            var warning = Assert.Single(p.GetRequiredService<ITicketEventStore>().GetAll(), e => e.EventKind == TicketEventKind.VerdictEscalationWarning);
            Assert.True(warning.EscalationWarning); Assert.Equal(verdictId, warning.VerdictId);
            Assert.Equal(2, warning.RejectCount); Assert.Equal("BUG", warning.ReasonCode);
            Assert.Equal(VerdictStage.FinalAudit, p.GetRequiredService<IVerdictLedger>().Get(verdictId)!.Stage);
            Assert.True(Record(p, Create(id, VerdictDecision.Reject, "BUG")).EscalationWarning);
            Assert.Equal(1, Record(p, Create(id, VerdictDecision.Reject, "OTHER")).RejectCount);
            Record(p, Create(id));
            Assert.Equal("0", Scalar($"SELECT reject_count FROM tickets WHERE ticket_id='{id}'"));
            Assert.Equal("1", Scalar($"SELECT last_reject_reason_code IS NULL FROM tickets WHERE ticket_id='{id}'"));
            Assert.False(Record(p, Create(id, VerdictDecision.Reject, "OTHER")).EscalationWarning);
            Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain(id).IsValid);
        }
    }

    [Theory]
    [InlineData("reason='tampered'")]
    [InlineData("model='tampered'")]
    [InlineData("session_ref='tampered'")]
    [InlineData("stage='final_audit'")]
    [InlineData("reason_code='tampered'")]
    [InlineData("reason_location='tampered'")]
    [InlineData("prev_hash='broken'")]
    [InlineData("entry_hash='broken'")]
    [InlineData("decided_at='invalid'")]
    [InlineData("reason=''")]
    public void T_DOM07_DirectDatabaseTamperingIsDetected(string mutation)
    {
        using var p = Provider(); var id = Ticket(p);
        Record(p, Create(id)); var middle = Record(p, Create(id)).Verdict; Record(p, Create(id));
        Execute($"UPDATE verdicts SET {mutation} WHERE verdict_id='{middle.VerdictId:D}'");
        Assert.False(p.GetRequiredService<JudgmentService>().VerifyChain(id).IsValid);
        Assert.False(p.GetRequiredService<JudgmentService>().VerifyChain().IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void MissingHeadOrMiddleIsDetected(int index)
    {
        using var p = Provider(); var id = Ticket(p);
        var entries = Enumerable.Range(0, 3).Select(_ => Record(p, Create(id)).Verdict).ToArray();
        Execute($"DELETE FROM verdicts WHERE verdict_id='{entries[index].VerdictId:D}'");
        Assert.False(p.GetRequiredService<JudgmentService>().VerifyChain(id).IsValid);
    }

    [Fact]
    public async Task ConcurrentAppendsAcrossConnectionsNeverForkAndCountAtomically()
    {
        using var first = Provider(); var id = Ticket(first);
        using var second = Provider(); _ = second.GetRequiredService<IVerdictLedger>();
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() =>
            Record(i % 2 == 0 ? first : second, Create(id, VerdictDecision.Reject, "BUG")))));
        Assert.Equal(Enumerable.Range(1, 16), results.Select(r => r.RejectCount).Order());
        Assert.Equal(15, results.Count(r => r.EscalationWarning));
        var ledger = first.GetRequiredService<IVerdictLedger>();
        Assert.Equal(16, ledger.GetByTicket(id).Count);
        Assert.Equal(16, results.Select(r => r.Verdict.EntryHash).Distinct().Count());
        Assert.Equal(ledger.GetByTicket(id)[^1].EntryHash, ledger.GetLatestHash(id));
        Assert.True(first.GetRequiredService<JudgmentService>().VerifyChain().IsValid);
    }

    [Fact]
    public void EventFailureRollsBackVerdictCountersAndHash()
    {
        using var p = Provider(); var id = Ticket(p);
        Record(p, Create(id, VerdictDecision.Reject, "BUG"));
        var ledger = p.GetRequiredService<IVerdictLedger>(); var hash = ledger.GetLatestHash(id);
        // Fail specifically on the warning, after the ordinary verdict event was inserted.
        Execute("CREATE TRIGGER fail_warning BEFORE INSERT ON events WHEN NEW.event_kind='verdict_escalation_warning' BEGIN SELECT RAISE(ABORT,'injected'); END");
        Assert.Throws<SqliteException>(() => Record(p, Create(id, VerdictDecision.Reject, "BUG")));
        Assert.Single(ledger.GetAll()); Assert.Equal(hash, ledger.GetLatestHash(id));
        Assert.Equal("1", Scalar("SELECT reject_count FROM tickets"));
        Assert.Single(p.GetRequiredService<ITicketEventStore>().GetAll(), e => e.VerdictId is not null);
        Execute("DROP TRIGGER fail_warning");
        Assert.Equal(2, Record(p, Create(id, VerdictDecision.Reject, "BUG")).RejectCount);
    }

    [Fact]
    public void ForeignKeysDuplicateIdsAndDirectReversalValidationDoNotLeavePartialWrites()
    {
        using var p = Provider(); var id = Ticket(p); var ledger = p.GetRequiredService<IVerdictLedger>();
        var verdict = Create(id);
        Record(p, verdict);
        Assert.Throws<SqliteException>(() => Record(p, verdict));
        Assert.Throws<InvalidOperationException>(() => Record(p, Create(new("KKT-9999"))));
        Assert.Throws<InvalidOperationException>(() => ledger.Append(Create(id, VerdictDecision.Reverse, reverses: Guid.NewGuid())));
        Assert.Throws<SqliteException>(() => ledger.Append(new Verdict(Guid.NewGuid(), id, VerdictStage.Stage1,
            VerdictDecision.Accept, null, "reason", new("missing"), "model", "session", Now)));
        Assert.Single(ledger.GetAll());
        Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain().IsValid);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V4UpgradePreservesDataAndMigrationFailureRollsBackAndRetries(bool fail)
    {
        using (var p = Provider()) { _ = Ticket(p); }
        Execute(LegacySessionSchema.RestoreV16 + "DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE active_prompt_templates; DROP TABLE prompt_templates; DROP TABLE branch_strategy; DROP TABLE dev_milestones; DELETE FROM meta WHERE key IN ('migration:0013','migration:0014'); DROP TABLE vcs_authorizations; DROP TABLE vcs_links; DELETE FROM meta WHERE key='migration:0012'; DROP TRIGGER manual_operation_note_after_event; DROP TABLE manual_operation_notes; DELETE FROM meta WHERE key='migration:0011'; DROP TABLE generated_prompts; DROP TABLE instruction_proposals; DROP TABLE memory_items; DELETE FROM meta WHERE key='migration:0010'; DROP INDEX tickets_milestone; ALTER TABLE tickets DROP COLUMN milestone_id; DELETE FROM meta WHERE key IN ('migration:0007','migration:0008','migration:0009'); DROP TABLE archives; DELETE FROM meta WHERE key='migration:0006'; DROP TABLE verdicts; DELETE FROM meta WHERE key='migration:0005'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='4' WHERE key='schema_version'");
        var tickets = Scalar("SELECT ticket_id || ':' || title || ':' || status FROM tickets");
        var events = Scalar("SELECT group_concat(payload_json) FROM events");
        var metadata = Scalar("SELECT group_concat(key || '=' || value) FROM meta");
        if (fail)
        {
            Execute("CREATE INDEX verdicts_entry_hash ON tickets(title)");
            Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(Connection));
            Assert.Equal("0", Scalar("SELECT count(*) FROM sqlite_master WHERE name='verdicts'"));
            Assert.Equal(metadata, Scalar("SELECT group_concat(key || '=' || value) FROM meta"));
            Execute("DROP INDEX verdicts_entry_hash");
        }
        using (var p = Provider())
        {
            _ = p.GetRequiredService<IVerdictLedger>().GetAll();
            Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain().IsValid);
        }
        Assert.Equal("21", Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal(tickets, Scalar("SELECT ticket_id || ':' || title || ':' || status FROM tickets"));
        Assert.Equal(events, Scalar("SELECT group_concat(payload_json) FROM events"));
        Assert.Equal("3", Scalar("SELECT count(*) FROM pragma_foreign_key_list('verdicts')"));
        Assert.Equal("1", Scalar("SELECT count(*) FROM pragma_index_list('verdicts') WHERE name='verdicts_entry_hash' AND [unique]=1"));
    }

    [Fact]
    public void V7UpgradePreservesReversalChainAndAddsFailDecision()
    {
        TicketId id;
        string[] hashes;
        using (var p = Provider())
        {
            id = Ticket(p);
            var original = Record(p, Create(id)).Verdict;
            Record(p, Create(id, VerdictDecision.Reverse, reverses: original.VerdictId));
            hashes = p.GetRequiredService<IVerdictLedger>().GetByTicket(id).Select(v => v.EntryHash).ToArray();
        }
        // Rebuild the actual v7 CHECK constraint, preserving populated self-references.
        Execute(LegacySessionSchema.RestoreV16 + """
            PRAGMA foreign_keys=OFF;
            BEGIN;
            ALTER TABLE verdicts RENAME TO verdicts_source;
            CREATE TABLE verdicts (
                verdict_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
                stage TEXT NOT NULL CHECK(stage IN ('stage1','final_audit')),
                decision TEXT NOT NULL CHECK(decision IN ('accept','reject','reverse')),
                reason_code TEXT, reason TEXT NOT NULL, reason_location TEXT,
                judge_actor_id TEXT NOT NULL REFERENCES actors(actor_id), model TEXT NOT NULL,
                session_ref TEXT NOT NULL, decided_at TEXT NOT NULL,
                reverses_verdict_id TEXT REFERENCES verdicts(verdict_id), prev_hash TEXT NOT NULL, entry_hash TEXT NOT NULL);
            INSERT INTO verdicts SELECT * FROM verdicts_source ORDER BY rowid;
            DROP TABLE verdicts_source;
            CREATE UNIQUE INDEX verdicts_entry_hash ON verdicts(entry_hash);
            CREATE INDEX verdicts_ticket_id ON verdicts(ticket_id);
            DELETE FROM meta WHERE key IN ('migration:0008','migration:0009');
            DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE active_prompt_templates; DROP TABLE prompt_templates; DROP TABLE branch_strategy; DROP TABLE dev_milestones; DELETE FROM meta WHERE key IN ('migration:0013','migration:0014'); DROP TABLE vcs_authorizations; DROP TABLE vcs_links; DELETE FROM meta WHERE key='migration:0012'; DROP TRIGGER manual_operation_note_after_event; DROP TABLE manual_operation_notes; DELETE FROM meta WHERE key='migration:0011'; DROP TABLE generated_prompts; DROP TABLE instruction_proposals; DROP TABLE memory_items; DELETE FROM meta WHERE key='migration:0010'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='7' WHERE key='schema_version';
            COMMIT;
            """);
        using var upgraded = Provider();
        var ledger = upgraded.GetRequiredService<IVerdictLedger>();
        Assert.Equal(hashes, ledger.GetByTicket(id).Select(v => v.EntryHash));
        Record(upgraded, Create(id, VerdictDecision.Fail));
        Assert.True(upgraded.GetRequiredService<JudgmentService>().VerifyChain(id).IsValid);
        Assert.Equal("21", Scalar("SELECT value FROM meta WHERE key='schema_version'"));
    }

    [Fact]
    public void CanonicalHashPreservesExactStringsAndNormalizesTimezoneAndDoesNotUseCallerHash()
    {
        var id = new TicketId("KKT-0001"); var guid = Guid.NewGuid();
        Verdict V(DateTimeOffset at, string reason, string previous = "") => new(guid, id, VerdictStage.Stage1,
            VerdictDecision.Accept, null, reason, Judge, "model", "session", at, prevHash: previous);
        Assert.Equal(V(Now, "reason").EntryHash, V(Now.ToOffset(TimeSpan.FromHours(9)), "reason").EntryHash);
        Assert.NotEqual(V(Now, "reason").EntryHash, V(Now, "reason ").EntryHash);
        Assert.NotEqual(V(Now, "a\nb").EntryHash, V(Now, "a\\nb").EntryHash);
        Assert.NotEqual(V(Now, "reason").EntryHash, V(Now, "reason", "previous").EntryHash);
        using var p = Provider(); var ticket = Ticket(p);
        var saved = Record(p, new Verdict(guid, ticket, VerdictStage.FinalAudit, VerdictDecision.Accept,
            null, "reason", Judge, "model", "session", Now, prevHash: "caller supplied"));
        Assert.Equal("", saved.Verdict.PrevHash);
        Assert.Equal(TicketStatus.New, p.GetRequiredService<ITicketRepository>().Get(ticket)!.Status);
    }

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(path + suffix);
    }
}
