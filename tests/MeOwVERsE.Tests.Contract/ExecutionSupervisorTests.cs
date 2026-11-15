using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class ExecutionSupervisorTests
{
    private static readonly ActorId Worker = new("fake-worker");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task SystemActorCannotSpawnAndAdmissionDoesNotWrite()
    {
        await using var env = await Environment.Create();
        var ticket = env.Ready();
        var before = env.Dump();
        var result = await env.Supervisor.StartExecution(ticket, SystemActors.ZipDeKure, env.Request(ticket));
        Assert.False(result.Succeeded);
        Assert.Equal("actor_unavailable", result.Error!.Code);
        Assert.Equal(before, env.Dump());
    }

    [Theory(DisplayName = "T-REG01: ID capture failure never starts a ticket")]
    [InlineData("no-session-id")]
    [InlineData("garbled-session-id")]
    public async Task FailedCaptureLeavesReadyWithoutSession(string scenario)
    {
        await using var env = await Environment.Create(scenario);
        var id = env.Ready();
        var result = await env.Start(id);
        Assert.False(result.Succeeded);
        Assert.Equal(ErrorKind.unknown, result.Error!.Kind);
        Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);
        Assert.Empty(env.Sessions.GetByTicket(id));
        Assert.NotNull(env.Ticket(id).BaselineJson);
    }

    [Fact]
    public async Task SuccessRecordsBaselineSessionAndCompletionWithoutProcessing()
    {
        await using var env = await Environment.Create();
        var id = env.Ready();
        var result = await env.Start(id);
        Assert.True(result.Succeeded);
        await result.Completion!.WaitAsync(Timeout);
        Assert.Equal(TicketStatus.InProgress, env.Ticket(id).Status);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        Assert.NotNull(session.EndedAt);
        Assert.Equal(0, session.ExitCode);
        Assert.Null(session.ErrorKind);
        Assert.Equal("spawn", session.Operation);
        Assert.Equal("succeeded", session.Outcome);
        Assert.Equal(1, session.AttemptNo);
        Assert.False(string.IsNullOrWhiteSpace(session.ExternalSessionPk));
        Assert.Equal(CliKind.Fake, session.CliKind);
        Assert.Equal(Worker, session.WorkerActorId);
        Assert.Contains("spawn", session.CaptureProvenance);
        using var baseline = JsonDocument.Parse(env.Ticket(id).BaselineJson!);
        Assert.Equal((await env.Git("rev-parse", "HEAD")).Trim(), baseline.RootElement.GetProperty("head").GetString());
        Assert.True(baseline.RootElement.GetProperty("isRepository").GetBoolean());
        Assert.NotEqual(default, baseline.RootElement.GetProperty("capturedAt").GetDateTimeOffset());
        // Clean status and clean diff each contribute one NUL delimiter.
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(new byte[] { 0, 0 })),
            baseline.RootElement.GetProperty("dirtyHash").GetString());
        using var connection = env.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sessions WHERE ended_at IS NOT NULL AND exit_code=0";
        Assert.Equal(1L, command.ExecuteScalar());
    }

    [Theory]
    [InlineData("quota-after-start", TicketStatus.OnHold, ErrorKind.quota)]
    [InlineData("auth-after-start", TicketStatus.Interrupted, ErrorKind.auth)]
    public async Task FailureCompletionClassifiesAndTransitionsOnce(string scenario, TicketStatus status, ErrorKind error)
    {
        await using var env = await Environment.Create(scenario);
        var id = env.Ready();
        var result = await env.Start(id);
        Assert.True(result.Succeeded);
        await result.Completion!.WaitAsync(Timeout);
        Assert.Equal(status, env.Ticket(id).Status);
        Assert.Equal(error, Assert.Single(env.Sessions.GetByTicket(id)).ErrorKind);
        Assert.Equal("failed", Assert.Single(env.Sessions.GetByTicket(id)).Outcome);
        Assert.Equal(error.ToString(), env.Events.GetAll().Last().Reason);
        Assert.Equal(1, env.Adapter.SpawnCalls);
        Assert.Equal(0, env.Adapter.ResumeCalls);
        if (status == TicketStatus.OnHold) Assert.Equal(TicketStatus.InProgress, env.Ticket(id).PreviousStatus);
    }

    [Theory]
    [InlineData("broken-session-id")]
    [InlineData("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee")]
    public async Task InvalidResumeLeavesEntireDatabaseUnchanged(string externalId)
    {
        await using var env = await Environment.Create();
        var id = env.Ready();
        var started = await env.Start(id);
        await started.Completion!.WaitAsync(Timeout);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Interrupted, Worker, "test interruption").Success);
        env.Execute("UPDATE external_sessions SET external_session_id='" + externalId + "'");
        var before = env.Dump();
        var result = await env.Supervisor.ResumeExecution(id, Worker).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal(before, env.Dump());
        Assert.Equal(TicketStatus.Interrupted, env.Ticket(id).Status);
        Assert.Single(env.Sessions.GetByTicket(id));
    }

    [Fact]
    public async Task ResumeCreatesNewAttemptWithSameExternalIdAndGuardReference()
    {
        await using var env = await Environment.Create("interruptible");
        var id = env.Ready();
        var started = await env.Start(id);
        Assert.True(started.Succeeded);
        Assert.True((await env.Supervisor.InterruptExecution(id).WaitAsync(Timeout)).Succeeded);
        await started.Completion!.WaitAsync(Timeout);
        Assert.Equal(TicketStatus.Interrupted, env.Ticket(id).Status);
        var resumed = await env.Supervisor.ResumeExecution(id, Worker).WaitAsync(Timeout);
        Assert.True(resumed.Succeeded);
        var attempts = env.Sessions.GetByTicket(id);
        Assert.Equal(2, attempts.Count);
        Assert.Equal(attempts[0].ExternalSessionId, attempts[1].ExternalSessionId);
        Assert.NotEqual(attempts[0].SessionId, attempts[1].SessionId);
        Assert.NotNull(attempts[0].EndedAt);
        Assert.NotNull(attempts[0].ExitCode);
        Assert.Null(attempts[1].EndedAt);
        Assert.Contains("resume", attempts[1].CaptureProvenance);
        Assert.Equal(attempts[0].ExternalSessionId, env.Events.GetAll().Last().SessionRef);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded);
        await resumed.Completion!.WaitAsync(Timeout);
        Assert.All(env.Sessions.GetByTicket(id), s => Assert.NotNull(s.EndedAt));
        Assert.False((await env.Supervisor.InterruptExecution(id)).Succeeded);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("disabled")]
    [InlineData("excluded")]
    [InlineData("unprobed")]
    public async Task IneligibleActorCannotStartOrWrite(string mode)
    {
        await using var env = await Environment.Create();
        var id = env.Ready();
        var actor = Worker;
        if (mode == "missing") actor = new("unregistered");
        if (mode == "disabled") env.Registry.SetState(actor, ActorState.Disabled);
        if (mode == "excluded") env.Registry.SetState(actor, ActorState.Excluded);
        if (mode == "unprobed")
        {
            actor = new("unprobed");
            env.Registry.RegisterActor(new(actor, "Manual", ActorKind.Manual, DateTimeOffset.UtcNow,
                cliKind: CliKind.Fake, state: ActorState.Active));
        }
        var before = env.Dump();
        Assert.False((await env.Supervisor.StartExecution(id, actor, env.Request(id))).Succeeded);
        Assert.Equal(before, env.Dump());
        Assert.Equal(0, env.Adapter.SpawnCalls);
    }

    [Fact]
    public async Task ProbeStoresSnapshotAndEnablesExplicitActivation()
    {
        await using var env = await Environment.Create();
        var actor = new ActorId("new-worker");
        env.Registry.RegisterActor(new(actor, "New worker", ActorKind.Cli, DateTimeOffset.UtcNow,
            CliKind.Fake, "fake-cli.sh", "probe"));
        var probe = await env.Supervisor.ProbeActor(actor);
        Assert.Null(probe.Error);
        Assert.Equal(CliKind.Fake, env.Registry.GetActor(actor)!.ProbeSnapshot!.CliKind);
        env.Registry.SetState(actor, ActorState.Active);
        var id = env.Ready();
        var result = await env.Supervisor.StartExecution(id, actor, env.Request(id));
        Assert.True(result.Succeeded);
        await result.Completion!.WaitAsync(Timeout);
    }

    [Fact]
    public async Task DuplicateAdmissionAndConcurrencyLimitAreSerialized()
    {
        await using var env = await Environment.Create("interruptible");
        var first = env.Ready();
        var second = env.Ready();
        var results = await Task.WhenAll(env.Start(first), env.Start(first));
        var started = Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => r.Error?.Code == "ticket_already_running" || r.Error?.Code == "invalid_status");
        var refused = await env.Start(second);
        Assert.Equal("max_concurrency", refused.Error!.Code);
        Assert.Equal(1, env.Adapter.SpawnCalls);
        Assert.True((await env.Supervisor.InterruptExecution(first)).Succeeded);
        await started.Completion!.WaitAsync(Timeout);
    }

    [Fact]
    public async Task UnavailableBaselineAndWrongStatusDoNotLaunchOrWrite()
    {
        await using var env = await Environment.Create();
        var id = env.Ready();
        var before = env.Dump();
        Assert.False((await env.Supervisor.StartExecution(id, Worker,
            env.Request(id) with { WorkingDirectory = Path.Combine(env.Directory, "missing") })).Succeeded);
        Assert.Equal(before, env.Dump());
        Assert.False((await env.Supervisor.ResumeExecution(id, Worker)).Succeeded);
        var fresh = env.Ticketing.RegisterTicket("new", Worker).Value!.Id;
        Assert.False((await env.Start(fresh)).Succeeded);
        Assert.Equal(0, env.Adapter.SpawnCalls);
    }

    [Fact]
    public async Task SessionInsertFailureRollsBackTransitionAndEvents()
    {
        await using var env = await Environment.Create("interruptible");
        var id = env.Ready();
        var events = env.Events.GetAll().Count;
        env.Execute("CREATE TRIGGER fail_session BEFORE INSERT ON session_attempts BEGIN SELECT RAISE(ABORT,'test failure'); END");
        await Assert.ThrowsAsync<SqliteException>(() => env.Start(id));
        Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);
        Assert.Empty(env.Sessions.GetByTicket(id));
        Assert.Equal(events, env.Events.GetAll().Count);
    }

    [Fact]
    public async Task GitBaselineMeasuresDirtyContentStagedChangesAndNonRepositories()
    {
        await using var env = await Environment.Create();
        var capture = new GitBaselineCapture();
        await File.WriteAllTextAsync(Path.Combine(env.Directory, "file.txt"), "dirty one\n");
        var actual = await capture.CaptureAsync(env.Directory);
        using var parsed = JsonDocument.Parse(actual!);
        Assert.Equal((await env.Git("rev-parse", "HEAD")).Trim(), parsed.RootElement.GetProperty("head").GetString());
        var status = await env.Git("status", "--porcelain=v1", "-z", "--untracked-files=all");
        var diff = await env.Git("diff", "HEAD", "--binary", "--no-ext-diff", "--no-textconv");
        using var expected = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var value in new[] { status, diff, "file.txt" })
        { expected.AppendData(Encoding.UTF8.GetBytes(value)); expected.AppendData([0]); }
        expected.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes("dirty one\n")));
        Assert.Equal(Convert.ToHexStringLower(expected.GetHashAndReset()), parsed.RootElement.GetProperty("dirtyHash").GetString());
        await File.WriteAllTextAsync(Path.Combine(env.Directory, "file.txt"), "dirty two\n");
        using var changed = JsonDocument.Parse((await capture.CaptureAsync(env.Directory))!);
        Assert.NotEqual(parsed.RootElement.GetProperty("dirtyHash").GetString(), changed.RootElement.GetProperty("dirtyHash").GetString());
        await env.Git("add", "file.txt");
        using var staged = JsonDocument.Parse((await capture.CaptureAsync(env.Directory))!);
        Assert.NotEqual(changed.RootElement.GetProperty("dirtyHash").GetString(), staged.RootElement.GetProperty("dirtyHash").GetString());
        var nonRepo = Path.Combine(Path.GetTempPath(), "kkt0203-no-git-" + Guid.NewGuid());
        System.IO.Directory.CreateDirectory(nonRepo);
        try { Assert.Null(await capture.CaptureAsync(nonRepo)); }
        finally { System.IO.Directory.Delete(nonRepo, true); }
    }

    [Fact]
    public async Task WorkspaceExclusivityOutlivesSuccessfulProcessExit()
    {
        await using var env = await Environment.Create();
        var first = env.Ready();
        var started = await env.Start(first);
        await started.Completion!.WaitAsync(Timeout);
        var second = env.Ready();
        var blocked = await env.Start(second);
        Assert.Equal("workspace_busy", blocked.Error!.Code);
        Assert.Equal(TicketStatus.Ready, env.Ticket(second).Status);
        Assert.Null(env.Ticket(second).BaselineJson);
        Assert.Equal(1, env.Adapter.SpawnCalls);
    }

    [Fact]
    public async Task SessionsAndBaselineSurviveDatabaseReopenAndActiveDuplicatesAreRejected()
    {
        await using var env = await Environment.Create("interruptible");
        var id = env.Ready();
        var started = await env.Start(id);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        using (var connection = env.Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT baseline_json FROM tickets WHERE ticket_id=$id";
            command.Parameters.AddWithValue("$id", id.Value);
            Assert.Equal(env.Ticket(id).BaselineJson, command.ExecuteScalar());
        }
        Assert.Throws<SqliteException>(() => env.Sessions.Create(session with { SessionId = Guid.NewGuid(),
            ExternalSessionId = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee" }));
        var otherTicket = env.Ready();
        Assert.Throws<SqliteException>(() => env.Sessions.Create(session with { SessionId = Guid.NewGuid(), TicketId = otherTicket }));
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded);
        await started.Completion!.WaitAsync(Timeout);
        using var db = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString);
        var reopened = new SqliteSessionRepository(db);
        Assert.Equal(env.Sessions.Get(session.SessionId), reopened.Get(session.SessionId));
        Assert.Empty(reopened.GetUnfinishedByActor(Worker));
    }

    [Fact(DisplayName = "SI-01/03/14: completion then three explicit resumes retain one body and four attempts")]
    public async Task ThreeResumesRetainBodyAndAppendOrder()
    {
        await using var env = await Environment.Create();
        var id = env.Ready();
        var result = await env.Start(id);
        var firstId = result.Session!.SessionId;
        var bodyBefore = env.Dump("external_sessions");
        for (var i = 0; i < 3; i++)
        {
            await result.Completion!.WaitAsync(Timeout);
            Assert.True(env.Ticketing.Transition(id, TicketStatus.Interrupted, Worker, "resume test").Success);
            result = await env.Supervisor.ResumeExecution(id, Worker);
            Assert.True(result.Succeeded);
        }
        await result.Completion!.WaitAsync(Timeout);
        using var db = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString);
        var history = new SqliteSessionRepository(db).GetByTicket(id);
        Assert.Equal(4, history.Count);
        Assert.Equal(bodyBefore, env.Dump("external_sessions"));
        Assert.Equal(firstId, history[0].SessionId);
        Assert.Equal(4, history.Select(s => s.SessionId).Distinct().Count());
        using var c = env.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM external_sessions"; Assert.Equal(1L, cmd.ExecuteScalar());
        cmd.CommandText = "SELECT group_concat(attempt_no, ',') FROM (SELECT attempt_no FROM session_attempts ORDER BY recorded_order)";
        Assert.Equal("1,2,3,4", cmd.ExecuteScalar());
    }

    [Theory(DisplayName = "SI-04: a new spawn cannot reuse an ended external ID")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SpawnCannotReuseEndedBody(bool sameTicket)
    {
        await using var env = await Environment.Create();
        var id = env.Ready(); var first = await env.Start(id); await first.Completion!.WaitAsync(Timeout);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Processed, Worker).Success);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.InReview, Worker).Success);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Rejected, Worker, "test").Success);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Ready, Worker).Success);
        var target = sameTicket ? id : env.Ready();
        var events = env.Events.GetAll().Count;
        var bodyBefore = env.Dump("external_sessions", "session_attempts");
        env.Adapter.SpawnInvocation = new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh"), "interruptible");
        var second = await env.Start(target);
        Assert.False(second.Succeeded);
        Assert.Equal("external_session_exists", second.Error!.Code);
        Assert.Equal(bodyBefore, env.Dump("external_sessions", "session_attempts"));
        Assert.True((await env.Adapter.LastSpawn!.Completion!.WaitAsync(Timeout)).Interrupted);
        Assert.Equal(TicketStatus.Ready, env.Ticket(target).Status);
        Assert.Single(env.Sessions.GetByTicket(id));
        Assert.Equal(events, env.Events.GetAll().Count);
    }

    [Theory(DisplayName = "SI-09: body, attempt and event insertion failures roll back admission")]
    [InlineData("external_sessions")]
    [InlineData("session_attempts")]
    [InlineData("events")]
    public async Task AdmissionFailureRollsBackBodyAttemptAndNumber(string table)
    {
        await using var env = await Environment.Create("interruptible");
        var id = env.Ready(); var eventCount = env.Events.GetAll().Count;
        env.Execute($"CREATE TRIGGER fail_admission BEFORE INSERT ON {table} BEGIN SELECT RAISE(ABORT,'test'); END");
        await Assert.ThrowsAsync<SqliteException>(() => env.Start(id));
        Assert.Empty(env.Sessions.GetByTicket(id)); Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);
        Assert.Equal(eventCount, env.Events.GetAll().Count);
        using (var c = env.Open()) using (var cmd = c.CreateCommand())
        { cmd.CommandText = "SELECT count(*) FROM external_sessions"; Assert.Equal(0L, cmd.ExecuteScalar()); }
        env.Execute("DROP TRIGGER fail_admission");
        var retry = await env.Start(id); Assert.True(retry.Succeeded); Assert.Equal(1, retry.Session!.AttemptNo);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded); await retry.Completion!.WaitAsync(Timeout);
    }

    [Fact(DisplayName = "SI-09: a failed resume consumes no number and changes no body or signed event")]
    public async Task FailedResumeDoesNotConsumeNumber()
    {
        await using var env = await Environment.Create("interruptible");
        var id = env.Ready(); var first = await env.Start(id);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded); await first.Completion!.WaitAsync(Timeout);
        env.Execute("CREATE TRIGGER fail_resume BEFORE INSERT ON events BEGIN SELECT RAISE(ABORT,'test'); END");
        var before = env.Dump();
        await Assert.ThrowsAsync<SqliteException>(() => env.Supervisor.ResumeExecution(id, Worker));
        Assert.Equal(before, env.Dump());
        env.Execute("DROP TRIGGER fail_resume");
        var retry = await env.Supervisor.ResumeExecution(id, Worker);
        Assert.True(retry.Succeeded); Assert.Equal(2, retry.Session!.AttemptNo);
        Assert.Equal(first.Session!.ExternalSessionPk, retry.Session.ExternalSessionPk);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded); await retry.Completion!.WaitAsync(Timeout);
    }

    [Theory(DisplayName = "SI-02/05: DB forbids ticket, owner and CLI mismatch and duplicate numbers")]
    [InlineData("ticket_id", "other")]
    [InlineData("worker_actor_id", "gemini")]
    [InlineData("cli_kind", "codex")]
    [InlineData("attempt_no", "1")]
    public async Task DatabaseEnforcesParentOwnershipAndAttemptNumbers(string column, string value)
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        var first = await env.Start(id); await first.Completion!.WaitAsync(Timeout);
        // The other ticket exists, so a ticket mismatch cannot fail merely because its FK is absent.
        var other = env.Ready(); if (column == "ticket_id") value = other.Value;
        var columns = new[] { "external_session_pk", "attempt_no", "ticket_id", "worker_actor_id", "cli_kind", "model", "started_at", "ended_at", "capture_provenance", "operation", "outcome" };
        var projection = columns.Select(c => c == column ? "'" + value + "'" : c == "attempt_no" ? "2" : c);
        var before = env.Dump();
        Assert.Throws<SqliteException>(() => env.Execute("PRAGMA foreign_keys=ON; INSERT INTO session_attempts(attempt_id," + string.Join(',', columns) + ",recorded_order) SELECT 'bad'," + string.Join(',', projection) + ",2 FROM session_attempts"));
        Assert.Equal(before, env.Dump());
    }

    [Fact(DisplayName = "SI-02: two connections serialize MAX+1 and allow only one unfinished resume")]
    public async Task TwoConnectionsCannotAdmitTwoAttempts()
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        var first = await env.Start(id); await first.Completion!.WaitAsync(Timeout);
        using var db1 = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString);
        using var db2 = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString);
        var next = first.Session! with { SessionId = Guid.NewGuid(), Operation = "resume", EndedAt = null, AttemptNo = 0 };
        async Task<bool> Insert(SqliteSessionRepository repo)
        {
            return await Task.Run(() => { try { repo.Create(next with { SessionId = Guid.NewGuid() }); return true; } catch (SqliteException) { return false; } });
        }
        var results = await Task.WhenAll(Insert(new(db1)), Insert(new(db2)));
        Assert.Single(results, r => r); var history = env.Sessions.GetByTicket(id);
        Assert.Equal(new[] { 1, 2 }, history.Select(a => a.AttemptNo));
        Assert.Single(history, a => a.EndedAt is null);
    }

    [Fact(DisplayName = "SI-05: another actor cannot resume a recorded body before calling the adapter")]
    public async Task AnotherOwnerCannotResume()
    {
        await using var env = await Environment.Create(); var id = env.Ready(); var first = await env.Start(id);
        await first.Completion!.WaitAsync(Timeout);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Interrupted, Worker, "test").Success);
        var other = new ActorId("other-worker");
        env.Registry.RegisterActor(new(other, "Other", ActorKind.Cli, DateTimeOffset.UtcNow, CliKind.Fake, "fake-cli.sh", "probe"));
        env.Registry.UpdateProbe(other, env.Registry.GetActor(Worker)!.ProbeSnapshot!);
        env.Registry.SetState(other, ActorState.Active);
        var before = env.Dump(); var result = await env.Supervisor.ResumeExecution(id, other);
        Assert.Equal("session_owner_mismatch", result.Error!.Code); Assert.Equal(0, env.Adapter.ResumeCalls); Assert.Equal(before, env.Dump());
    }

    [Fact(DisplayName = "SI-02/08: simultaneous resumes preserve the winning Run and terminate each attempt once")]
    public async Task ConcurrentResumesKeepWinningAttempt()
    {
        await using var env = await Environment.Create("interruptible"); var id = env.Ready(); var first = await env.Start(id);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded); await first.Completion!.WaitAsync(Timeout);
        var results = await Task.WhenAll(env.Supervisor.ResumeExecution(id, Worker), env.Supervisor.ResumeExecution(id, Worker));
        var winner = Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => !r.Succeeded); Assert.Equal(1, env.Adapter.ResumeCalls);
        Assert.False(winner.Completion!.IsCompleted);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded); await winner.Completion.WaitAsync(Timeout);
        var history = env.Sessions.GetByTicket(id);
        Assert.Equal(new[] { 1, 2 }, history.Select(s => s.AttemptNo));
        Assert.All(history, s => { Assert.NotNull(s.EndedAt); Assert.Equal("interrupted", s.Outcome); });
        Assert.Equal("resume", history[1].Operation);
    }

    private sealed class CountingAdapter(FakeWorkerAdapter inner) : IWorkerAdapter
    {
        public int SpawnCalls { get; private set; }
        public FakeCliInvocation? SpawnInvocation { get; set; }
        public SpawnResult? LastSpawn { get; private set; }
        public int ResumeCalls { get; private set; }
        public Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default) => inner.ProbeAsync(cancellationToken);
        public async Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default)
        {
            SpawnCalls++;
            LastSpawn = SpawnInvocation is { } invocation ? await inner.SpawnAsync(request, invocation, cancellationToken)
                : await inner.SpawnAsync(request, cancellationToken);
            return LastSpawn;
        }
        public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default)
        { ResumeCalls++; return inner.ResumeAsync(request, cancellationToken); }
        public Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default) =>
            inner.InterruptAsync(sessionRef, cancellationToken);
    }

    private sealed class Environment : IAsyncDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "kkt0203-" + Guid.NewGuid());
        private readonly string databasePath = Path.Combine(Path.GetTempPath(), "kkt0203-db-" + Guid.NewGuid() + ".db");
        private ServiceProvider provider = null!;
        public CountingAdapter Adapter { get; private set; } = null!;
        public ExecutionSupervisor Supervisor => provider.GetRequiredService<ExecutionSupervisor>();
        public RegistryService Registry => provider.GetRequiredService<RegistryService>();
        public TicketingService Ticketing => provider.GetRequiredService<TicketingService>();
        public ISessionRepository Sessions => provider.GetRequiredService<ISessionRepository>();
        public ITicketEventStore Events => provider.GetRequiredService<ITicketEventStore>();
        public string DatabaseConnectionString => ConnectionString;
        private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        public static async Task<Environment> Create(string scenario = "success")
        {
            var env = new Environment();
            System.IO.Directory.CreateDirectory(env.Directory);
            await env.Git("init", "--quiet");
            await env.Git("config", "user.email", "test@example.invalid");
            await env.Git("config", "user.name", "KKT test");
            await File.WriteAllTextAsync(Path.Combine(env.Directory, "file.txt"), "initial\n");
            await env.Git("add", "file.txt");
            await env.Git("-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "initial");
            var services = new ServiceCollection();
            services.AddRegistrySqlite(env.ConnectionString);
            services.AddAgentDispatchSqlite(env.ConnectionString, new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh"), scenario));
            services.AddSingleton<IWorkerAdapterResolver>(p =>
            {
                env.Adapter = new(p.GetRequiredService<FakeWorkerAdapter>());
                return new WorkerAdapterResolver(new Dictionary<CliKind, IWorkerAdapter> { [CliKind.Fake] = env.Adapter });
            });
            env.provider = services.BuildServiceProvider();
            env.Registry.RegisterActor(new(Worker, "Fake", ActorKind.Cli, DateTimeOffset.UtcNow,
                CliKind.Fake, "fake-cli.sh", "probe"));
            // Admission scenarios can fail their probe too; obtain a genuine success probe separately.
            await using var probeAdapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh")));
            env.Registry.UpdateProbe(Worker, await probeAdapter.ProbeAsync());
            env.Registry.SetState(Worker, ActorState.Active);
            _ = env.Supervisor;
            return env;
        }
        public TicketId Ready()
        {
            var id = Ticketing.RegisterTicket("execution", Worker, assignee: Worker, instructionRef: "instruction.md").Value!.Id;
            Assert.True(Ticketing.Transition(id, TicketStatus.Ready, Worker).Success);
            return id;
        }
        public Ticket Ticket(TicketId id) => provider.GetRequiredService<ITicketRepository>().Get(id)!;
        public SpawnRequest Request(TicketId id) => new(id.Value, "instruction.md", Directory, "workspace-write", "fake-model", "prompt.md");
        public Task<ExecutionResult> Start(TicketId id) => Supervisor.StartExecution(id, Worker, Request(id)).WaitAsync(Timeout);
        public SqliteConnection Open()
        { var connection = new SqliteConnection(ConnectionString); connection.Open(); return connection; }
        public void Execute(string sql)
        { using var connection = Open(); using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery(); }
        public string Dump(params string[] tables)
        {
            using var connection = Open();
            List<string> result = [];
            foreach (var table in tables.Length == 0 ? new[] { "actors", "tickets", "external_sessions", "session_attempts", "events", "meta" } : tables)
            {
                using var command = connection.CreateCommand(); command.CommandText = $"SELECT * FROM {table} ORDER BY rowid";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                { var row = new object[reader.FieldCount]; reader.GetValues(row); result.Add(JsonSerializer.Serialize(row)); }
            }
            return string.Join('\n', result);
        }
        public async Task<string> Git(params string[] args)
        {
            var info = new ProcessStartInfo("git") { WorkingDirectory = Directory, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args) info.ArgumentList.Add(arg);
            using var process = Process.Start(info)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, await stderr);
            return await stdout;
        }
        public async ValueTask DisposeAsync()
        {
            await provider.DisposeAsync();
            System.IO.Directory.Delete(Directory, true);
            File.Delete(databasePath);
        }
    }
}
