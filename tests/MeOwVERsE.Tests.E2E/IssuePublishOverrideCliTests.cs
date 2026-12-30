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

/// <summary>ISSUE-BRIDGE-4: kk issue publish may publish a title and a body of its own. The
/// override file sits next to the instruction; without it the publication is unchanged, and an
/// override without a title line publishes nothing and records nothing.</summary>
public sealed class IssuePublishOverrideCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-mct0079-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string HostCli => Path.Combine(root, "fake-host");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();

    public IssuePublishOverrideCliTests()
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
            assert a[0]=='issue' and a[1]=='create', a
            def value(name): return a[a.index(name)+1]
            github='--body' in a
            body=value('--body') if github else value('--description')
            (p/'published.json').write_text(json.dumps({'title':value('--title'),'body':body,'args':a}))
            print('https://example.invalid/'+value('--repo')+('/issues/17' if github else '/-/issues/17'))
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

    /// <summary>Writes the override file that belongs to the instruction.</summary>
    private void Override(string content, string name = "instruction.issue.md") =>
        File.WriteAllText(Path.Combine(MewMew, name), content);

    [Fact(DisplayName = "ISSUE-BRIDGE-4/1: the override file gives the Issue its title and its body")]
    public void TheOverrideFileGivesTheIssueItsTitleAndItsBody()
    {
        var id = Ticket();
        Override("# Approved title\n\nThe approved wording.\nSecond line.\n");

        var published = Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");

        // The host received the title and the body of the override file.
        var call = Assert.Single(HostCalls());
        Assert.Equal("Approved title", call[Array.IndexOf(call, "--title") + 1]);
        var body = call[Array.IndexOf(call, "--body") + 1];
        Assert.Contains("The approved wording.", body);
        Assert.Contains("Second line.", body);
        // The instruction is not the body any more and the marker is still at the end.
        Assert.DoesNotContain("Implement the ticket.", body);
        Assert.Contains($"<!-- kk: ticket={id} project=", body);
        Assert.EndsWith("-->", body.TrimEnd());

        // The Issue is registered as a bridge_issue reference.
        Assert.Equal(17, published.GetProperty("number").GetInt32());
        var list = Ok("operator", "ref", "list", id);
        Assert.Equal(1, list.GetArrayLength());
        Assert.Equal("bridge_issue", list[0].GetProperty("role").GetString());
        var shown = Ok("operator", "show", id).GetProperty("external_refs");
        Assert.Equal(1, shown.GetArrayLength());
        Assert.Equal(17, shown[0].GetProperty("number").GetInt32());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/2: without the override file the publication is unchanged")]
    public void WithoutTheOverrideFileThePublicationIsUnchanged()
    {
        var id = Ticket();

        Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");

        var call = Assert.Single(HostCalls());
        Assert.Equal("bridge target", call[Array.IndexOf(call, "--title") + 1]);
        var body = call[Array.IndexOf(call, "--body") + 1];
        Assert.Contains("Implement the ticket.", body);
        Assert.Contains($"<!-- kk: ticket={id} project=", body);
        Assert.Equal(1, Ok("operator", "ref", "list", id).GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/3: an override without a title line publishes nothing and records nothing")]
    public void AnOverrideWithoutATitleLinePublishesNothing()
    {
        var id = Ticket();
        Override("\n   \n");

        var failure = Call("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");

        Assert.Equal(1, failure.Code);
        var message = failure.Json.GetProperty("message").GetString()!;
        Assert.Contains("title", message);
        Assert.Contains("instruction.issue.md", message);
        // Nothing was published and nothing was recorded.
        Assert.Empty(HostCalls());
        Assert.Equal(0, Ok("operator", "ref", "list", id).GetArrayLength());
        Assert.Equal(0, Ok("operator", "show", id).GetProperty("external_refs").GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-4/4: the override file may also carry the instruction's own name")]
    public void TheOverrideFileMayAlsoCarryTheInstructionName()
    {
        var id = Ticket();
        Override("Approved title\nBody.\n", "instruction.md.issue.md");

        Ok("boss", "issue", "publish", id, "--host", "github", "--repo", "medamap/ohm-kitten");

        var call = Assert.Single(HostCalls());
        Assert.Equal("Approved title", call[Array.IndexOf(call, "--title") + 1]);
        Assert.Contains("Body.", call[Array.IndexOf(call, "--body") + 1]);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }
}
