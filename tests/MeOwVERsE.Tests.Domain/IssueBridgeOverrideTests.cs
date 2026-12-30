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
/// ISSUE-BRIDGE-4: the bridge may publish a title and a body of its own. The override file sits
/// next to the instruction and takes the place of the ticket's title and of the instruction; the
/// instruction itself stays untouched. Without the override file the publication is unchanged.
/// </summary>
public sealed class IssueBridgeOverrideTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "issue-bridge-4-" + Guid.NewGuid().ToString("N"));
    private readonly string mewMew;
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public IssueBridgeOverrideTests()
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
    private sealed class RecordingPublisher : IIssuePublisher
    {
        public List<IssuePublishRequest> Requests { get; } = [];
        public Task<IssuePublishResult> PublishAsync(IssuePublishRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new IssuePublishResult(17, "https://example.invalid/medamap/ohm-kitten/issues/17"));
        }
    }

    /// <summary>A ticket with an instruction, a store and a bridge service over them.</summary>
    private (IssueBridgeService Bridge, SqliteExternalRefStore Store, TicketId Ticket) Bridge(
        RecordingPublisher publisher, string title = "Bridge target")
    {
        var database = new SqliteTicketingDatabase(Connection);
        Sql($"""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,instruction_ref,created_at,updated_at)
                VALUES('KKT-0001','{title}','implement','ready','instruction.md','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            """);
        var store = new SqliteExternalRefStore(database);
        var tickets = new SqliteTicketRepository(database);
        var service = new IssueBridgeService(tickets, store, publisher, new FixedClock())
        { InstructionRoot = mewMew, ProjectId = "11111111-2222-3333-4444-555555555555" };
        opened.Add(database);
        return (service, store, new("KKT-0001"));
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-12-24T00:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>Writes the override file that belongs to the instruction.</summary>
    private void Override(string content, string name = "instruction.issue.md") =>
        File.WriteAllText(Path.Combine(mewMew, name), content);

    [Fact(DisplayName = "ISSUE-BRIDGE-4/1: the title is the first non-empty line and the body is the rest")]
    public void TheTitleIsTheFirstNonEmptyLineAndTheBodyIsTheRest()
    {
        var over = IssueBridgeOverride.Parse("# Approved title\n\nThe approved wording.\nSecond line.\n", "override.md");

        Assert.Equal("Approved title", over.Title);
        Assert.Equal("The approved wording.\nSecond line.", over.Body);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/2: the leading hash of the title is removed and the blank lines before it are skipped")]
    public void TheLeadingHashOfTheTitleIsRemoved()
    {
        var over = IssueBridgeOverride.Parse("\n\n# Approved title\n\nBody.\n", "override.md");

        Assert.Equal("Approved title", over.Title);
        Assert.Equal("Body.", over.Body);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/3: a file without a title line is refused with one line of reason")]
    public void AFileWithoutATitleLineIsRefused()
    {
        var failure = Assert.Throws<InvalidDataException>(() => IssueBridgeOverride.Parse("\n  \n", "override.md"));

        Assert.Single(failure.Message.Split('\n'));
        Assert.Contains("override.md", failure.Message);
        Assert.Contains("title", failure.Message);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/4: a title line that is only a hash is refused")]
    public void ATitleLineThatIsOnlyAHashIsRefused()
    {
        var failure = Assert.Throws<InvalidDataException>(() => IssueBridgeOverride.Parse("#\nBody.\n", "override.md"));

        Assert.Contains("title", failure.Message);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/5: the override file sits next to the instruction")]
    public void TheOverrideFileSitsNextToTheInstruction()
    {
        var instruction = Path.Combine(mewMew, "FOO_instruction.md");

        Assert.Null(IssueBridgeOverride.Find(instruction));
        Override("Approved title\nBody.\n", "FOO_instruction.issue.md");
        Assert.Equal(Path.Combine(mewMew, "FOO_instruction.issue.md"), IssueBridgeOverride.Find(instruction));
        // The instruction's own name with the suffix is a second place the override may sit.
        Assert.Contains(Path.Combine(mewMew, "FOO_instruction.md.issue.md"),
            IssueBridgeOverride.Candidates(instruction));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/6: the override file replaces the title and the body and the marker stays")]
    public async Task TheOverrideFileReplacesTheTitleAndTheBody()
    {
        var publisher = new RecordingPublisher();
        var (bridge, _, ticket) = Bridge(publisher);

        Override("# Approved title\n\nThe approved wording.\n");
        await bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss"));

        var request = Assert.Single(publisher.Requests);
        Assert.Equal("Approved title", request.Title);
        Assert.Contains("The approved wording.", request.Body);
        // The instruction is not the body any more, and the marker is still at the end.
        Assert.DoesNotContain("Implement the ticket.", request.Body);
        Assert.EndsWith("<!-- kk: ticket=KKT-0001 project=11111111-2222-3333-4444-555555555555 -->\n", request.Body);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/7: without the override file the publication is unchanged")]
    public async Task WithoutTheOverrideFileThePublicationIsUnchanged()
    {
        var publisher = new RecordingPublisher();
        var (bridge, _, ticket) = Bridge(publisher);

        await bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss"));

        var request = Assert.Single(publisher.Requests);
        Assert.Equal("Bridge target", request.Title);
        Assert.Contains("Implement the ticket.", request.Body);
        Assert.Contains("<!-- kk: ticket=KKT-0001 project=11111111-2222-3333-4444-555555555555 -->", request.Body);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/8: an override without a title line publishes nothing and records nothing")]
    public async Task AnOverrideWithoutATitleLinePublishesNothing()
    {
        var publisher = new RecordingPublisher();
        var (bridge, store, ticket) = Bridge(publisher);

        Override("\n   \n");
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
            bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss")));

        Assert.Contains("title", failure.Message);
        Assert.Empty(publisher.Requests);
        Assert.Empty(store.GetByTicket(ticket));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/9: the instruction file itself is left untouched")]
    public async Task TheInstructionFileIsLeftUntouched()
    {
        var publisher = new RecordingPublisher();
        var (bridge, _, ticket) = Bridge(publisher);

        Override("# Approved title\nBody.\n");
        await bridge.PublishAsync(ticket, VcsHost.Github, "medamap/ohm-kitten", null, new("boss"));

        Assert.Equal("Implement the ticket.\nDo it well.",
            File.ReadAllText(Path.Combine(mewMew, "instruction.md")));
    }
}
