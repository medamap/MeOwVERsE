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

public sealed class VcsCliTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kkt0501-" + Guid.NewGuid().ToString("N"));
    private readonly string db;
    private readonly string hostCli;
    private readonly string connection;
    public VcsCliTests()
    {
        Directory.CreateDirectory(directory);
        db = Path.Combine(directory, "project.db");
        connection = new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString();
        var services = new ServiceCollection();
        services.AddTicketingSqlite(connection).AddRegistrySqlite(connection);
        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<RegistryService>();
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("worker"), "Worker", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active));
        Git("init", "-b", "main");
        Git("config", "user.email", "test@example.invalid");
        Git("config", "user.name", "VCS test");
        Git("commit", "--allow-empty", "-m", "initial");
        Git("branch", "milestone/DM5");
        Git("init", "--bare", Path.Combine(directory, "origin.git"));
        Git("remote", "add", "origin", Path.Combine(directory, "origin.git"));
        hostCli = Path.Combine(directory, "fake-host");
        File.WriteAllText(hostCli, """
            #!/usr/bin/env python3
            import sys,json,pathlib,subprocess,sqlite3
            p=pathlib.Path.cwd()
            a=sys.argv[1:]
            with (p/'host-calls.jsonl').open('a') as f: f.write(json.dumps(a)+'\n')
            assert a[0] in ('pr','mr')
            def git(*args): return subprocess.check_output(['git',*args],text=True).strip()
            def value(name): return a[a.index(name)+1]
            if (p/'fail-host').exists():
                print('fake host failure',file=sys.stderr)
                sys.exit(42)
            if a[1]=='create':
                branch=value('--head' if a[0]=='pr' else '--source-branch')
                base=value('--base' if a[0]=='pr' else '--target-branch')
                assert value('--title')=='A title; $(touch INJECTION)'
                assert value('--body' if a[0]=='pr' else '--description')=='body\nsecond line'
                assert '--yes' in a and '--push=false' in a if a[0]=='mr' else True
                state={'branch':branch,'base':base,'merged':False}
                (p/'review.json').write_text(json.dumps(state))
                print('https://example.invalid/project/'+('pull/1' if a[0]=='pr' else '-/merge_requests/1'))
            elif a[1] in ('view','merge'):
                state=json.loads((p/'review.json').read_text())
                if a[1]=='merge':
                    assert ('--merge' if a[0]=='pr' else '--yes') in a
                    # Verify the start and approval were COMMITTED before the child process runs.
                    con=sqlite3.connect(p/'project.db')
                    row=con.execute("select payload_json from events where event_kind='vcs_operation_started' order by rowid desc limit 1").fetchone()
                    evidence=json.loads(row[0])
                    assert evidence['Vcs']['Operation']=='merge'
                    assert evidence['AuthorizationRef'] and evidence['ApprovedBy']=='boss'
                    assert con.execute('select consumed_at from vcs_authorizations where authorization_id=?',(evidence['AuthorizationRef'],)).fetchone()[0]
                    git('checkout',state['base'])
                    git('merge','--no-ff','--no-edit',state['branch'])
                    state['merged']=True
                    (p/'review.json').write_text(json.dumps(state))
                else:
                    assert a[3:]==(['--json','url,state,mergedAt,headRefOid'] if a[0]=='pr' else ['--output','json'])
                merged='2026-11-13T01:02:03Z' if state['merged'] else None
                sha=git('rev-parse',state['branch'])
                if a[0]=='pr': print(json.dumps({'url':'https://example.invalid/project/pull/1','state':'MERGED' if merged else 'OPEN','mergedAt':merged,'headRefOid':sha}))
                else: print(json.dumps({'web_url':'https://example.invalid/project/-/merge_requests/1','state':'merged' if merged else 'opened','merged_at':merged,'sha':sha}))
            else: raise AssertionError(a)
            """);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(hostCli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Ok("milestone", "strategy");
        Ok("milestone", "create", "DM5", "--name", "Development 5");
    }
    private string Git(params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30000));
        Assert.True(process.ExitCode == 0, error.GetAwaiter().GetResult());
        return output.GetAwaiter().GetResult().Trim();
    }
    private (int Code, JsonElement Json) Call(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", db, "--actor", actor, "--workspace", directory,
            "--github-cli", hostCli, "--gitlab-cli", hostCli, "--json", .. args], output, error);
        Assert.Equal("", error.ToString());
        using var document = JsonDocument.Parse(output.ToString());
        return (code, document.RootElement.Clone());
    }
    private JsonElement Ok(params string[] args)
    {
        var result = Call("boss", args);
        Assert.True(result.Code == 0, result.Json.ToString());
        return result.Json;
    }
    [Fact]
    public void MilestoneNoteCommandPersistsProgressFieldsInListJsonAndEventHistory()
    {
        var initial = Assert.Single(Ok("milestone", "list").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, initial.GetProperty("progress_note").ValueKind);
        var updated = Ok("milestone", "note", "DM5", "  Display work is nearly done.  ");
        Assert.Equal("Display work is nearly done.", updated.GetProperty("progress_note").GetString());
        Assert.Equal("boss", updated.GetProperty("progress_note_by").GetString());
        Assert.True(updated.GetProperty("progress_note_at").TryGetDateTimeOffset(out _));
        var listed = Assert.Single(Ok("milestone", "list").EnumerateArray());
        Assert.Equal(updated.GetRawText(), listed.GetRawText());
        Ok("milestone", "note", "DM5", "Only Vulkan remains.");
        Assert.Equal("Only Vulkan remains.", Assert.Single(Ok("milestone", "list").EnumerateArray()).GetProperty("progress_note").GetString());
        var services = new ServiceCollection();
        services.AddTicketingSqlite(connection);
        using var provider = services.BuildServiceProvider();
        var history = provider.GetRequiredService<ITicketEventStore>().GetAll()
            .Where(e => e.EventKind == TicketEventKind.MilestoneProgressNoteUpdated).ToArray();
        Assert.Equal(new[] { "Display work is nearly done.", "Only Vulkan remains." }, history.Select(e => e.Guidance!.Body));
    }
    private string Branch(string host = "github")
    {
        var ticket = Ok("register", "--title", "VCS", "--milestone", "DM5").GetProperty("id").GetString()!;
        return Ok("vcs", "branch", ticket, "--host", host, "--branch", "ticket/" + ticket, "--base-branch", "milestone/DM5").GetProperty("link_id").GetString()!;
    }
    private string Grant(string link, string operation) => Ok("vcs", "approve", link, "--operation", operation, "--reason", "Boss milestone approval").GetProperty("authorization_id").GetString()!;
    private JsonElement Create(string link) => Ok("vcs", "create", link, "--title", "A title; $(touch INJECTION)", "--body", "body\nsecond line");
    private void Sql(string sql)
    {
        using var connection = new SqliteConnection(this.connection);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Theory(DisplayName = "T-E2E09: local milestone → branch → approved push → PR/MR → approved merge → durable history")]
    [InlineData("github", "PR", "pr")]
    [InlineData("gitlab", "MR", "mr")]
    public void FullWorkflow(string host, string term, string hostTerm)
    {
        var link = Branch(host);
        Git("checkout", "ticket/KKT-0001");
        Git("commit", "--allow-empty", "-m", "ticket work");
        var head = Git("rev-parse", "HEAD");
        Ok("vcs", "push", link, "--auth", Grant(link, "push"));
        Assert.Equal(head, Git("--git-dir=origin.git", "rev-parse", "refs/heads/ticket/KKT-0001"));
        var created = Create(link);
        Assert.Equal(term, created.GetProperty("review_term").GetString());
        Assert.Equal("open", created.GetProperty("pr_state").GetString());
        Assert.Equal(1, Call("worker", "vcs", "merge", link).Code);
        Assert.DoesNotContain("merge", File.ReadAllText(Path.Combine(directory, "host-calls.jsonl")).Split('\n').Where(x => x.Length > 0).Select(x => JsonSerializer.Deserialize<string[]>(x)![1]));
        var auth = Grant(link, "merge");
        var merged = Call("worker", "vcs", "merge", link, "--auth", auth);
        Assert.True(merged.Code == 0, merged.Json.ToString());
        Assert.Equal("merged", merged.Json.GetProperty("pr_state").GetString());
        Assert.Equal(DateTimeOffset.Parse("2026-11-13T01:02:03Z"), merged.Json.GetProperty("merged_at").GetDateTimeOffset());
        Assert.Equal(head, Git("rev-parse", "milestone/DM5^2"));
        Assert.Equal(1, Call("worker", "vcs", "merge", link, "--auth", auth).Code);
        Assert.Equal("merged", Ok("vcs", "status", link).GetProperty("pr_state").GetString());
        Assert.All(File.ReadAllLines(Path.Combine(directory, "host-calls.jsonl")), line => Assert.Equal(hostTerm, JsonSerializer.Deserialize<string[]>(line)![0]));
        var detail = Ok("show", "KKT-0001");
        Assert.Single(detail.GetProperty("vcs_links").EnumerateArray());
        var events = detail.GetProperty("events").EnumerateArray().ToArray();
        var completed = events.Where(e => e.GetProperty("event_kind").GetString() == "vcs_operation_completed").ToArray();
        Assert.Equal(new[] { "branch", "push", "create", "merge", "status" }, completed.Select(e => e.GetProperty("vcs").GetProperty("operation").GetString()));
        Assert.Contains(completed, e => e.GetProperty("vcs").GetProperty("commit_ref").GetString() == head);
        var merge = completed.Single(e => e.GetProperty("vcs").GetProperty("operation").GetString() == "merge");
        Assert.Equal(auth, merge.GetProperty("authorization_ref").GetString());
        Assert.Equal("boss", merge.GetProperty("approved_by").GetProperty("value").GetString());
        Assert.False(File.Exists(Path.Combine(directory, "INJECTION")));
    }

    [Fact]
    public void StrategyIsRequiredBeforeGitAndWizardRetainsVersionAndBossDecision()
    {
        var ticket = Ok("register", "--title", "guard", "--milestone", "DM5").GetProperty("id").GetString()!;
        Sql("DELETE FROM branch_strategy");
        var denied = Call("boss", "vcs", "branch", ticket, "--host", "github", "--branch", "ticket/" + ticket, "--base-branch", "milestone/DM5");
        Assert.Equal(1, denied.Code);
        Assert.Contains("strategy", denied.Json.GetProperty("message").GetString());
        Assert.Equal("", Git("branch", "--list", "ticket/" + ticket));
        Ok("milestone", "strategy");
        Ok("milestone", "assign", "DM5", "--ticket", ticket);
        Assert.Single(Ok("milestone", "tickets", "DM5").EnumerateArray());
        var pending = Ok("wizard", "list", "--missing");
        var id = pending.EnumerateArray().First().GetProperty("id").GetString()!;
        var shown = Ok("wizard", "show", id);
        var presentation = shown.GetProperty("event_id").GetString()!;
        Assert.Equal("1", shown.GetProperty("guidance").GetProperty("template_version").GetString());
        Assert.Equal(1, Call("worker", "wizard", "complete", presentation, "--result", "checked", "--decision", "approved").Code);
        var completed = Ok("wizard", "complete", presentation, "--result", "checked", "--decision", "approved");
        Assert.Equal("approved", completed.GetProperty("guidance").GetProperty("boss_decision").GetString());
        Assert.DoesNotContain(Ok("wizard", "list", "--missing").EnumerateArray(), j => j.GetProperty("id").GetString() == id);
        Ok("milestone", "close", "DM5");
        Assert.Contains(Ok("wizard", "list", "--missing").EnumerateArray(), j => j.GetProperty("kind").GetString() == "milestone_end");
    }

    [Fact]
    public void ApprovalScopeAndBossAreEnforcedBeforeSideEffects()
    {
        var link = Branch();
        var other = Branch();
        Assert.Equal(1, Call("worker", "vcs", "approve", link, "--operation", "push", "--reason", "forged").Code);
        Assert.Equal(1, Call("boss", "vcs", "push", link).Code);
        Assert.Equal(1, Call("boss", "vcs", "push", link, "--auth", "forged").Code);
        Assert.Equal(1, Call("boss", "vcs", "push", link, "--auth", Grant(other, "push")).Code);
        Assert.Equal(1, Call("boss", "vcs", "push", link, "--auth", Grant(link, "merge")).Code);
        var auth = Grant(link, "push");
        Sql($"UPDATE vcs_authorizations SET revoked_at='2026-01-01' WHERE authorization_id='{auth}'");
        Assert.Equal(1, Call("worker", "vcs", "push", link, "--auth", auth).Code);
        auth = Grant(link, "push");
        Sql($"UPDATE vcs_authorizations SET expires_at='2026-01-01' WHERE authorization_id='{auth}'");
        Assert.Equal(1, Call("worker", "vcs", "push", link, "--auth", auth).Code);
        auth = Grant(link, "push");
        Assert.Equal(1, Call("worker", "--workspace", Path.GetTempPath(), "vcs", "push", link, "--auth", auth).Code);
        Sql("UPDATE actors SET state='disabled' WHERE actor_id='boss'");
        Assert.Equal(1, Call("worker", "vcs", "push", link, "--auth", auth).Code);
        Assert.Equal("", Git("--git-dir=origin.git", "for-each-ref", "--format=%(refname)"));
    }

    [Fact]
    public void FailuresRetainAuditWithoutFabricatingSuccess()
    {
        var link = Branch();
        File.WriteAllText(Path.Combine(directory, "fail-host"), "fail");
        var failure = Call("worker", "vcs", "create", link, "--title", "failure");
        Assert.Equal(1, failure.Code);
        Assert.Contains("42", failure.Json.GetProperty("message").GetString());
        var detail = Ok("show", "KKT-0001");
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("vcs_links")[0].GetProperty("pr_url").ValueKind);
        Assert.Equal("vcs_operation_failed", detail.GetProperty("events").EnumerateArray().Last().GetProperty("event_kind").GetString());
        File.Delete(Path.Combine(directory, "fail-host"));
        Create(link);
        Git("remote", "set-url", "origin", Path.Combine(directory, "missing.git"));
        var auth = Grant(link, "push");
        Assert.Equal(1, Call("worker", "vcs", "push", link, "--auth", auth).Code);
        Assert.Equal(1, Call("worker", "vcs", "push", link, "--auth", auth).Code);
        Assert.Equal("open", Ok("vcs", "list", "KKT-0001")[0].GetProperty("pr_state").GetString());
    }

    [Fact]
    public void UnresolvedIntentAndInvalidBranchesCannotExecute()
    {
        var ticket = Ok("register", "--title", "invalid").GetProperty("id").GetString()!;
        Assert.Equal(1, Call("boss", "vcs", "branch", ticket, "--host", "other", "--branch", "x", "--base-branch", "main").Code);
        Assert.Equal(1, Call("boss", "vcs", "branch", ticket, "--host", "github", "--branch", "invalid..branch", "--base-branch", "main").Code);
        var link = Branch();
        Create(link);
        Sql("UPDATE events SET event_kind='vcs_operation_started' WHERE event_kind='vcs_operation_completed' AND json_extract(payload_json,'$.Vcs.Operation')='create'");
        var calls = File.ReadAllText(Path.Combine(directory, "host-calls.jsonl"));
        var result = Call("boss", "vcs", "status", link);
        Assert.Equal(1, result.Code);
        Assert.Contains("pending", result.Json.GetProperty("message").GetString());
        Assert.Equal(calls, File.ReadAllText(Path.Combine(directory, "host-calls.jsonl")));
    }
    public void Dispose() => Directory.Delete(directory, true);
}
