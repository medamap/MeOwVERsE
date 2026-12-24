using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

/// <summary>ISSUE-BRIDGE-1: kk ref attaches an external Issue reference to a ticket, lists the
/// ticket's references, finds the tickets that carry a reference to an Issue, and kk show
/// carries the references. The ticket stays the source of truth: a reference never changes
/// the ticket's state.</summary>
public sealed class ExternalRefCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-mct0075-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();

    public ExternalRefCliTests()
    {
        Directory.CreateDirectory(root);
        Git("init");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "--allow-empty", "-m", "baseline");
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        var now = DateTimeOffset.UtcNow;
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, now, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Manual, now, state: ActorState.Active));
        File.WriteAllText(Path.Combine(root, "instruction.md"), "Implement the ticket.");
        Directory.CreateDirectory(MewMew);
        File.WriteAllText(Path.Combine(MewMew, "instruction.md"), "Implement the ticket.");
    }

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddTicketingSqlite(Connection).AddRegistrySqlite(Connection);
        return services.BuildServiceProvider();
    }

    private void Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, stderr.GetAwaiter().GetResult());
    }

    private (int Code, JsonElement Json, string Error) Call(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--actor", actor, "--json", .. args], output, error);
        using var document = JsonDocument.Parse(output.ToString());
        return (code, document.RootElement.Clone(), error.ToString());
    }

    private JsonElement Ok(string actor, params string[] args)
    {
        var result = Call(actor, args);
        Assert.True(result.Code == 0, result.Json.ToString());
        return result.Json;
    }

    private void Fails(string actor, params string[] args)
    {
        var result = Call(actor, args);
        Assert.Equal(1, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Json.GetProperty("message").GetString()));
    }

    /// <summary>A registered ticket.</summary>
    private string Ticket(string title = "bridge target") =>
        Ok("operator", "register", "--title", title, "--instruction", "instruction.md")
            .GetProperty("id").GetString()!;

    [Fact(DisplayName = "ISSUE-BRIDGE-1/14: a reference is registered, listed, found and shown")]
    public void AReferenceIsRegisteredListedFoundAndShown()
    {
        var id = Ticket();
        var added = Ok("boss", "ref", "add", id, "--service", "github", "--repo", "medamap/ohm-kitten",
            "--number", "17", "--url", "https://example.invalid/medamap/ohm-kitten/issues/17",
            "--role", "reference");
        Assert.Equal("github", added.GetProperty("service").GetString());
        Assert.Equal("medamap/ohm-kitten", added.GetProperty("repository").GetString());
        Assert.Equal(17, added.GetProperty("number").GetInt32());
        Assert.Equal("https://example.invalid/medamap/ohm-kitten/issues/17", added.GetProperty("url").GetString());
        Assert.Equal("reference", added.GetProperty("role").GetString());
        Assert.Equal(id, added.GetProperty("ticket_id").GetString());
        Assert.Equal("boss", added.GetProperty("registered_by").GetString());

        var list = Ok("operator", "ref", "list", id);
        Assert.Equal(1, list.GetArrayLength());
        Assert.Equal(added.GetProperty("ref_id").GetString(), list[0].GetProperty("ref_id").GetString());

        var found = Ok("operator", "ref", "find", "--service", "github", "--repo", "medamap/ohm-kitten", "--number", "17");
        Assert.Equal(1, found.GetArrayLength());
        Assert.Equal(id, found[0].GetProperty("ticket").GetProperty("id").GetString());
        Assert.Equal(1, found[0].GetProperty("references").GetArrayLength());

        var shown = Ok("operator", "show", id).GetProperty("external_refs");
        Assert.Equal(1, shown.GetArrayLength());
        Assert.Equal(added.GetProperty("ref_id").GetString(), shown[0].GetProperty("ref_id").GetString());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/15: registering the same reference twice is idempotent")]
    public void RegisteringTheSameReferenceTwiceIsIdempotent()
    {
        var id = Ticket();
        var first = Ok("boss", "ref", "add", id, "--service", "gitlab", "--repo", "medamap/ohm-kitten",
            "--number", "5", "--url", "https://example.invalid/medamap/ohm-kitten/-/issues/5",
            "--role", "bridge_issue");
        var second = Ok("boss", "ref", "add", id, "--service", "gitlab", "--repo", "medamap/ohm-kitten",
            "--number", "5", "--url", "https://example.invalid/medamap/ohm-kitten/-/issues/5",
            "--role", "bridge_issue");

        // The reference that is already there is returned: the identity is the same.
        Assert.Equal(first.GetProperty("ref_id").GetString(), second.GetProperty("ref_id").GetString());
        Assert.Equal(1, Ok("operator", "ref", "list", id).GetArrayLength());
        Assert.Equal(1, Ok("operator", "show", id).GetProperty("external_refs").GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/16: the URL and the number are not checked against each other")]
    public void TheUrlAndTheNumberAreNotCheckedAgainstEachOther()
    {
        var id = Ticket();
        var added = Ok("boss", "ref", "add", id, "--service", "github", "--repo", "medamap/ohm-kitten",
            "--number", "17", "--url", "https://example.invalid/not/the/number", "--role", "reference");
        Assert.Equal(17, added.GetProperty("number").GetInt32());
        Assert.Equal("https://example.invalid/not/the/number", added.GetProperty("url").GetString());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/17: the number finds every ticket that carries the reference")]
    public void TheNumberFindsEveryTicketThatCarriesTheReference()
    {
        var first = Ticket("first");
        var second = Ticket("second");
        Ok("boss", "ref", "add", first, "--service", "github", "--repo", "medamap/ohm-kitten",
            "--number", "17", "--url", "https://example.invalid/17", "--role", "reference");
        Ok("boss", "ref", "add", second, "--service", "github", "--repo", "medamap/ohm-kitten",
            "--number", "17", "--url", "https://example.invalid/17", "--role", "reference");

        var found = Ok("operator", "ref", "find", "--service", "github", "--repo", "medamap/ohm-kitten", "--number", "17");
        Assert.Equal(2, found.GetArrayLength());
        Assert.Equal(first, found[0].GetProperty("ticket").GetProperty("id").GetString());
        Assert.Equal(second, found[1].GetProperty("ticket").GetProperty("id").GetString());

        // Another service, another repository or another number finds nothing.
        Assert.Equal(0, Ok("operator", "ref", "find", "--service", "gitlab", "--repo", "medamap/ohm-kitten",
            "--number", "17").GetArrayLength());
        Assert.Equal(0, Ok("operator", "ref", "find", "--service", "github", "--repo", "other/repo",
            "--number", "17").GetArrayLength());
        Assert.Equal(0, Ok("operator", "ref", "find", "--service", "github", "--repo", "medamap/ohm-kitten",
            "--number", "18").GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/18: an unknown service, role or ticket is refused")]
    public void AnUnknownServiceRoleOrTicketIsRefused()
    {
        var id = Ticket();
        Fails("boss", "ref", "add", id, "--service", "gitea", "--repo", "medamap/ohm-kitten",
            "--number", "17", "--url", "https://example.invalid/17", "--role", "reference");
        Fails("boss", "ref", "add", id, "--service", "github", "--repo", "medamap/ohm-kitten",
            "--number", "17", "--url", "https://example.invalid/17", "--role", "other");
        Fails("boss", "ref", "add", "KKT-9999", "--service", "github", "--repo", "medamap/ohm-kitten",
            "--number", "17", "--url", "https://example.invalid/17", "--role", "reference");
        Fails("boss", "ref", "list", "KKT-9999");
        // Nothing was recorded by the refused calls.
        Assert.Equal(0, Ok("operator", "ref", "list", id).GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-1/19: a reference never changes the ticket's state")]
    public void AReferenceNeverChangesTheTicketState()
    {
        var id = Ticket();
        var before = Ok("operator", "show", id).GetProperty("ticket").GetProperty("status").GetString();
        Ok("boss", "ref", "add", id, "--service", "github", "--repo", "medamap/ohm-kitten",
            "--number", "17", "--url", "https://example.invalid/17", "--role", "bridge_issue");
        var after = Ok("operator", "show", id).GetProperty("ticket").GetProperty("status").GetString();
        Assert.Equal(before, after);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }
}
