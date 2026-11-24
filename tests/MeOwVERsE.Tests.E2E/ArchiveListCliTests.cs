using System.Text.Json;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

// PART-3: the archive list command searches the archive index by ticket, participant and summary.
public sealed class ArchiveListCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0304-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db }.ToString();

    public ArchiveListCliTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(MewMew);
        File.WriteAllText(Path.Combine(root, "evidence.txt"), "evidence\n");
        using var p = Provider();
        p.GetRequiredService<RegistryService>().RegisterActor(
            new(new("operator"), "Operator", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddTicketingSqlite(Connection).AddRegistrySqlite(Connection).AddArchiveSqlite(Connection, MewMew);
        return services.BuildServiceProvider();
    }

    private (int Code, JsonElement Json) Call(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--actor", "operator", "--json", .. args], output, error);
        Assert.Equal("", error.ToString());
        using var document = JsonDocument.Parse(output.ToString());
        return (code, document.RootElement.Clone());
    }

    private JsonElement Ok(params string[] args)
    {
        var (code, json) = Call(args);
        Assert.True(code == 0, json.ToString());
        return json;
    }

    private string Register(string title)
    {
        var batch = Path.Combine(root, "batch.json");
        File.WriteAllText(batch, JsonSerializer.Serialize(new
        {
            tickets = new[]
            {
                new { key = "work", title, kind = "implement", assignee = (string?)null, instruction_ref = (string?)null }
            }
        }));
        return Ok("register-batch", batch)[0].GetProperty("id").GetString()!;
    }

    private void RegisterParticipant(string id) =>
        Ok("participant", "register", id, "--name", id, "--kind", "human");

    private void Assign(string ticket, string implementer, string auditor)
    {
        var assigned = Ok("assign", ticket, "--implementer", implementer, "--auditor", auditor);
        Assert.Equal(implementer, assigned.GetProperty("implementer_participant_id").GetString());
        Assert.Equal(auditor, assigned.GetProperty("auditor_participant_id").GetString());
    }

    private JsonElement Archive(string ticket, string action, string? summary = null)
    {
        var args = new List<string> { "archive", ticket, "--action", action, "--files", "evidence.txt" };
        if (summary is not null) args.AddRange(["--summary", summary]);
        return Ok(args.ToArray());
    }

    [Fact]
    public void ArchiveListReturnsBuiltArchivesWithSummaryAndParticipantSlots()
    {
        RegisterParticipant("alpha");
        RegisterParticipant("beta");
        var ticket = Register("the parser");
        Assign(ticket, "alpha", "beta");

        var archive = Archive(ticket, "report", "Implement the parser");

        var listed = Ok("archive", "list");
        var entry = Assert.Single(listed.EnumerateArray());
        Assert.Equal(archive.GetProperty("archive_id").GetGuid(), entry.GetProperty("archive_id").GetGuid());
        Assert.Equal(ticket, entry.GetProperty("ticket").GetString());
        Assert.Equal(1, entry.GetProperty("seq").GetInt32());
        Assert.Equal("report", entry.GetProperty("action").GetString());
        Assert.Equal("Implement the parser", entry.GetProperty("summary").GetString());
        Assert.Equal("alpha", entry.GetProperty("implementer_participant_id").GetString());
        Assert.Equal("beta", entry.GetProperty("auditor_participant_id").GetString());
        Assert.Equal(archive.GetProperty("zip_path").GetString(), entry.GetProperty("zip_path").GetString());
        Assert.Equal(archive.GetProperty("zip_hash").GetString(), entry.GetProperty("zip_hash").GetString());
        Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("created_at").GetString()));
    }

    [Fact]
    public void ArchiveListWithoutAFilterListsEveryArchive()
    {
        var first = Register("first ticket");
        var second = Register("second ticket");
        Archive(first, "report", "one");
        Archive(second, "review", "two");

        var listed = Ok("archive", "list");
        Assert.Equal(2, listed.GetArrayLength());
    }

    [Fact]
    public void ArchiveListFiltersByTicket()
    {
        var first = Register("first ticket");
        var second = Register("second ticket");
        Archive(first, "report", "one");
        Archive(second, "review", "two");

        var listed = Ok("archive", "list", "--ticket", first);
        var entry = Assert.Single(listed.EnumerateArray());
        Assert.Equal(first, entry.GetProperty("ticket").GetString());
        Assert.Equal("one", entry.GetProperty("summary").GetString());
        Assert.Empty(Ok("archive", "list", "--ticket", "KKT-9999").EnumerateArray());
    }

    [Fact]
    public void ArchiveListFiltersByParticipantInEitherSlot()
    {
        RegisterParticipant("alpha");
        RegisterParticipant("beta");
        var implementerTicket = Register("implementer ticket");
        var auditorTicket = Register("auditor ticket");
        var plainTicket = Register("plain ticket");
        Assign(implementerTicket, "alpha", "beta");
        Assign(auditorTicket, "beta", "alpha");
        Archive(implementerTicket, "report", "one");
        Archive(auditorTicket, "review", "two");
        Archive(plainTicket, "accept", "three");

        // The participant filter matches the implementer slot and the auditor slot alike.
        var alpha = Ok("archive", "list", "--participant", "alpha");
        Assert.Equal(2, alpha.GetArrayLength());
        Assert.Contains(alpha.EnumerateArray(), e => e.GetProperty("ticket").GetString() == implementerTicket);
        Assert.Contains(alpha.EnumerateArray(), e => e.GetProperty("ticket").GetString() == auditorTicket);
        var beta = Ok("archive", "list", "--participant", "beta");
        Assert.Equal(2, beta.GetArrayLength());
        Assert.Empty(Ok("archive", "list", "--participant", "gamma").EnumerateArray());
    }

    [Fact]
    public void ArchiveListFiltersBySummarySubstringCaseInsensitively()
    {
        var first = Register("first ticket");
        var second = Register("second ticket");
        Archive(first, "report", "Implement the parser");
        Archive(second, "review", "Review the parser");

        Assert.Equal(2, Ok("archive", "list", "--summary", "parser").GetArrayLength());
        Assert.Equal(2, Ok("archive", "list", "--summary", "PARSER").GetArrayLength());
        Assert.Equal(2, Ok("archive", "list", "--summary", "the").GetArrayLength());
        var single = Ok("archive", "list", "--summary", "implement");
        Assert.Equal(first, Assert.Single(single.EnumerateArray()).GetProperty("ticket").GetString());
        Assert.Empty(Ok("archive", "list", "--summary", "nothing here").EnumerateArray());
    }

    [Fact]
    public void ArchiveWithoutAnExplicitSummaryUsesTheTicketTitle()
    {
        var ticket = Register("the ticket title");
        var archive = Archive(ticket, "report");

        Assert.Equal("the ticket title", archive.GetProperty("summary").GetString());
        var entry = Assert.Single(Ok("archive", "list").EnumerateArray());
        Assert.Equal("the ticket title", entry.GetProperty("summary").GetString());
    }

    [Fact]
    public void ArchiveListCombinesItsFilters()
    {
        RegisterParticipant("alpha");
        var ticket = Register("first ticket");
        var other = Register("second ticket");
        Assign(ticket, "alpha", "alpha");
        Assign(other, "alpha", "alpha");
        Archive(ticket, "report", "shared summary");
        Archive(other, "review", "shared summary");

        var listed = Ok("archive", "list", "--ticket", ticket, "--participant", "alpha", "--summary", "shared");
        Assert.Equal(ticket, Assert.Single(listed.EnumerateArray()).GetProperty("ticket").GetString());
        Assert.Empty(Ok("archive", "list", "--ticket", ticket, "--participant", "alpha", "--summary", "other").EnumerateArray());
    }
}
