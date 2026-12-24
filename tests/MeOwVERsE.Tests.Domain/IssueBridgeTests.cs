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
/// ISSUE-BRIDGE-2: the bridge that publishes a ticket as an Issue on GitHub／GitLab. The published
/// Issue is a mirror: the kk ticket stays the source of truth. The publication is idempotent, and
/// a failed publication leaves no record behind.
/// </summary>
public sealed class IssueBridgeTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "issue-bridge-2-" + Guid.NewGuid().ToString("N"));
    private readonly string mewMew;
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public IssueBridgeTests()
    {
        Directory.CreateDirectory(directory);
        mewMew = Path.Combine(directory, "MewMew");
        Directory.CreateDirectory(mewMew);
        File.WriteAllText(Path.Combine(mewMew, "instruction.md"), "Implement the ticket.\nDo it well.");
    }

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

    /// <summary>A publisher that records the requests it received.</summary>
    private sealed class RecordingPublisher(IssuePublishResult? result = null, Exception? failure = null) : IIssuePublisher
    {
        public List<IssuePublishRequest> Requests { get; } = [];
        public Task<IssuePublishResult> PublishAsync(IssuePublishRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (failure is not null) throw failure;
            return Task.FromResult(result ?? new(17, "https://example.invalid/medamap/ohm-kitten/issues/17"));
        }
    }

    /// <summary>A ticket with an instruction, a store and a bridge service over them.</summary>
    private (IssueBridgeService Bridge, SqliteExternalRefStore Store, TicketId Ticket) Bridge(
        RecordingPublisher publisher, string ticketId = "KKT-0001", string title = "Bridge target")
    {
        var database = new SqliteTicketingDatabase(Connection);
        Sql($"""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,instruction_ref,created_at,updated_at)
                VALUES('{ticketId}','{title}','implement','ready','instruction.md','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            """);
        var store = new SqliteExternalRefStore(database);
        var tickets = new SqliteTicketRepository(database);
        var service = new IssueBridgeService(tickets, store, publisher, new FixedClock())
        { InstructionRoot = mewMew, ProjectId = "11111111-2222-3333-4444-555555555555" };
        opened.Add(database);
        return (service, store, new(ticketId));
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-12-24T00:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/1: the body is the instruction and the marker names the ticket and the project")]
    public void TheBodyIsTheInstructionAndTheMarker()
    {
        var ticket = new TicketId("KKT-0001");
        var body = IssueBridgeMarker.Body("Implement the ticket.", ticket, "project-7");

        Assert.StartsWith("Implement the ticket.", body);
        // The marker sits at the end of the body.
        Assert.EndsWith("<!-- kk: ticket=KKT-0001 project=project-7 -->\n", body);
        Assert.Equal("<!-- kk: ticket=KKT-0001 project=project-7 -->", IssueBridgeMarker.For(ticket, "project-7"));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/2: the title is the ticket's title and the body is the instruction")]
    public async Task TheTitleIsTheTicketTitleAndTheBodyIsTheInstruction()
    {
        var publisher = new RecordingPublisher();
        var (bridge, _, ticket) = Bridge(publisher, title: "Bridge target");

        var outcome = await bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss"));

        var request = Assert.Single(publisher.Requests);
        Assert.Equal("Bridge target", request.Title);
        Assert.Equal(VcsHost.Github, request.Host);
        Assert.Equal("medamap/ohm-kitten", request.Repository);
        Assert.Null(request.Assignee);
        Assert.Contains("Implement the ticket.", request.Body);
        Assert.Contains("<!-- kk: ticket=KKT-0001 project=11111111-2222-3333-4444-555555555555 -->", request.Body);
        Assert.False(outcome.AlreadyPublished);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/3: a successful publication registers a bridge_issue reference")]
    public async Task ASuccessfulPublicationRegistersABridgeIssueReference()
    {
        var publisher = new RecordingPublisher(new(17, "https://example.invalid/medamap/ohm-kitten/issues/17"));
        var (bridge, store, ticket) = Bridge(publisher);

        var outcome = await bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss"));

        var stored = Assert.Single(store.GetByTicket(ticket));
        Assert.Equal(ExternalRefRole.BridgeIssue, stored.Role);
        Assert.Equal(VcsHost.Github, stored.Service);
        Assert.Equal("medamap/ohm-kitten", stored.Repository);
        Assert.Equal(17, stored.Number);
        Assert.Equal("https://example.invalid/medamap/ohm-kitten/issues/17", stored.Url);
        Assert.Equal("boss", stored.RegisteredBy.Value);
        Assert.Equal(stored.RefId, outcome.Reference.RefId);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/4: the publication is idempotent")]
    public async Task ThePublicationIsIdempotent()
    {
        var publisher = new RecordingPublisher();
        var (bridge, store, ticket) = Bridge(publisher);

        var first = await bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss"));
        var second = await bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss"));

        // The second call publishes nothing: the reference that is already there is the answer.
        Assert.Single(publisher.Requests);
        Assert.False(first.AlreadyPublished);
        Assert.True(second.AlreadyPublished);
        Assert.Equal(first.Reference.RefId, second.Reference.RefId);
        Assert.Single(store.GetByTicket(ticket));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/5: another host or repository is another Issue")]
    public async Task AnotherHostOrRepositoryIsAnotherIssue()
    {
        var publisher = new RecordingPublisher(new(17, "https://example.invalid/17"));
        var (bridge, store, ticket) = Bridge(publisher);

        await bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss"));
        await bridge.PublishAsync(ticket, VcsHost.Gitlab, "medamap/ohm-kitten", null, new("boss"));
        await bridge.PublishAsync(ticket, VcsHost.Github, "other/repo", null, new("boss"));

        Assert.Equal(3, publisher.Requests.Count);
        Assert.Equal(3, store.GetByTicket(ticket).Count);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/6: a failed publication leaves no record behind")]
    public async Task AFailedPublicationLeavesNoRecordBehind()
    {
        var publisher = new RecordingPublisher(failure: new InvalidOperationException("Issue CLI gh exited 1: boom"));
        var (bridge, store, ticket) = Bridge(publisher);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss")));

        Assert.Contains("boom", failure.Message);
        Assert.Empty(store.GetByTicket(ticket));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/7: the assignee is passed on to the host CLI")]
    public async Task TheAssigneeIsPassedOnToTheHostCli()
    {
        var publisher = new RecordingPublisher();
        var (bridge, _, ticket) = Bridge(publisher);

        await bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", "devin", new("boss"));

        Assert.Equal("devin", Assert.Single(publisher.Requests).Assignee);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/8: an unknown ticket or an empty repository is refused")]
    public async Task AnUnknownTicketOrAnEmptyRepositoryIsRefused()
    {
        var publisher = new RecordingPublisher();
        var (bridge, _, _) = Bridge(publisher);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            bridge.PublishAsync(new("KKT-9999"), VcsHost.Github, "medamap/ohm-kitten", null, new("boss")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            bridge.PublishAsync(new("KKT-0001"), VcsHost.Github, "  ", null, new("boss")));
        Assert.Empty(publisher.Requests);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/9: the number and the URL are read from what the host reported")]
    public void TheNumberAndTheUrlAreReadFromWhatTheHostReported()
    {
        Assert.Equal(new(17, "https://example.invalid/medamap/ohm-kitten/issues/17"),
            CliIssuePublisher.Parse("https://example.invalid/medamap/ohm-kitten/issues/17\n", "medamap/ohm-kitten", true));
        // The GitLab URL carries the /-/ segment.
        Assert.Equal(new(5, "https://example.invalid/medamap/ohm-kitten/-/issues/5"),
            CliIssuePublisher.Parse("Creating issue... https://example.invalid/medamap/ohm-kitten/-/issues/5\n",
                "medamap/ohm-kitten", false));
        // A URL without a number is not a result the bridge can record.
        Assert.Throws<InvalidDataException>(() =>
            CliIssuePublisher.Parse("https://example.invalid/medamap/ohm-kitten\n", "medamap/ohm-kitten", true));
        Assert.Throws<InvalidDataException>(() =>
            CliIssuePublisher.Parse("no url at all\n", "medamap/ohm-kitten", true));
    }
}
