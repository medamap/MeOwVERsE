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

/// <summary>ISSUE-BRIDGE-3: kk issue sync reads the state of the Issue and of the pull／merge
/// requests back and reflects it into the staging area. The kk ticket stays the source of truth:
/// the sync never changes its state.</summary>
public sealed class IssueSyncCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-mct0077-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, "MewMew");
    private string Staging => Path.Combine(root, "MewMew", "Staging");
    private string HostCli => Path.Combine(root, "fake-host");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();

    public IssueSyncCliTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(MewMew);
        File.WriteAllText(Path.Combine(MewMew, "instruction.md"), "Implement the ticket.\nDo it well.");
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        var now = DateTimeOffset.UtcNow;
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, now, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Manual, now, state: ActorState.Active));
        // The stub of the host CLI: it answers with the state the test wrote into host-state.json.
        File.WriteAllText(HostCli, """
            #!/usr/bin/env python3
            import sys,json,pathlib
            p=pathlib.Path.cwd()
            a=sys.argv[1:]
            with (p/'host-calls.jsonl').open('a') as f: f.write(json.dumps(a)+'\n')
            state=json.loads((p/'host-state.json').read_text())
            number=a[a.index('view')+1] if 'view' in a else '0'
            if str(state.get('fail_number',''))==number:
                print('fake host failure',file=sys.stderr)
                sys.exit(42)
            if a[0]=='issue' and a[1]=='view':
                print(json.dumps({'state':state.get('issue_state','OPEN'),'url':'https://example.invalid/medamap/ohm-kitten/issues/17'}))
            elif a[0]=='pr':
                print(json.dumps(state.get('pull_requests',[])))
            else:
                print(json.dumps([]))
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

    /// <summary>A ticket that carries a bridge_issue reference.</summary>
    private string BridgedTicket(string repository = "medamap/ohm-kitten", int number = 17)
    {
        var id = Ticket();
        Ok("operator", "ref", "add", id, "--service", "github", "--repo", repository, "--number", number.ToString(),
            "--url", $"https://example.invalid/{repository}/issues/{number}", "--role", "bridge_issue");
        return id;
    }

    /// <summary>The state the host CLI stub reports.</summary>
    private void HostState(object state) => File.WriteAllText(Path.Combine(root, "host-state.json"), JsonSerializer.Serialize(state));

    /// <summary>The snapshot the sync wrote.</summary>
    private JsonElement Snapshot(string ticketId)
    {
        var path = Path.Combine(Staging, ticketId, "issue-sync.json");
        Assert.True(File.Exists(path), "no snapshot was written");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    /// <summary>The lines of the log the sync appended.</summary>
    private string[] LogLines(string ticketId)
    {
        var path = Path.Combine(Staging, ticketId, "issue-sync-log.jsonl");
        return File.Exists(path)
            ? File.ReadAllLines(path).Where(line => line.Length > 0).ToArray()
            : [];
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/1: the sync writes the snapshot and the log line")]
    public void TheSyncWritesTheSnapshotAndTheLogLine()
    {
        var id = BridgedTicket();
        HostState(new { issue_state = "OPEN", pull_requests = Array.Empty<object>() });

        var outcome = Ok("boss", "issue", "sync", id);

        Assert.True(outcome.GetProperty("ok").GetBoolean());
        Assert.Equal("published", outcome.GetProperty("bridge_state").GetString());
        var snapshot = Snapshot(id);
        Assert.Equal(id, snapshot.GetProperty("ticket_id").GetString());
        Assert.Equal("published", snapshot.GetProperty("bridge_state").GetString());
        Assert.Equal("github", snapshot.GetProperty("service").GetString());
        Assert.Equal("medamap/ohm-kitten", snapshot.GetProperty("repository").GetString());
        Assert.Equal(17, snapshot.GetProperty("issue_number").GetInt32());
        Assert.Equal("open", snapshot.GetProperty("issue_state").GetString());
        Assert.Equal(0, snapshot.GetProperty("pull_requests").GetArrayLength());
        Assert.Single(LogLines(id));
    }

    [Theory(DisplayName = "ISSUE-BRIDGE-3/2: the state of the pull request decides the bridge state")]
    [InlineData("OPEN", false, "in-review")]
    [InlineData("OPEN", true, "working")]
    [InlineData("MERGED", false, "delivered")]
    [InlineData("CLOSED", false, "returned")]
    public void TheStateOfThePullRequestDecidesTheBridgeState(string state, bool draft, string expected)
    {
        var id = BridgedTicket();
        HostState(new
        {
            issue_state = "OPEN",
            pull_requests = new[]
            {
                new { number = 2, url = "https://example.invalid/pull/2", state, isDraft = draft,
                      title = "Fixes #17", body = "Closes #17" }
            }
        });

        var outcome = Ok("boss", "issue", "sync", id);

        Assert.Equal(expected, outcome.GetProperty("bridge_state").GetString());
        Assert.Equal(expected, Snapshot(id).GetProperty("bridge_state").GetString());
        var review = Assert.Single(Snapshot(id).GetProperty("pull_requests").EnumerateArray());
        Assert.Equal(2, review.GetProperty("number").GetInt32());
        Assert.Equal("https://example.invalid/pull/2", review.GetProperty("url").GetString());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/3: a closed Issue detaches the bridge")]
    public void AClosedIssueDetachesTheBridge()
    {
        var id = BridgedTicket();
        HostState(new { issue_state = "CLOSED", pull_requests = Array.Empty<object>() });

        var outcome = Ok("boss", "issue", "sync", id);

        Assert.Equal("detached", outcome.GetProperty("bridge_state").GetString());
        Assert.Equal("detached", Snapshot(id).GetProperty("bridge_state").GetString());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/3b: a merged pull request delivers before the Issue state is looked at")]
    public void AMergedPullRequestDeliversBeforeTheIssueStateIsLookedAt()
    {
        var id = BridgedTicket();
        // The Issue was closed after the work was merged: the bridge has delivered.
        HostState(new
        {
            issue_state = "CLOSED",
            pull_requests = new[]
            {
                new { number = 2, url = "https://example.invalid/pull/2", state = "MERGED", isDraft = false,
                      title = "Fixes #17", body = "Closes #17" }
            }
        });

        var outcome = Ok("boss", "issue", "sync", id);

        Assert.Equal("delivered", outcome.GetProperty("bridge_state").GetString());
        Assert.Equal("delivered", Snapshot(id).GetProperty("bridge_state").GetString());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/4: two syncs leave two log lines and the latest snapshot")]
    public void TwoSyncsLeaveTwoLogLinesAndTheLatestSnapshot()
    {
        var id = BridgedTicket();
        HostState(new { issue_state = "OPEN", pull_requests = Array.Empty<object>() });
        Ok("boss", "issue", "sync", id);
        HostState(new
        {
            issue_state = "OPEN",
            pull_requests = new[]
            {
                new { number = 2, url = "https://example.invalid/pull/2", state = "MERGED", isDraft = false,
                      title = "Fixes #17", body = "Closes #17" }
            }
        });
        Ok("boss", "issue", "sync", id);

        Assert.Equal(2, LogLines(id).Length);
        // The snapshot is the latest one: it is overwritten, not appended.
        Assert.Equal("delivered", Snapshot(id).GetProperty("bridge_state").GetString());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/5: the round over every bridged ticket goes on after a failure")]
    public void TheRoundGoesOnAfterAFailure()
    {
        var first = BridgedTicket();
        var second = BridgedTicket(number: 18);
        // The host fails while it is asked about the first Issue.
        HostState(new { issue_state = "OPEN", fail_number = 17, pull_requests = Array.Empty<object>() });

        var result = Call("boss", "issue", "sync", "--all");

        // The round did not stop: the outcome of every ticket is reported.
        Assert.Equal(2, result.Json.GetArrayLength());
        var failedOutcome = result.Json.EnumerateArray().Single(outcome => !outcome.GetProperty("ok").GetBoolean());
        var okOutcome = result.Json.EnumerateArray().Single(outcome => outcome.GetProperty("ok").GetBoolean());
        Assert.Equal(first, failedOutcome.GetProperty("ticket_id").GetString());
        Assert.Contains("42", failedOutcome.GetProperty("reason").GetString());
        Assert.Equal(second, okOutcome.GetProperty("ticket_id").GetString());
        // The failure carries its reason in its own log line.
        var failed = Assert.Single(LogLines(first));
        using var failedLine = JsonDocument.Parse(failed);
        Assert.False(failedLine.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("42", failedLine.RootElement.GetProperty("reason").GetString());
        // The other ticket still got its files.
        Assert.True(File.Exists(Path.Combine(Staging, second, "issue-sync.json")));
        // The round itself reports the failure in its exit code.
        Assert.Equal(1, result.Code);
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/9: a failing host ends the command with a non-zero code and a reason")]
    public void AFailingHostEndsTheCommandWithANonZeroCodeAndAReason()
    {
        var id = BridgedTicket();
        HostState(new { issue_state = "OPEN", fail_number = 17, pull_requests = Array.Empty<object>() });

        var result = Call("boss", "issue", "sync", id);

        Assert.Equal(1, result.Code);
        Assert.False(result.Json.GetProperty("ok").GetBoolean());
        Assert.Contains("42", result.Json.GetProperty("reason").GetString());
        // The failure is recorded in the log line, and no snapshot is left behind.
        var failed = Assert.Single(LogLines(id));
        using var failedLine = JsonDocument.Parse(failed);
        Assert.False(failedLine.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("42", failedLine.RootElement.GetProperty("reason").GetString());
        Assert.False(File.Exists(Path.Combine(Staging, id, "issue-sync.json")));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/6: the sync never changes the ticket's state")]
    public void TheSyncNeverChangesTheTicketState()
    {
        var id = BridgedTicket();
        HostState(new { issue_state = "OPEN", pull_requests = Array.Empty<object>() });
        var before = Ok("operator", "show", id).GetProperty("ticket").GetProperty("status").GetString();

        Ok("boss", "issue", "sync", id);

        var after = Ok("operator", "show", id).GetProperty("ticket").GetProperty("status").GetString();
        Assert.Equal(before, after);
        // No verdict and no acceptance was written either.
        var shown = Ok("operator", "show", id);
        Assert.Equal(0, shown.GetProperty("verdicts").GetArrayLength());
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/7: a ticket without a bridge reference is unpublished")]
    public void ATicketWithoutABridgeReferenceIsUnpublished()
    {
        var id = Ticket();

        var outcome = Ok("boss", "issue", "sync", id);

        Assert.Equal("unpublished", outcome.GetProperty("bridge_state").GetString());
        Assert.Equal("unpublished", Snapshot(id).GetProperty("bridge_state").GetString());
        Assert.Single(LogLines(id));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/8: an unknown ticket is refused")]
    public void AnUnknownTicketIsRefused()
    {
        var failure = Call("boss", "issue", "sync", "KKT-9999");

        Assert.Equal(1, failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Json.GetProperty("message").GetString()));
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }
}
