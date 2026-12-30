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

/// <summary>ISSUE-BRIDGE-2: kk issue publish hands a ticket over to an external agent as an Issue
/// on GitHub／GitLab. The published Issue is a mirror: the kk ticket stays the source of truth.
/// The publication is idempotent, and a failing CLI leaves no record behind.</summary>
public sealed class IssuePublishCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-mct0076-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string HostCli => Path.Combine(root, "fake-host");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();

    public IssuePublishCliTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(MewMew);
        File.WriteAllText(Path.Combine(MewMew, "instruction.md"), "Implement the ticket.\nDo it well.");
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        var now = DateTimeOffset.UtcNow;
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, now, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Manual, now, state: ActorState.Active));
        // The stub of the host CLI: it records the call and reports an Issue URL.
        File.WriteAllText(HostCli, """
            #!/usr/bin/env python3
            import sys,json,pathlib
            p=pathlib.Path.cwd()
            a=sys.argv[1:]
            with (p/'host-calls.jsonl').open('a') as f: f.write(json.dumps(a)+'\n')
            if (p/'fail-host').exists():
                print('fake host failure',file=sys.stderr)
                sys.exit(42)
            assert a[0]=='issue' and a[1]=='create', a
            def value(name): return a[a.index(name)+1]
            repo=value('--repo')
            title=value('--title')
            github='--body' in a
            body=value('--body') if github else value('--description')
            assert title
            assert '<!-- kk: ticket=' in body, body
            (p/'published.json').write_text(json.dumps({'repo':repo,'title':title,'body':body,'args':a}))
            print('https://example.invalid/'+repo+('/issues/17' if github else '/-/issues/17'))
            """);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(HostCli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddTicketingSqlite(Connection).AddRegistrySqlite(Connection);
        return services.BuildServiceProvider();
    }

    private (int Code, JsonElement Json, string Error) Call(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--mew-mew", MewMew, "--actor", actor,
            "--github-cli", HostCli, "--gitlab-cli", HostCli, "--json", .. args], output, error);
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

    /// <summary>A registered ticket with an instruction.</summary>
    private string Ticket(string title = "bridge target") =>
        Ok("operator", "register", "--title", title, "--instruction", "instruction.md")
            .GetProperty("id").GetString()!;

    /// <summary>The calls the host CLI stub received.</summary>
    private string[][] HostCalls() =>
        File.Exists(Path.Combine(root, "host-calls.jsonl"))
            ? File.ReadAllLines(Path.Combine(root, "host-calls.jsonl"))
                .Where(line => line.Length > 0)
                .Select(line => JsonSerializer.Deserialize<string[]>(line)!)
                .ToArray()
            : [];

    [Fact(DisplayName = "ISSUE-BRIDGE-2/1: publishing hands the instruction over and registers the bridge reference")]
    public void PublishingRegistersTheBridgeReference()
    {
        var id = Ticket();
        var published = Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");

        Assert.Equal(id, published.GetProperty("ticket_id").GetString());
        Assert.Equal("github", published.GetProperty("service").GetString());
        Assert.Equal("medamap/ohm-kitten", published.GetProperty("repository").GetString());
        Assert.Equal(17, published.GetProperty("number").GetInt32());
        Assert.Equal("https://example.invalid/medamap/ohm-kitten/issues/17", published.GetProperty("url").GetString());
        Assert.Equal("bridge_issue", published.GetProperty("role").GetString());
        Assert.Equal("boss", published.GetProperty("registered_by").GetString());
        Assert.False(published.GetProperty("already_published").GetBoolean());

        // The stub received the ticket's title and the instruction with the marker at its end.
        var call = Assert.Single(HostCalls());
        Assert.Equal("issue", call[0]);
        Assert.Equal("create", call[1]);
        Assert.Equal("medamap/ohm-kitten", call[Array.IndexOf(call, "--repo") + 1]);
        Assert.Equal("bridge target", call[Array.IndexOf(call, "--title") + 1]);
        var body = call[Array.IndexOf(call, "--body") + 1];
        Assert.Contains("Implement the ticket.", body);
        Assert.Contains($"<!-- kk: ticket={id} project=", body);

        // The reference is registered and shows up in the reference list and in show.
        var list = Ok("operator", "ref", "list", id);
        Assert.Equal(1, list.GetArrayLength());
        Assert.Equal("bridge_issue", list[0].GetProperty("role").GetString());
        var shown = Ok("operator", "show", id).GetProperty("external_refs");
        Assert.Equal(1, shown.GetArrayLength());
        Assert.Equal(17, shown[0].GetProperty("number").GetInt32());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/2: the round trip publish → register → show holds")]
    public void TheRoundTripHolds()
    {
        var id = Ticket();
        var published = Ok("boss", "issue", "publish", id, "--host", "gitlab", "--repo", "medamap/ohm-kitten");

        var shown = Ok("operator", "show", id).GetProperty("external_refs");
        var reference = Assert.Single(shown.EnumerateArray());
        Assert.Equal(published.GetProperty("ref_id").GetString(), reference.GetProperty("ref_id").GetString());
        Assert.Equal("gitlab", reference.GetProperty("service").GetString());
        Assert.Equal("medamap/ohm-kitten", reference.GetProperty("repository").GetString());
        Assert.Equal(17, reference.GetProperty("number").GetInt32());

        // The number finds the ticket that carries the reference.
        var found = Ok("operator", "ref", "find", "--service", "gitlab", "--repo", "medamap/ohm-kitten", "--number", "17");
        Assert.Equal(id, Assert.Single(found.EnumerateArray()).GetProperty("ticket").GetProperty("id").GetString());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/3: publishing twice does not publish twice")]
    public void PublishingTwiceDoesNotPublishTwice()
    {
        var id = Ticket();
        var first = Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");
        var second = Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");

        // The second call publishes nothing: the reference that is already there is the answer.
        Assert.Single(HostCalls());
        Assert.False(first.GetProperty("already_published").GetBoolean());
        Assert.True(second.GetProperty("already_published").GetBoolean());
        Assert.Equal(first.GetProperty("ref_id").GetString(), second.GetProperty("ref_id").GetString());
        Assert.Equal(1, Ok("operator", "ref", "list", id).GetArrayLength());
        Assert.Equal(1, Ok("operator", "show", id).GetProperty("external_refs").GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/4: a failing CLI leaves no record behind")]
    public void AFailingCliLeavesNoRecordBehind()
    {
        var id = Ticket();
        File.WriteAllText(Path.Combine(root, "fail-host"), "fail");

        var failure = Call("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");

        Assert.Equal(1, failure.Code);
        Assert.Contains("42", failure.Json.GetProperty("message").GetString());
        // No Issue was registered and the ticket's state did not change.
        Assert.Equal(0, Ok("operator", "ref", "list", id).GetArrayLength());
        Assert.Equal(0, Ok("operator", "show", id).GetProperty("external_refs").GetArrayLength());

        // The publication can be retried once the host works again.
        File.Delete(Path.Combine(root, "fail-host"));
        var published = Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");
        Assert.False(published.GetProperty("already_published").GetBoolean());
        Assert.Equal(1, Ok("operator", "ref", "list", id).GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/5: the assignee is passed on to the host CLI")]
    public void TheAssigneeIsPassedOnToTheHostCli()
    {
        var id = Ticket();
        Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten", "--assign", "devin");

        var call = Assert.Single(HostCalls());
        Assert.Equal("devin", call[Array.IndexOf(call, "--assignee") + 1]);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/6: an unknown host, an unknown ticket and a missing repository are refused")]
    public void AnUnknownHostAnUnknownTicketAndAMissingRepositoryAreRefused()
    {
        var id = Ticket();
        Fails("boss", "issue", "publish", id, "--host", "gitea", "--repo", "medamap/ohm-kitten");
        Fails("boss", "issue", "publish", "KKT-9999", "--host", "github", "--repo", "medamap/ohm-kitten");
        Fails("boss", "issue", "publish", id, "--host", "github", "--repo", "  ");

        // Nothing was published and nothing was recorded.
        Assert.Empty(HostCalls());
        Assert.Equal(0, Ok("operator", "ref", "list", id).GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/7: publishing never changes the ticket's state")]
    public void PublishingNeverChangesTheTicketState()
    {
        var id = Ticket();
        var before = Ok("operator", "show", id).GetProperty("ticket").GetProperty("status").GetString();
        Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");
        var after = Ok("operator", "show", id).GetProperty("ticket").GetProperty("status").GetString();
        Assert.Equal(before, after);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/8: a ticket without an instruction is refused")]
    public void ATicketWithoutAnInstructionIsRefused()
    {
        var id = Ok("operator", "register", "--title", "no instruction").GetProperty("id").GetString()!;

        Fails("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");

        Assert.Empty(HostCalls());
        Assert.Equal(0, Ok("operator", "ref", "list", id).GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-2/9: the marker names the project of the root marker")]
    public void TheMarkerNamesTheProjectOfTheRootMarker()
    {
        var id = Ticket();
        // The root marker (.meowverse/project.json) is the canonical identity of the project.
        var marker = Path.Combine(root, ".meowverse");
        Directory.CreateDirectory(marker);
        File.WriteAllText(Path.Combine(marker, "project.json"),
            "{\"project_id\":\"33333333-4444-5555-8666-777777777777\"}");

        Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");

        var call = Assert.Single(HostCalls());
        var body = call[Array.IndexOf(call, "--body") + 1];
        Assert.Contains("<!-- kk: ticket=" + id + " project=33333333-4444-5555-8666-777777777777 -->", body);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }
}
