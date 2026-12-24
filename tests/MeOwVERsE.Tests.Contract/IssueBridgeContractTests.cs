using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Vcs.Application;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using MeOwVERsE.KittenKitten.Vcs.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// ISSUE-BRIDGE-2: the published Issue is registered in the same external_refs table as a
/// bridge_issue reference. The schema does not change: the bridge reuses the table of
/// ISSUE-BRIDGE-1. The ticket's own state is never touched by the publication.
/// </summary>
public sealed class IssueBridgeContractTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "issue-bridge-2-contract-" + Guid.NewGuid());
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public IssueBridgeContractTests()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "instruction.md"), "Implement the ticket.");
    }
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

    /// <summary>A publisher that reports a fixed Issue.</summary>
    private sealed class StubPublisher(IssuePublishResult result) : IIssuePublisher
    {
        public int Calls { get; private set; }
        public Task<IssuePublishResult> PublishAsync(IssuePublishRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/10: the published Issue is stored in external_refs as a bridge_issue")]
    public async Task ThePublishedIssueIsStoredAsABridgeIssue()
    {
        var database = new SqliteTicketingDatabase(Connection);
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,instruction_ref,created_at,updated_at)
                VALUES('KKT-0001','bridge target','implement','ready','instruction.md','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            """);
        var publisher = new StubPublisher(new(17, "https://example.invalid/medamap/ohm-kitten/issues/17"));
        var store = new SqliteExternalRefStore(database);
        var service = new IssueBridgeService(new SqliteTicketRepository(database), store, publisher, new StubClock())
        { InstructionRoot = directory, ProjectId = "project-1" };

        var outcome = await service.PublishAsync(new("KKT-0001"), VcsHost.Github, "medamap/ohm-kitten", null,
            new("boss"));

        // The row sits in the table of ISSUE-BRIDGE-1: the schema did not change.
        var rows = Rows("SELECT ticket_id,service,repository,number,url,role,registered_by FROM external_refs");
        Assert.Contains("\"KKT-0001\"", rows);
        Assert.Contains("\"github\"", rows);
        Assert.Contains("\"medamap/ohm-kitten\"", rows);
        Assert.Contains("\"bridge_issue\"", rows);
        Assert.Contains("\"https://example.invalid/medamap/ohm-kitten/issues/17\"", rows);
        Assert.Equal(1, publisher.Calls);
        Assert.False(outcome.AlreadyPublished);

        // The ticket's own state is untouched by the publication.
        Assert.Contains("\"ready\"", Rows("SELECT status FROM tickets WHERE ticket_id='KKT-0001'"));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/11: the schema does not change for the bridge")]
    public void TheSchemaDoesNotChangeForTheBridge()
    {
        using var database = new SqliteTicketingDatabase(Connection);
        var tables = Rows("SELECT name FROM sqlite_master WHERE type='table' AND name='external_refs'");
        Assert.Contains("external_refs", tables);
        // The version stays at the one of ISSUE-BRIDGE-1: no migration was added.
        Assert.Contains("\"29\"", Rows("SELECT value FROM meta WHERE key='schema_version'"));
    }

    private sealed class StubClock : MeOwVERsE.Common.Domain.IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-12-24T00:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }
}
