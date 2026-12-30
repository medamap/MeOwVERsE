using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Vcs.Application;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using MeOwVERsE.KittenKitten.Vcs.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

/// <summary>
/// ISSUE-BRIDGE-3: the bridge that reads the host side back. The state of the pull／merge request
/// decides the bridge state, the two staging files are written, and the kk ticket's state is never
/// touched.
/// </summary>
public sealed class IssueSyncTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "issue-sync-3-" + Guid.NewGuid().ToString("N"));
    private string Staging => Path.Combine(directory, "MewMew", "Staging");
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public IssueSyncTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        foreach (var database in opened) database.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, true);
    }

    private readonly List<SqliteTicketingDatabase> opened = [];

    private void Sql(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }

    /// <summary>A reader that returns a canned report or fails.</summary>
    private sealed class StubReader(IssueStateReport? report = null, Exception? failure = null) : IIssueStateReader
    {
        public List<IssueStateRequest> Requests { get; } = [];
        public Task<IssueStateReport> ReadAsync(IssueStateRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (failure is not null) throw failure;
            return Task.FromResult(report ?? new(IssueState.Open, "https://example.invalid/issues/1"));
        }
    }

    /// <summary>A ticket with a bridge reference, a store and a sync service over them.</summary>
    private (IssueSyncService Sync, SqliteExternalRefStore Store, TicketId Ticket) Sync(StubReader reader,
        string ticketId = "KKT-0001", bool bridged = true)
    {
        var database = new SqliteTicketingDatabase(Connection);
        Sql($"""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-24T00:00:00.0000000','2026-12-24T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,instruction_ref,created_at,updated_at)
                VALUES('{ticketId}','Bridge target','implement','ready','instruction.md','2026-12-24T00:00:00.0000000','2026-12-24T00:00:00.0000000');
            """);
        var store = new SqliteExternalRefStore(database);
        var tickets = new SqliteTicketRepository(database);
        if (bridged)
            store.Register(new(Guid.NewGuid(), new(ticketId), VcsHost.Github, "medamap/ohm-kitten", 17,
                "https://example.invalid/medamap/ohm-kitten/issues/17", ExternalRefRole.BridgeIssue,
                new("boss"), DateTimeOffset.UtcNow));
        var service = new IssueSyncService(tickets, store, reader, new FixedClock())
        { StagingRoot = Staging, WorkingDirectory = directory };
        opened.Add(database);
        return (service, store, new(ticketId));
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-12-24T00:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>The snapshot the sync wrote.</summary>
    private JsonElement Snapshot(string ticketId = "KKT-0001")
    {
        var path = Path.Combine(Staging, ticketId, "issue-sync.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    /// <summary>The lines of the log the sync appended.</summary>
    private string[] LogLines(string ticketId = "KKT-0001")
    {
        var path = Path.Combine(Staging, ticketId, "issue-sync-log.jsonl");
        return File.Exists(path)
            ? File.ReadAllLines(path).Where(line => line.Length > 0).ToArray()
            : [];
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/1: an open Issue without a pull request is published")]
    public void AnOpenIssueWithoutAPullRequestIsPublished()
    {
        Assert.Equal(IssueBridgeState.Published,
            IssueBridgeStateRule.Decide(new(IssueState.Open, "https://example.invalid/issues/1", [])));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/2: an open pull request is in-review")]
    public void AnOpenPullRequestIsInReview()
    {
        Assert.Equal(IssueBridgeState.InReview,
            IssueBridgeStateRule.Decide(new(IssueState.Open, null,
                [new(2, "https://example.invalid/pull/2", PullRequestState.Open)])));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/3: a draft pull request is working")]
    public void ADraftPullRequestIsWorking()
    {
        Assert.Equal(IssueBridgeState.Working,
            IssueBridgeStateRule.Decide(new(IssueState.Open, null,
                [new(2, "https://example.invalid/pull/2", PullRequestState.Draft)])));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/4: a merged pull request is delivered")]
    public void AMergedPullRequestIsDelivered()
    {
        Assert.Equal(IssueBridgeState.Delivered,
            IssueBridgeStateRule.Decide(new(IssueState.Open, null,
                [new(2, "https://example.invalid/pull/2", PullRequestState.Merged)])));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/5: a closed pull request is returned")]
    public void AClosedPullRequestIsReturned()
    {
        Assert.Equal(IssueBridgeState.Returned,
            IssueBridgeStateRule.Decide(new(IssueState.Open, null,
                [new(2, "https://example.invalid/pull/2", PullRequestState.Closed)])));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/6: a closed Issue is detached")]
    public void AClosedIssueIsDetached()
    {
        Assert.Equal(IssueBridgeState.Detached,
            IssueBridgeStateRule.Decide(new(IssueState.Closed, null, [])));
        // A closed Issue detaches the bridge even when a pull request was left open.
        Assert.Equal(IssueBridgeState.Detached,
            IssueBridgeStateRule.Decide(new(IssueState.Closed, null,
                [new(2, "https://example.invalid/pull/2", PullRequestState.Open)])));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/6b: a merged pull request delivers before the Issue state is looked at")]
    public void AMergedPullRequestDeliversBeforeTheIssueStateIsLookedAt()
    {
        // The work reached the host: the bridge has delivered, even though the Issue was closed
        // afterwards.
        Assert.Equal(IssueBridgeState.Delivered,
            IssueBridgeStateRule.Decide(new(IssueState.Closed, null,
                [new(2, "https://example.invalid/pull/2", PullRequestState.Merged)])));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/7: the strongest pull request of the list decides")]
    public void TheStrongestPullRequestDecides()
    {
        // A merged pull request wins over a draft one.
        Assert.Equal(IssueBridgeState.Delivered,
            IssueBridgeStateRule.Decide(new(IssueState.Open, null,
                [new(3, "https://example.invalid/pull/3", PullRequestState.Draft),
                 new(2, "https://example.invalid/pull/2", PullRequestState.Merged)])));
        // A closed pull request wins over a draft one.
        Assert.Equal(IssueBridgeState.Returned,
            IssueBridgeStateRule.Decide(new(IssueState.Open, null,
                [new(3, "https://example.invalid/pull/3", PullRequestState.Draft),
                 new(2, "https://example.invalid/pull/2", PullRequestState.Closed)])));
        // A draft pull request wins over an open one: the work is still under way.
        Assert.Equal(IssueBridgeState.Working,
            IssueBridgeStateRule.Decide(new(IssueState.Open, null,
                [new(3, "https://example.invalid/pull/3", PullRequestState.Draft),
                 new(2, "https://example.invalid/pull/2", PullRequestState.Open)])));
        // An open pull request is the weakest one: it waits for its review.
        Assert.Equal(IssueBridgeState.InReview,
            IssueBridgeStateRule.Decide(new(IssueState.Open, null,
                [new(3, "https://example.invalid/pull/3", PullRequestState.Open)])));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/8: the state tokens round-trip")]
    public void TheStateTokensRoundTrip()
    {
        foreach (var state in Enum.GetValues<IssueBridgeState>())
            Assert.Equal(state, IssueBridgeStateTokens.Parse(IssueBridgeStateTokens.Token(state)));
        Assert.Equal("in-review", IssueBridgeStateTokens.Token(IssueBridgeState.InReview));
        Assert.Throws<InvalidDataException>(() => IssueBridgeStateTokens.Parse("unknown"));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/9: the sync writes the snapshot and one log line")]
    public async Task TheSyncWritesTheSnapshotAndOneLogLine()
    {
        var reader = new StubReader(new(IssueState.Open, "https://example.invalid/issues/17",
            [new(2, "https://example.invalid/pull/2", PullRequestState.Merged, "Fixes the issue")]));
        var (sync, _, ticket) = Sync(reader);

        var outcome = await sync.SyncAsync(ticket);

        Assert.True(outcome.Ok);
        Assert.Equal(IssueBridgeState.Delivered, outcome.BridgeState);
        var snapshot = Snapshot();
        Assert.Equal("KKT-0001", snapshot.GetProperty("ticket_id").GetString());
        Assert.Equal("delivered", snapshot.GetProperty("bridge_state").GetString());
        Assert.Equal("github", snapshot.GetProperty("service").GetString());
        Assert.Equal("medamap/ohm-kitten", snapshot.GetProperty("repository").GetString());
        Assert.Equal(17, snapshot.GetProperty("issue_number").GetInt32());
        Assert.Equal("open", snapshot.GetProperty("issue_state").GetString());
        Assert.Equal("https://example.invalid/issues/17", snapshot.GetProperty("issue_url").GetString());
        var review = Assert.Single(snapshot.GetProperty("pull_requests").EnumerateArray());
        Assert.Equal(2, review.GetProperty("number").GetInt32());
        Assert.Equal("merged", review.GetProperty("state").GetString());
        Assert.Equal("Fixes the issue", review.GetProperty("title").GetString());
        // The log holds exactly one line.
        Assert.Single(LogLines());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/10: the sync asks the host about the bridge reference")]
    public async Task TheSyncAsksTheHostAboutTheBridgeReference()
    {
        var reader = new StubReader();
        var (sync, _, ticket) = Sync(reader);

        await sync.SyncAsync(ticket);

        var request = Assert.Single(reader.Requests);
        Assert.Equal(VcsHost.Github, request.Host);
        Assert.Equal("medamap/ohm-kitten", request.Repository);
        Assert.Equal(17, request.Number);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/11: a ticket without a bridge reference is unpublished")]
    public async Task ATicketWithoutABridgeReferenceIsUnpublished()
    {
        var reader = new StubReader();
        var (sync, _, ticket) = Sync(reader, bridged: false);

        var outcome = await sync.SyncAsync(ticket);

        Assert.True(outcome.Ok);
        Assert.Equal(IssueBridgeState.Unpublished, outcome.BridgeState);
        // The host is not asked anything when nothing was published.
        Assert.Empty(reader.Requests);
        Assert.Equal("unpublished", Snapshot().GetProperty("bridge_state").GetString());
        Assert.Single(LogLines());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/12: two syncs leave two log lines and the latest snapshot")]
    public async Task TwoSyncsLeaveTwoLogLinesAndTheLatestSnapshot()
    {
        var reader = new StubReader(new(IssueState.Open, null,
            [new(2, "https://example.invalid/pull/2", PullRequestState.Open)]));
        var (sync, _, ticket) = Sync(reader);

        await sync.SyncAsync(ticket);
        await sync.SyncAsync(ticket);

        Assert.Equal(2, LogLines().Length);
        // The snapshot is overwritten, not appended.
        Assert.Equal("in-review", Snapshot().GetProperty("bridge_state").GetString());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/13: a failing host leaves the reason in the log line")]
    public async Task AFailingHostLeavesTheReasonInTheLogLine()
    {
        var reader = new StubReader(failure: new InvalidOperationException("Issue CLI gh exited 1: boom"));
        var (sync, _, ticket) = Sync(reader);

        var outcome = await sync.SyncAsync(ticket);

        Assert.False(outcome.Ok);
        Assert.Null(outcome.BridgeState);
        Assert.Contains("boom", outcome.Reason);
        var line = Assert.Single(LogLines());
        using var document = JsonDocument.Parse(line);
        Assert.False(document.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("boom", document.RootElement.GetProperty("reason").GetString());
        // A failed sync writes no snapshot: the last good one stays.
        Assert.False(File.Exists(Path.Combine(Staging, "KKT-0001", "issue-sync.json")));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/14: the round over every bridged ticket goes on after a failure")]
    public async Task TheRoundGoesOnAfterAFailure()
    {
        var database = new SqliteTicketingDatabase(Connection);
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-24T00:00:00.0000000','2026-12-24T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,instruction_ref,created_at,updated_at)
                VALUES('KKT-0001','One','implement','ready','instruction.md','2026-12-24T00:00:00.0000000','2026-12-24T00:00:00.0000000'),
                      ('KKT-0002','Two','implement','ready','instruction.md','2026-12-24T00:00:00.0000000','2026-12-24T00:00:00.0000000'),
                      ('KKT-0003','Three','implement','ready','instruction.md','2026-12-24T00:00:00.0000000','2026-12-24T00:00:00.0000000');
            """);
        var store = new SqliteExternalRefStore(database);
        store.Register(new(Guid.NewGuid(), new("KKT-0001"), VcsHost.Github, "medamap/ohm-kitten", 17,
            "https://example.invalid/issues/17", ExternalRefRole.BridgeIssue, new("boss"), DateTimeOffset.UtcNow));
        store.Register(new(Guid.NewGuid(), new("KKT-0002"), VcsHost.Github, "medamap/ohm-kitten", 18,
            "https://example.invalid/issues/18", ExternalRefRole.BridgeIssue, new("boss"), DateTimeOffset.UtcNow));
        var tickets = new SqliteTicketRepository(database);
        var reader = new FailingOnOneReader();
        var service = new IssueSyncService(tickets, store, reader, new FixedClock())
        { StagingRoot = Staging, WorkingDirectory = directory };
        opened.Add(database);

        var outcomes = await service.SyncAllAsync();

        // KKT-0003 carries no bridge reference: it is not part of the round.
        Assert.Equal(2, outcomes.Count);
        Assert.Equal("KKT-0001", outcomes[0].TicketId.Value);
        Assert.False(outcomes[0].Ok);
        Assert.Equal("KKT-0002", outcomes[1].TicketId.Value);
        Assert.True(outcomes[1].Ok);
        Assert.Equal(IssueBridgeState.InReview, outcomes[1].BridgeState);
        // The failure carries its reason and the other ticket still got its files.
        Assert.Contains("boom", outcomes[0].Reason);
        Assert.Single(LogLines("KKT-0001"));
        Assert.Single(LogLines("KKT-0002"));
        Assert.True(File.Exists(Path.Combine(Staging, "KKT-0002", "issue-sync.json")));
    }

    /// <summary>A reader that fails for one ticket and works for the other.</summary>
    private sealed class FailingOnOneReader : IIssueStateReader
    {
        public Task<IssueStateReport> ReadAsync(IssueStateRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Number == 17)
                throw new InvalidOperationException("Issue CLI gh exited 1: boom");
            return Task.FromResult<IssueStateReport>(new(IssueState.Open, null,
                [new(2, "https://example.invalid/pull/2", PullRequestState.Open)]));
        }
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/15: the sync never changes the ticket's state")]
    public async Task TheSyncNeverChangesTheTicketState()
    {
        var reader = new StubReader();
        var (sync, _, ticket) = Sync(reader);
        var database = new SqliteTicketingDatabase(Connection);
        opened.Add(database);
        var before = new SqliteTicketRepository(database).Get(ticket)!.Status;

        await sync.SyncAsync(ticket);

        Assert.Equal(before, new SqliteTicketRepository(database).Get(ticket)!.Status);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/16: an unknown ticket is refused")]
    public async Task AnUnknownTicketIsRefused()
    {
        var reader = new StubReader();
        var (sync, _, _) = Sync(reader);

        await Assert.ThrowsAsync<ArgumentException>(() => sync.SyncAsync(new("KKT-9999")));
        Assert.Empty(reader.Requests);
    }
}
