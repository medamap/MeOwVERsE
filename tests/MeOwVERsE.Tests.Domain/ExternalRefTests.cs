using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using MeOwVERsE.KittenKitten.Vcs.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

/// <summary>
/// ISSUE-BRIDGE-1: the external references of a ticket. The ticket stays the source of truth:
/// a reference is a mirror, never a driver. Registering the same identity twice is idempotent,
/// and the registered values are kept as they were given.
/// </summary>
public sealed class ExternalRefTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "issue-bridge-1-" + Guid.NewGuid().ToString("N"));
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public ExternalRefTests() => Directory.CreateDirectory(directory);
    public void Dispose()
    {
        foreach (var database in opened) database.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, true);
    }

    private (SqliteExternalRefStore Store, TicketId Ticket) Seed(params (string Ticket, VcsHost Service,
        string Repository, int Number, ExternalRefRole Role)[] references)
    {
        var database = new SqliteTicketingDatabase(Connection);
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            """);
        foreach (var ticket in references.Select(r => r.Ticket).Distinct())
            Sql($"""
                INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                    VALUES('{ticket}','a ticket','implement','ready','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
                """);
        var store = new SqliteExternalRefStore(database);
        var now = DateTimeOffset.Parse("2026-12-24T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind);
        foreach (var reference in references)
            store.Register(new(Guid.NewGuid(), new(reference.Ticket), reference.Service, reference.Repository,
                reference.Number, $"https://example.invalid/{reference.Service}/{reference.Number}",
                reference.Role, new("boss"), now));
        // The database stays open for the lifetime of the store.
        opened.Add(database);
        return (store, new(references[0].Ticket));
    }

    private readonly List<SqliteTicketingDatabase> opened = [];

    private void Sql(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/7: the tokens of the service and the role round-trip")]
    public void TheTokensRoundTrip()
    {
        Assert.Equal("github", ExternalRefTokens.ServiceToken(VcsHost.Github));
        Assert.Equal("gitlab", ExternalRefTokens.ServiceToken(VcsHost.Gitlab));
        Assert.Equal(VcsHost.Github, ExternalRefTokens.ParseService("github"));
        Assert.Equal(VcsHost.Gitlab, ExternalRefTokens.ParseService("gitlab"));
        Assert.Equal("bridge_issue", ExternalRefTokens.RoleToken(ExternalRefRole.BridgeIssue));
        Assert.Equal("reference", ExternalRefTokens.RoleToken(ExternalRefRole.Reference));
        Assert.Equal(ExternalRefRole.BridgeIssue, ExternalRefTokens.ParseRole("bridge_issue"));
        Assert.Equal(ExternalRefRole.Reference, ExternalRefTokens.ParseRole("reference"));
        Assert.Throws<InvalidDataException>(() => ExternalRefTokens.ParseService("gitea"));
        Assert.Throws<InvalidDataException>(() => ExternalRefTokens.ParseRole("other"));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/8: a reference is stored with the values that were given")]
    public void AReferenceIsStoredWithTheValuesThatWereGiven()
    {
        var (store, ticket) = Seed(("KKT-0001", VcsHost.Github, "medamap/ohm-kitten", 17, ExternalRefRole.Reference));

        var stored = Assert.Single(store.GetByTicket(ticket));
        Assert.Equal(VcsHost.Github, stored.Service);
        Assert.Equal("medamap/ohm-kitten", stored.Repository);
        Assert.Equal(17, stored.Number);
        Assert.Equal("reference", ExternalRefTokens.RoleToken(stored.Role));
        Assert.Equal("boss", stored.RegisteredBy.Value);
        Assert.Equal(ticket, stored.TicketId);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/9: registering the same identity twice returns the reference that is there")]
    public void RegisteringTheSameIdentityTwiceReturnsTheReferenceThatIsThere()
    {
        using var database = new SqliteTicketingDatabase(Connection);
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','a ticket','implement','ready','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            """);
        var store = new SqliteExternalRefStore(database);
        var now = DateTimeOffset.Parse("2026-12-24T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind);
        var first = new ExternalRef(Guid.Parse("33333333-4444-4555-8666-777777777771"), new("KKT-0001"),
            VcsHost.Github, "medamap/ohm-kitten", 17, "https://example.invalid/17",
            ExternalRefRole.Reference, new("boss"), now);
        var again = new ExternalRef(Guid.Parse("33333333-4444-4555-8666-777777777772"), new("KKT-0001"),
            VcsHost.Github, "medamap/ohm-kitten", 17, "https://example.invalid/17",
            ExternalRefRole.Reference, new("boss"), now.AddHours(1));

        var registered = store.Register(first);
        Assert.Equal(first.RefId, registered.RefId);
        // The second registration is idempotent: the reference that is already there is returned.
        var repeated = store.Register(again);
        Assert.Equal(first.RefId, repeated.RefId);
        Assert.Single(store.GetByTicket(new("KKT-0001")));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/10: another role of the same Issue is another reference")]
    public void AnotherRoleOfTheSameIssueIsAnotherReference()
    {
        var (store, ticket) = Seed(
            ("KKT-0001", VcsHost.Github, "medamap/ohm-kitten", 17, ExternalRefRole.Reference),
            ("KKT-0001", VcsHost.Github, "medamap/ohm-kitten", 17, ExternalRefRole.BridgeIssue));

        Assert.Equal(2, store.GetByTicket(ticket).Count);
        Assert.NotEqual(store.GetByTicket(ticket)[0].RefId, store.GetByTicket(ticket)[1].RefId);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/11: a reference is found by its service, repository and number")]
    public void AReferenceIsFoundByItsServiceRepositoryAndNumber()
    {
        var (store, _) = Seed(
            ("KKT-0001", VcsHost.Github, "medamap/ohm-kitten", 17, ExternalRefRole.Reference),
            ("KKT-0002", VcsHost.Github, "medamap/ohm-kitten", 17, ExternalRefRole.Reference),
            ("KKT-0003", VcsHost.Gitlab, "medamap/ohm-kitten", 17, ExternalRefRole.Reference),
            ("KKT-0004", VcsHost.Github, "medamap/ohm-kitten", 18, ExternalRefRole.Reference));

        Assert.Equal(new[] { new TicketId("KKT-0001"), new TicketId("KKT-0002") },
            store.FindTickets(VcsHost.Github, "medamap/ohm-kitten", 17));
        Assert.Equal(new[] { new TicketId("KKT-0003") },
            store.FindTickets(VcsHost.Gitlab, "medamap/ohm-kitten", 17));
        Assert.Equal(new[] { new TicketId("KKT-0004") },
            store.FindTickets(VcsHost.Github, "medamap/ohm-kitten", 18));
        Assert.Empty(store.FindTickets(VcsHost.Github, "other/repo", 17));
        Assert.Empty(store.FindTickets(VcsHost.Github, "medamap/ohm-kitten", 99));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/12: the registered values are kept as they were given")]
    public void TheRegisteredValuesAreKeptAsTheyWereGiven()
    {
        using var database = new SqliteTicketingDatabase(Connection);
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('boss','Boss','human','active',1,'2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','a ticket','implement','ready','2026-12-20T00:00:00.0000000','2026-12-20T00:00:00.0000000');
            """);
        var store = new SqliteExternalRefStore(database);
        var now = DateTimeOffset.Parse("2026-12-24T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind);
        // The URL and the number are not checked against each other.
        store.Register(new(Guid.NewGuid(), new("KKT-0001"), VcsHost.Github, "medamap/ohm-kitten", 17,
            "https://example.invalid/not/the/number", ExternalRefRole.Reference, new("boss"), now));

        var stored = Assert.Single(store.GetByTicket(new("KKT-0001")));
        Assert.Equal(17, stored.Number);
        Assert.Equal("https://example.invalid/not/the/number", stored.Url);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/13: the identity of a reference names the service, repository, number and role")]
    public void TheIdentityNamesTheServiceRepositoryNumberAndRole()
    {
        var reference = new ExternalRef(Guid.NewGuid(), new("KKT-0001"), VcsHost.Github,
            "medamap/ohm-kitten", 17, "https://example.invalid/17", ExternalRefRole.BridgeIssue,
            new("boss"), DateTimeOffset.UtcNow);
        Assert.Equal("github/medamap/ohm-kitten#17:bridge_issue", reference.Key.ToString());
    }
}
