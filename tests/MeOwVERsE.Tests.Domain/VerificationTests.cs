using System.Security.Cryptography;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.KittenKitten.Verification.Domain;
using MeOwVERsE.KittenKitten.Verification.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class VerificationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0204-" + Guid.NewGuid());
    private static readonly ActorId Actor = new("gemini"); // Seeded actor; verification does not imply assignment eligibility.
    public VerificationTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "MewMew", "Reports"));
        File.WriteAllText(Path.Combine(root, "MewMew", "Reports", "report.md"), "report");
        File.WriteAllText(Path.Combine(root, "MewMew", "r.md"), "report");
        File.WriteAllText(Path.Combine(root, "lines.txt"), "alpha\nbeta\n");
    }
    private ServiceProvider Provider(string? connection = null, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddVerificationSqlite(connection ?? "Data Source=:memory:");
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }
    private static TicketId Ticket(ServiceProvider provider, TicketKind kind = TicketKind.Implement, bool start = true)
    {
        var service = provider.GetRequiredService<TicketingService>();
        var ticket = service.RegisterTicket("verification", Actor, kind).Value!;
        if (start)
        {
            Assert.True(service.Transition(ticket.Id, TicketStatus.Ready, Actor).Success);
            Assert.True(service.Transition(ticket.Id, TicketStatus.InProgress, Actor).Success);
        }
        return ticket.Id;
    }
    private Task<Report> Register(ServiceProvider p, TicketId ticket, params Claim[] claims) =>
        p.GetRequiredService<VerificationService>().RegisterReport(ticket, Actor, "Reports/report.md", claims, root);

    [Fact]
    public async Task T_REG03_GhostsAndWrongCountsPersistActualValuesAndDoNotChangeStatus()
    {
        using var p = Provider();
        var id = Ticket(p);
        var report = await Register(p, id, new FileExistsClaim("ghost"), new LineCountClaim("lines.txt", 99));
        var results = p.GetRequiredService<IReportRepository>().GetResults(report.ReportId);
        Assert.All(results, r => Assert.False(r.Matches));
        Assert.False(JsonDocument.Parse(results[0].ActualValue).RootElement.GetProperty("Exists").GetBoolean());
        Assert.Equal(2, JsonDocument.Parse(results[1].ActualValue).RootElement.GetProperty("LineCount").GetInt64());
        Assert.All(results, r => Assert.NotEqual(default, r.VerifiedAt));
        Assert.False(p.GetRequiredService<VerificationService>().IsVerified(report.ReportId));
        Assert.Equal(TicketStatus.InProgress, p.GetRequiredService<ITicketRepository>().Get(id)!.Status);
        var events = p.GetRequiredService<ITicketEventStore>().GetAll().TakeLast(2).ToArray();
        Assert.Equal(new[] { TicketEventKind.ReportRegistered, TicketEventKind.VerificationCompleted }, events.Select(e => e.EventKind));
        Assert.All(events, e => Assert.Equal(report.ReportId, e.ReportId));
    }

    [Theory]
    [InlineData(SetSource.FileLines)]
    [InlineData(SetSource.DirectoryEntries)]
    public async Task T_DOM06_SetComparisonDetectsMissingAndExtra(SetSource source)
    {
        var path = source == SetSource.FileLines ? "lines.txt" : "entries";
        Directory.CreateDirectory(Path.Combine(root, "entries"));
        File.WriteAllText(Path.Combine(root, "entries", "alpha"), "");
        File.WriteAllText(Path.Combine(root, "entries", "beta"), "");
        var result = await new SetEqualsVerifier().Verify(new SetEqualsClaim(path, source, ["alpha", "ghost"]), root);
        Assert.False(result.Matches);
        var actual = JsonDocument.Parse(result.ActualValue).RootElement;
        Assert.Equal("ghost", actual.GetProperty("Missing")[0].GetString());
        Assert.Equal("beta", actual.GetProperty("Extra")[0].GetString());
        Assert.True((await new SetEqualsVerifier().Verify(new SetEqualsClaim(path, source, ["beta", "alpha", "alpha"]), root)).Matches);
    }

    [Fact]
    public async Task AllFiveClaimTypesRoundTripAndPassTogether()
    {
        using var p = Provider(configure: services => services.AddSingleton(new CommandTemplate("echo", "/bin/echo", ["ok"], TimeSpan.FromSeconds(5))));
        var id = Ticket(p);
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, "lines.txt")))).ToLowerInvariant();
        var report = await Register(p, id, new FileExistsClaim("lines.txt"), new LineCountClaim("lines.txt", 2),
            new FileHashClaim("lines.txt", hash), new SetEqualsClaim("lines.txt", SetSource.FileLines, ["beta", "alpha"]), new CommandRerunClaim("echo", 0));
        Assert.True(p.GetRequiredService<VerificationService>().IsVerified(report.ReportId));
        var stored = p.GetRequiredService<IReportRepository>().Get(report.ReportId)!;
        Assert.Equal(ClaimsJson.Serialize(report.Claims), ClaimsJson.Serialize(stored.Claims));
        Assert.Equal(5, stored.Claims.Count);
        Assert.Equal(Actor, stored.SubmittedBy);
        Assert.Equal("Reports/report.md", stored.BodyRef);
        Assert.False(p.GetRequiredService<VerificationService>().IsVerified(Guid.NewGuid()));
    }

    [Theory]
    [InlineData(TicketKind.Implement, false)]
    [InlineData(TicketKind.Design, false)]
    [InlineData(TicketKind.Debug, false)]
    [InlineData(TicketKind.Document, false)]
    [InlineData(TicketKind.Chore, false)]
    [InlineData(TicketKind.Survey, true)]
    [InlineData(TicketKind.Question, true)]
    public async Task EmptyClaimsAllowedOnlyForSurveyAndQuestion(TicketKind kind, bool allowed)
    {
        using var p = Provider();
        var id = Ticket(p, kind);
        if (allowed)
        {
            var report = await Register(p, id);
            Assert.True(p.GetRequiredService<VerificationService>().IsVerified(report.ReportId));
            Assert.Empty(p.GetRequiredService<IReportRepository>().GetResults(report.ReportId));
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(() => Register(p, id));
            Assert.Empty(p.GetRequiredService<IReportRepository>().GetByTicket(id));
            Assert.DoesNotContain(p.GetRequiredService<ITicketEventStore>().GetAll(), e => e.ReportId is not null);
        }
    }

    [Fact]
    public async Task RejectsUnknownAndNotInProgressTickets()
    {
        using var p = Provider();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Register(p, new("KKT-9999"), new FileExistsClaim("lines.txt")));
        var id = Ticket(p, start: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Register(p, id, new FileExistsClaim("lines.txt")));
    }

    [Fact]
    public async Task UnallowedCommandIsRecordedWithoutExecutingClaimText()
    {
        using var p = Provider();
        var id = Ticket(p);
        var report = await Register(p, id, new CommandRerunClaim("/bin/touch " + Path.Combine(root, "injected"), 0));
        var result = Assert.Single(p.GetRequiredService<IReportRepository>().GetResults(report.ReportId));
        Assert.False(result.Matches);
        Assert.Contains("not allowed", result.ActualValue);
        Assert.False(File.Exists(Path.Combine(root, "injected")));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task CommandRecordsExitCodeAndBothStreams(int expected, bool matches)
    {
        var verifier = new CommandRerunVerifier([new("run", "/bin/sh", ["-c", "echo output; echo error >&2; exit 0"], TimeSpan.FromSeconds(5))]);
        var result = await verifier.Verify(new CommandRerunClaim("run", expected), root);
        Assert.Equal(matches, result.Matches);
        Assert.Contains("output", result.ActualValue);
        Assert.Contains("error", result.ActualValue);
        Assert.Equal(0, JsonDocument.Parse(result.ActualValue).RootElement.GetProperty("ExitCode").GetInt32());
    }

    [Fact]
    public async Task CommandNonzeroExitTimeoutAndLaunchFailureAreMismatches()
    {
        var verifier = new CommandRerunVerifier([
            new("nonzero", "/bin/sh", ["-c", "echo failure >&2; exit 7"], TimeSpan.FromSeconds(5)),
            new("timeout", "/bin/sleep", ["10"], TimeSpan.FromMilliseconds(50)),
            new("missing", "/missing/kkt0204", [], TimeSpan.FromSeconds(5))]);
        var result = await verifier.Verify(new CommandRerunClaim("nonzero", 0), root);
        Assert.False(result.Matches);
        Assert.Equal(7, JsonDocument.Parse(result.ActualValue).RootElement.GetProperty("ExitCode").GetInt32());
        var timed = await verifier.Verify(new CommandRerunClaim("timeout", 0), root);
        Assert.False(timed.Matches);
        Assert.True(JsonDocument.Parse(timed.ActualValue).RootElement.GetProperty("TimedOut").GetBoolean());
        Assert.False((await verifier.Verify(new CommandRerunClaim("missing", 0), root)).Matches);
    }

    [Fact]
    public async Task CancellationLeavesNoReportOrEvents()
    {
        using var p = Provider(configure: services => services.AddSingleton(new CommandTemplate("sleep", "/bin/sleep", ["10"], TimeSpan.FromSeconds(20))));
        var id = Ticket(p);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.GetRequiredService<VerificationService>()
            .RegisterReport(id, Actor, "Reports/r.md", [new CommandRerunClaim("sleep", 0)], root, cts.Token));
        Assert.Empty(p.GetRequiredService<IReportRepository>().GetByTicket(id));
        Assert.DoesNotContain(p.GetRequiredService<ITicketEventStore>().GetAll(), e => e.ReportId is not null);
    }

    [Fact]
    public async Task FileMismatchesMissingSourcesAndEmptyFilesHaveEvidence()
    {
        Assert.False((await new FileHashVerifier().Verify(new FileHashClaim("lines.txt", new string('0', 64)), root)).Matches);
        Assert.True((await new FileExistsVerifier().Verify(new FileExistsClaim("absent", false), root)).Matches);
        File.WriteAllText(Path.Combine(root, "empty"), "");
        Assert.True((await new LineCountVerifier().Verify(new LineCountClaim("empty", 0), root)).Matches);
        Assert.False((await new LineCountVerifier().Verify(new LineCountClaim("absent", 0), root)).Matches);
        Assert.False((await new FileHashVerifier().Verify(new FileHashClaim("absent", ""), root)).Matches);
        Assert.False((await new SetEqualsVerifier().Verify(new SetEqualsClaim("absent", SetSource.FileLines, []), root)).Matches);
        Assert.False((await new SetEqualsVerifier().Verify(new SetEqualsClaim("absent", SetSource.DirectoryEntries, []), root)).Matches);
    }

    [Fact]
    public async Task WorkspaceTraversalAndExternalSymlinksAreRejected()
    {
        Assert.False((await new FileExistsVerifier().Verify(new FileExistsClaim("../outside"), root)).Matches);
        Assert.False((await new FileExistsVerifier().Verify(new FileExistsClaim("/etc/hosts"), root)).Matches);
        File.CreateSymbolicLink(Path.Combine(root, "link"), "/etc/hosts");
        Assert.False((await new FileExistsVerifier().Verify(new FileExistsClaim("link"), root)).Matches);
        using var p = Provider();
        var id = Ticket(p);
        await Assert.ThrowsAsync<ArgumentException>(() => p.GetRequiredService<VerificationService>().RegisterReport(id, Actor, "../r.md", [new FileExistsClaim("lines.txt")], root));
    }

    [Fact]
    public async Task SequencesArePerTicketPersistAcrossReopenAndAllocateAcrossProviders()
    {
        var connection = "Data Source=" + Path.Combine(root, "project.db");
        TicketId id;
        Guid reportId;
        using (var p = Provider(connection))
        {
            id = Ticket(p);
            var r = await Register(p, id, new FileExistsClaim("lines.txt"));
            reportId = r.ReportId;
            Assert.Equal(1, r.Seq);
            Assert.Equal(1, (await Register(p, Ticket(p), new FileExistsClaim("lines.txt"))).Seq);
        }
        using var first = Provider(connection);
        using var second = Provider(connection);
        Assert.True(first.GetRequiredService<VerificationService>().IsVerified(reportId));
        var reports = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Task.Run(() => Register(i % 2 == 0 ? first : second, id, new FileExistsClaim("lines.txt")))));
        Assert.Equal(Enumerable.Range(2, 10), reports.Select(r => r.Seq).Order());
        Assert.Equal(11, first.GetRequiredService<IReportRepository>().GetByTicket(id).Count);
    }

    [Fact]
    public async Task EventFailureRollsBackReportResultsAndSequence()
    {
        using var p = Provider();
        var id = Ticket(p);
        var connection = p.GetRequiredService<SqliteTicketingDatabase>();
        // Fault injected through a second event store, after content capture and the report insert.
        var service = new VerificationService(p.GetRequiredService<ITicketRepository>(), p.GetRequiredService<IReportRepository>(),
            new FailingEvents(), p.GetServices<IClaimVerifier>(), p.GetRequiredService<MeOwVERsE.Common.Domain.IClock>(), connection, p.GetRequiredService<TicketingService>(), p.GetRequiredService<DocumentVersionStore>());
        await Assert.ThrowsAsync<IOException>(() => service.RegisterReport(id, Actor, "r.md", [new FileExistsClaim("lines.txt")], root));
        Assert.Empty(p.GetRequiredService<DocumentVersionStore>().Versions("r.md"));
        Assert.Empty(p.GetRequiredService<IReportRepository>().GetByTicket(id));
        Assert.Equal(1, (await Register(p, id, new FileExistsClaim("lines.txt"))).Seq);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V3UpgradePreservesDataAndFailedV4RollsBackThenRetries(bool injectFailure)
    {
        var connection = "Data Source=" + Path.Combine(root, "upgrade.db");
        using (var p = Provider(connection)) { _ = Ticket(p); }
        using var raw = new SqliteConnection(connection);
        raw.Open();
        void Execute(string sql) { using var c = raw.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
        string Scalar(string sql) { using var c = raw.CreateCommand(); c.CommandText = sql; return Convert.ToString(c.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!; }
        // Strip v4/v5/v6 artifacts to reproduce the immediate predecessor schema with live data.
        Execute(LegacySessionSchema.RestoreV16 + "DROP TABLE artifact_versions; DELETE FROM meta WHERE key='migration:0016'; DROP TABLE archive_snapshots; DROP TABLE archive_entries; DROP TABLE archive_blobs; DELETE FROM meta WHERE key='migration:0015'; DROP TABLE active_prompt_templates; DROP TABLE prompt_templates; DROP TABLE branch_strategy; DROP TABLE dev_milestones; DELETE FROM meta WHERE key IN ('migration:0013','migration:0014'); DROP TABLE vcs_authorizations; DROP TABLE vcs_links; DELETE FROM meta WHERE key='migration:0012'; DROP TRIGGER manual_operation_note_after_event; DROP TABLE manual_operation_notes; DELETE FROM meta WHERE key='migration:0011'; DROP TABLE generated_prompts; DROP TABLE instruction_proposals; DROP TABLE memory_items; DELETE FROM meta WHERE key='migration:0010'; DROP INDEX tickets_milestone; ALTER TABLE tickets DROP COLUMN milestone_id; DELETE FROM meta WHERE key IN ('migration:0007','migration:0008','migration:0009'); DROP TABLE archives; DELETE FROM meta WHERE key='migration:0006'; DROP TABLE verdicts; DELETE FROM meta WHERE key='migration:0005'; DROP TABLE verifications; DROP TABLE reports; DELETE FROM meta WHERE key='migration:0004'; DROP TABLE IF EXISTS execution_intent_events; DROP TABLE IF EXISTS execution_intents; DELETE FROM meta WHERE key='migration:0019'; UPDATE meta SET value='3' WHERE key='schema_version'");
        var ticket = Scalar("SELECT ticket_id || ':' || status || ':' || title FROM tickets");
        var events = Scalar("SELECT group_concat(payload_json) FROM events");
        var metadata = Scalar("SELECT group_concat(key || '=' || value) FROM meta");
        if (injectFailure)
        {
            Execute("CREATE TABLE verifications(existing TEXT)");
            Assert.Throws<SqliteException>(() => new SqliteTicketingDatabase(connection));
            Assert.Equal("0", Scalar("SELECT count(*) FROM sqlite_master WHERE name='reports'"));
            Assert.Equal(metadata, Scalar("SELECT group_concat(key || '=' || value) FROM meta"));
            Execute("DROP TABLE verifications");
        }
        using (var db = new SqliteTicketingDatabase(connection)) { }
        Assert.Equal("21", Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.EndsWith("Z", Scalar("SELECT value FROM meta WHERE key='migration:0004'"));
        Assert.Equal(ticket, Scalar("SELECT ticket_id || ':' || status || ':' || title FROM tickets"));
        Assert.Equal(events, Scalar("SELECT group_concat(payload_json) FROM events"));
        Assert.Equal("2", Scalar("SELECT count(*) FROM pragma_foreign_key_list('reports')"));
        Assert.Equal("1", Scalar("SELECT count(*) FROM pragma_foreign_key_list('verifications')"));
    }

    [Fact]
    public async Task ForeignKeyFailureLeavesNoReportAndDoesNotConsumeSequence()
    {
        using var p = Provider();
        var id = Ticket(p);
        await Assert.ThrowsAsync<SqliteException>(() => p.GetRequiredService<VerificationService>()
            .RegisterReport(id, new("unknown-actor"), "r.md", [new FileExistsClaim("lines.txt")], root));
        Assert.Empty(p.GetRequiredService<IReportRepository>().GetByTicket(id));
        Assert.Equal(1, (await Register(p, id, new FileExistsClaim("lines.txt"))).Seq);
    }

    [Fact]
    public async Task RechecksTicketStatusAfterVerificationBeforeSaving()
    {
        using var p = Provider();
        var id = Ticket(p);
        var service = new VerificationService(p.GetRequiredService<ITicketRepository>(), p.GetRequiredService<IReportRepository>(),
            p.GetRequiredService<ITicketEventStore>(), [new StatusChangingVerifier(p.GetRequiredService<TicketingService>(), id)],
            p.GetRequiredService<MeOwVERsE.Common.Domain.IClock>(), p.GetRequiredService<SqliteTicketingDatabase>(), p.GetRequiredService<TicketingService>(), p.GetRequiredService<DocumentVersionStore>());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RegisterReport(id, Actor, "r.md", [new FileExistsClaim("lines.txt")], root));
        Assert.Empty(p.GetRequiredService<IReportRepository>().GetByTicket(id));
    }
    private sealed class StatusChangingVerifier(TicketingService tickets, TicketId id) : IClaimVerifier
    {
        public ClaimKind Kind => ClaimKind.FileExists;
        public Task<ClaimMeasurement> Verify(Claim claim, string workspaceRoot, CancellationToken cancellationToken = default)
        {
            Assert.True(tickets.Transition(id, TicketStatus.Failed, Actor, "Concurrent failure").Success);
            return Task.FromResult(ClaimMeasurement.From(true, new { Exists = true }));
        }
    }

    [Fact]
    public void ClaimsJsonRejectsUnknownKindsAndFreezesSetCollections()
    {
        Assert.Throws<JsonException>(() => ClaimsJson.Deserialize("[{\"kind\":\"arbitrary_command\"}]"));
        Assert.Throws<ArgumentException>(() => ClaimsJson.Deserialize("[null]"));
        var claim = Assert.IsType<SetEqualsClaim>(ClaimsJson.Deserialize(ClaimsJson.Serialize([new SetEqualsClaim("lines.txt", SetSource.FileLines, ["alpha"])]))[0]);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)claim.Expected)[0] = "mutated");
    }

    private sealed class FailingEvents : ITicketEventStore
    {
        public void Append(TicketEvent ticketEvent) => throw new IOException("Injected event failure.");
        public IReadOnlyList<TicketEvent> GetAll() => [];
    }
    public void Dispose() => Directory.Delete(root, true);
}
