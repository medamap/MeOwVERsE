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

    [Theory]
    [InlineData(CliKind.OpenCode, "opencode/anything", "adapter.confirmed_session_event+unmetered")]
    [InlineData(CliKind.OpenCode, "anthropic/anything", "adapter.confirmed_session_event")]
    [InlineData(CliKind.Antigravity, "any-provider/model", "adapter.confirmed_session_event+unmetered")]
    [InlineData(CliKind.Codex, "any-provider/model", "adapter.confirmed_session_event")]
    public async Task CaptureProvenanceMarksOnlyUnmeteredSessions(CliKind cliKind, string model, string capture)
    {
        await using var env = await Environment.Create(cliKind: cliKind);
        var id = env.Ready();
        var result = await env.Start(id, model);
        Assert.True(result.Succeeded);
        await result.Completion!.WaitAsync(Timeout);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        Assert.Equal(cliKind, session.CliKind);
        using var provenance = JsonDocument.Parse(session.CaptureProvenance);
        Assert.Equal(capture, provenance.RootElement.GetProperty("Capture").GetString());
    }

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
        // Auditor-approved §8.5: failed launch preserves the business baseline.
        Assert.Null(env.Ticket(id).BaselineJson);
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
    public async Task InvalidResumePreservesBusinessDataAndAppendsControlHistory(string externalId)
    {
        await using var env = await Environment.Create();
        var id = env.Ready();
        var started = await env.Start(id);
        await started.Completion!.WaitAsync(Timeout);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Interrupted, Worker, "test interruption").Success);
        env.Execute("UPDATE external_sessions SET external_session_id='" + externalId + "'");
        var before = env.Dump();
        var controlBefore = env.Dump("execution_intents", "execution_intent_events");
        var result = await env.Supervisor.ResumeExecution(id, Worker).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal(before, env.Dump());
        Assert.NotEqual(controlBefore, env.Dump("execution_intents", "execution_intent_events"));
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
            // The registry keeps an active CLI actor authenticated; the projection carries the probe state.
            env.ProbeOverride = (actor, probe) => probe is null ? null :
                new ProbeResult(probe.CliKind, probe.Version, "expired", probe.Models, probe.ProbedAt, probe.RawSummary);
        }
        var before = env.Dump();
        var result = await env.Supervisor.StartExecution(id, actor, env.Request(id));
        Assert.False(result.Succeeded);
        if (mode == "unprobed")
        {
            Assert.Equal("probe_required", result.Error!.Code);
            Assert.Contains(actor.Value, result.Error.Message);
        }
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
        Assert.Single(results, r => r.Error?.Code == "supervisor_busy" || r.Error?.Code == "invalid_status");
        var refused = await env.Start(second);
        Assert.Equal("supervisor_busy", refused.Error!.Code);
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

    [Fact]
    public async Task ProjectOwnerRejectsAnotherHandleBeforeAdapterOrBaseline()
    {
        await using var env = await Environment.Create("interruptible");
        var first = env.Ready(); var second = env.Ready();
        var started = await env.Start(first);
        using var db = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString);
        var ledger = new SqliteExecutionIntentStore(db);
        Assert.Null(ledger.TryAcquire());
        var blocked = await env.Start(second);
        Assert.Equal("supervisor_busy", blocked.Error!.Code);
        Assert.Null(env.Ticket(second).BaselineJson);
        Assert.Equal(1, env.Adapter.SpawnCalls);
        Assert.True((await env.Supervisor.InterruptExecution(first)).Succeeded);
        await started.Completion!.WaitAsync(Timeout);
        using var acquired = ledger.TryAcquire(); Assert.NotNull(acquired);
    }

    [Theory]
    [InlineData("reserved", "abandoned")]
    [InlineData("launching", "uncertain")]
    [InlineData("stopping", "uncertain")]
    public async Task RecoveryNeverRedispatchesOrUsesAgeToRelease(string phase, string expected)
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        using (var db = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString))
        {
            var store = new SqliteExecutionIntentStore(db);
            store.Reserve("crashed", id, Worker, "fake", "spawn", env.Directory, "{}", "now", null, null, DateTimeOffset.UtcNow);
        }
        env.Execute($"UPDATE execution_intents SET state='{phase}',owner_pid=2147483647,updated_at='2000-01-01'");
        var result = await env.Start(id);
        if (expected == "uncertain")
        {
            Assert.Equal("recovery_required", result.Error!.Code); Assert.Equal(0, env.Adapter.SpawnCalls);
        }
        else { Assert.True(result.Succeeded); await result.Completion!.WaitAsync(Timeout); }
        using var c = env.Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT state FROM execution_intents WHERE intent_id='crashed'";
        Assert.Equal(expected, cmd.ExecuteScalar());
    }

    [Theory]
    [InlineData("reserved", false, false, false)]
    [InlineData("launching", false, false, false)]
    [InlineData("adapter_returned", true, false, false)]
    [InlineData("id_observed", true, true, false)]
    [InlineData("accepted", true, true, false)]
    [InlineData("adapter_returned", true, false, true)]
    [InlineData("id_observed", true, true, true)]
    [InlineData("stopping", true, true, false)]
    [InlineData("stop_observed", true, true, false)]
    [InlineData("completion_observed", true, true, true)]
    [InlineData("finished", true, true, true)]
    public async Task OwnerProcessKillLeavesDurableBoundaryAndNeverRedispatches(string boundary, bool launched, bool observed, bool childExits)
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        var marker = Path.Combine(env.Directory, "fixture-child");
        using var owner = LaunchFixture(env, id, boundary, marker, childExits);
        try
        {
            string? signal;
            do { signal = await owner.StandardOutput.ReadLineAsync().WaitAsync(Timeout); } while (signal?.StartsWith("result:", StringComparison.Ordinal) == true);
            Assert.Equal("barrier:" + boundary, signal);
            Assert.Equal(launched, File.Exists(marker));
            owner.Kill(); await owner.WaitForExitAsync().WaitAsync(Timeout);
            var terminal = boundary is "reserved" or "finished";
            Assert.Equal(!terminal, env.Supervisor.ReconcileExecution());
            using var c = env.Open(); using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT intent_id,state,observed_external_id,attempt_id FROM execution_intents";
            string intentId; string state; bool idStored; bool accepted;
            using (var r = cmd.ExecuteReader())
            { Assert.True(r.Read()); intentId = r.GetString(0); state = r.GetString(1); idStored = !r.IsDBNull(2); accepted = !r.IsDBNull(3); }
            Assert.Equal(boundary == "reserved" ? "abandoned" : boundary == "finished" ? "finished" : "uncertain", state);
            Assert.Equal(observed, idStored);
            Assert.Equal(boundary is "accepted" or "stopping" or "stop_observed" or "completion_observed" or "finished", accepted);
            if (!terminal)
            {
                var blocked = await env.Start(id);
                Assert.Equal("recovery_required", blocked.Error!.Code); Assert.Equal(0, env.Adapter.SpawnCalls);
                StopFixtureChild(marker);
                var pending = env.Supervisor.GetIntent(intentId)!;
                var replay = await env.Supervisor.StartExecution(id, Worker, env.Request(id), intentId: intentId);
                Assert.False(replay.Succeeded); Assert.Equal("uncertain", replay.Intent!.State);
                Assert.Equal(0, env.Adapter.SpawnCalls);
                Assert.Throws<InvalidOperationException>(() => env.Supervisor.ResolveExecution(intentId, pending.Version, Worker,
                    new("result_unknown", "unknown", "fixture", false)));
                var kind = accepted ? "result_unknown" : launched ? "stopped_before_accept" : "not_started";
                var resolved = env.Supervisor.ResolveExecution(intentId, pending.Version, Worker,
                    new(kind, "Fixture process was positively stopped", "fixture PID and OS start matched; killed and waited", true));
                Assert.Equal(accepted ? "finished" : "abandoned", resolved.State);
                if (accepted)
                {
                    var attempt = env.Sessions.Get(resolved.AttemptId!.Value)!;
                    Assert.Equal("unknown", attempt.Outcome); Assert.Null(attempt.ExitCode);
                    Assert.NotNull(attempt.EndedAt); Assert.Equal(TicketStatus.Interrupted, env.Ticket(id).Status);
                }
                Assert.Throws<InvalidOperationException>(() => env.Supervisor.ResolveExecution(intentId, pending.Version, Worker,
                    new(kind, "duplicate", "fixture", true)));
            }
        }
        finally { if (!owner.HasExited) { owner.Kill(); await owner.WaitForExitAsync(); } StopFixtureChild(marker); }
    }

    private static Process LaunchFixture(Environment env, TicketId id, string boundary, string marker, bool childExits = false)
    {
        // The fixture is launched from this project's own output: the build puts the fixture
        // and the datastore assemblies it needs side by side, so the launched process always
        // speaks the schema version the test process writes.
        var runner = Path.Combine(AppContext.BaseDirectory, "MeOwVERsE.Tests.ExecutionFixture.dll");
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var value in new[] { runner, env.DatabaseConnectionString, env.Directory, id.Value, boundary, marker, childExits.ToString() }) info.ArgumentList.Add(value);
        return Process.Start(info)!;
    }

    private static void StopFixtureChild(string marker)
    {
        if (!File.Exists(marker)) return;
        var identity = File.ReadAllLines(marker);
        try
        {
            using var child = Process.GetProcessById(int.Parse(identity[0]));
            if (child.StartTime.ToUniversalTime().ToString("O") != identity[1]) return;
            child.Kill(entireProcessTree: true); child.WaitForExit(5000);
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    [Fact]
    public async Task IntentReplayAndStaleCasNeverLaunchAgain()
    {
        await using var env = await Environment.Create("interruptible"); var id = env.Ready();
        const string key = "stable-request";
        var first = await env.Supervisor.StartExecution(id, Worker, env.Request(id), intentId: key);
        var replay = await env.Supervisor.StartExecution(id, Worker, env.Request(id), intentId: key);
        Assert.True(replay.Succeeded); Assert.Equal(first.Session!.SessionId, replay.Session!.SessionId);
        Assert.Equal("accepted", replay.Intent!.State);
        var mismatch = await env.Supervisor.StartExecution(id, Worker, env.Request(id) with { Model = "different" }, intentId: key);
        Assert.Equal("intent_request_mismatch", mismatch.Error!.Code);
        using var db = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString);
        var store = new SqliteExecutionIntentStore(db); var current = store.Get(key)!;
        Assert.Throws<InvalidOperationException>(() => store.Change(current with { Version = current.Version - 1 }, "stopping", DateTimeOffset.UtcNow, "stale"));
        Assert.Equal(1, env.Adapter.SpawnCalls);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded); await first.Completion!.WaitAsync(Timeout);
        Assert.True((await env.Supervisor.StartExecution(id, Worker, env.Request(id), intentId: key)).Succeeded);
        Assert.Equal(1, env.Adapter.SpawnCalls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OtherProcessOwnerBlocksSameOrDifferentTicketBeforeExternalCall(bool differentTicket, bool differentActor)
    {
        await using var env = await Environment.Create(); var id = env.Ready(); var target = differentTicket ? env.Ready() : id;
        var actor = Worker;
        if (differentActor)
        {
            actor = new("other-worker");
            env.Registry.RegisterActor(new(actor, "Other", ActorKind.Cli, DateTimeOffset.UtcNow, CliKind.Fake, "fake-cli.sh", "probe"));
            env.Registry.UpdateProbe(actor, env.Registry.GetActor(Worker)!.ProbeSnapshot!);
            env.Registry.SetState(actor, ActorState.Active);
        }
        var marker = Path.Combine(env.Directory, "fixture-child");
        using var owner = LaunchFixture(env, id, "adapter_returned", marker);
        try
        {
            Assert.Equal("barrier:adapter_returned", await owner.StandardOutput.ReadLineAsync().WaitAsync(Timeout));
            var before = env.Dump(); var result = await env.Supervisor.StartExecution(target, actor, env.Request(target));
            Assert.Equal("supervisor_busy", result.Error!.Code); Assert.Equal(before, env.Dump());
            Assert.Equal(0, env.Adapter.SpawnCalls); Assert.True(File.Exists(marker)); Assert.Single(File.ReadAllLines(marker + ".launches"));
        }
        finally { if (!owner.HasExited) { owner.Kill(); await owner.WaitForExitAsync(); } StopFixtureChild(marker); }
    }

    [Fact]
    public async Task CompletedEvidenceRequiresActorReasonEvidenceAbsenceAndCurrentVersion()
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        var marker = Path.Combine(env.Directory, "fixture-child"); using var owner = LaunchFixture(env, id, "accepted", marker);
        try
        {
            Assert.Equal("barrier:accepted", await owner.StandardOutput.ReadLineAsync().WaitAsync(Timeout));
            owner.Kill(); await owner.WaitForExitAsync(); StopFixtureChild(marker);
            Assert.True(env.Supervisor.ReconcileExecution());
            using var c = env.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT intent_id FROM execution_intents";
            var key = (string)cmd.ExecuteScalar()!; var pending = env.Supervisor.GetIntent(key)!;
            var resolution = new ExecutionResolution("completed_with_evidence", "verified result", "fixture result bound to request and attempt", true, 0, DateTimeOffset.UtcNow);
            Assert.Throws<InvalidOperationException>(() => env.Supervisor.ResolveExecution(key, pending.Version, new("missing"), resolution));
            Assert.Throws<InvalidOperationException>(() => env.Supervisor.ResolveExecution(key, pending.Version, SystemActors.ZipDeKure, resolution));
            Assert.Throws<ArgumentException>(() => env.Supervisor.ResolveExecution(key, pending.Version, Worker, resolution with { Reason = "" }));
            Assert.Throws<ArgumentException>(() => env.Supervisor.ResolveExecution(key, pending.Version, Worker, resolution with { Evidence = "" }));
            Assert.Throws<ArgumentException>(() => env.Supervisor.ResolveExecution(key, pending.Version, Worker, resolution with { ExitCode = null }));
            Assert.Throws<InvalidOperationException>(() => env.Supervisor.ResolveExecution(key, pending.Version - 1, Worker, resolution));
            var resolved = env.Supervisor.ResolveExecution(key, pending.Version, Worker, resolution);
            Assert.Equal("finished", resolved.State); Assert.Equal("succeeded", env.Sessions.Get(resolved.AttemptId!.Value)!.Outcome);
            Assert.Equal(TicketStatus.InProgress, env.Ticket(id).Status);
            cmd.CommandText = "SELECT actor_id || ':' || reason || ':' || evidence FROM execution_intent_events WHERE reason='completed_with_evidence'";
            var decision = (string)cmd.ExecuteScalar()!;
            Assert.Contains(Worker.Value, decision); Assert.Contains(resolution.Reason, decision); Assert.Contains(resolution.Evidence, decision);
            env.Execute("CREATE TEMP TABLE dummy(x)");
            Assert.Throws<SqliteException>(() => env.Execute("DELETE FROM execution_intent_events"));
            Assert.Throws<SqliteException>(() => env.Execute("UPDATE execution_intent_events SET reason='changed'"));
        }
        finally { if (!owner.HasExited) { owner.Kill(); await owner.WaitForExitAsync(); } StopFixtureChild(marker); }
    }

    [Theory(DisplayName = "RESOLVE-1: an uncertain intent on a terminal ticket closes without touching the ticket")]
    [InlineData(TicketStatus.Accepted)]
    [InlineData(TicketStatus.Cancelled)]
    public async Task TerminalTicketClosesUncertainIntentWithoutTouchingTheTicket(TicketStatus terminal)
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        var marker = Path.Combine(env.Directory, "fixture-child"); using var owner = LaunchFixture(env, id, "accepted", marker);
        try
        {
            var pending = await env.UncertainIntent(id, marker, owner);
            env.DriveTerminal(id, terminal);
            var before = env.TicketSnapshot(id); var events = env.Events.GetAll().Count;
            var resolved = env.Supervisor.ResolveExecution(pending.IntentId, pending.Version, Worker,
                new("result_unknown", "the worker is gone; the ticket was closed elsewhere",
                    "the ticket reached a terminal state through a separate path", true));
            Assert.Equal("finished", resolved.State);
            Assert.Equal("recovery_execution_absent_result_unknown", env.ResolutionKind(resolved.IntentId));
            var attempt = env.Sessions.Get(resolved.AttemptId!.Value)!;
            Assert.NotNull(attempt.EndedAt); Assert.Equal("unknown", attempt.Outcome); Assert.Null(attempt.ExitCode);
            // The ticket is closed already: its ledger is untouched, down to the version and the events.
            Assert.Equal(before, env.TicketSnapshot(id));
            Assert.Equal(events, env.Events.GetAll().Count);
        }
        finally { if (!owner.HasExited) { owner.Kill(); await owner.WaitForExitAsync(); } StopFixtureChild(marker); }
    }

    [Theory(DisplayName = "RESOLVE-1: completed evidence closes an uncertain intent on an accepted ticket")]
    [InlineData(0)]
    [InlineData(3)]
    public async Task TerminalTicketClosesUncertainIntentWithCompletedEvidence(int exitCode)
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        var marker = Path.Combine(env.Directory, "fixture-child"); using var owner = LaunchFixture(env, id, "accepted", marker);
        try
        {
            var pending = await env.UncertainIntent(id, marker, owner);
            env.DriveTerminal(id, TicketStatus.Accepted);
            var before = env.TicketSnapshot(id); var events = env.Events.GetAll().Count;
            var resolved = env.Supervisor.ResolveExecution(pending.IntentId, pending.Version, Worker,
                new("completed_with_evidence", "the worker finished before it was lost",
                    "the exit status was observed by the caller", true, exitCode, DateTimeOffset.UtcNow));
            Assert.Equal("finished", resolved.State);
            Assert.Equal("completed_with_evidence", env.ResolutionKind(resolved.IntentId));
            var attempt = env.Sessions.Get(resolved.AttemptId!.Value)!;
            Assert.NotNull(attempt.EndedAt); Assert.Equal(exitCode, attempt.ExitCode);
            Assert.Equal(exitCode == 0 ? "succeeded" : "failed", attempt.Outcome);
            Assert.Equal(before, env.TicketSnapshot(id));
            Assert.Equal(events, env.Events.GetAll().Count);
        }
        finally { if (!owner.HasExited) { owner.Kill(); await owner.WaitForExitAsync(); } StopFixtureChild(marker); }
    }

    [Fact(DisplayName = "RESOLVE-1: a non-terminal, non-InProgress ticket still refuses the resolution")]
    public async Task NonTerminalNonInProgressTicketRefusesTheResolution()
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        var marker = Path.Combine(env.Directory, "fixture-child"); using var owner = LaunchFixture(env, id, "accepted", marker);
        try
        {
            var pending = await env.UncertainIntent(id, marker, owner);
            Assert.True(env.Ticketing.Transition(id, TicketStatus.OnHold, Worker, "the worker hit its quota").Success);
            Assert.Equal(TicketStatus.OnHold, env.Ticket(id).Status);
            Assert.Throws<InvalidOperationException>(() => env.Supervisor.ResolveExecution(pending.IntentId, pending.Version, Worker,
                new("result_unknown", "unknown", "the worker is gone", true)));
            // The refusal changes nothing: the intent stays uncertain and the ticket stays on hold.
            Assert.Equal("uncertain", env.Supervisor.GetIntent(pending.IntentId)!.State);
            Assert.Equal(TicketStatus.OnHold, env.Ticket(id).Status);
        }
        finally { if (!owner.HasExited) { owner.Kill(); await owner.WaitForExitAsync(); } StopFixtureChild(marker); }
    }

    [Fact(DisplayName = "RESOLVE-1: a legacy attempt on an accepted ticket closes without touching the ticket")]
    public async Task TerminalTicketClosesLegacyAttemptWithoutTouchingTheTicket()
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        var started = await env.Start(id);
        Assert.True(started.Succeeded);
        await started.Completion!.WaitAsync(Timeout);
        // The legacy attempt owns no intent: the intent row releases its claim on the attempt.
        env.Execute("UPDATE execution_intents SET attempt_id=NULL");
        env.Execute("UPDATE session_attempts SET ended_at=NULL,exit_code=NULL,outcome='unknown'");
        Assert.Null(env.Supervisor.GetIntent(env.Intent().IntentId)!.AttemptId);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Processed, Worker).Success);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.InReview, Worker).Success);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Accepted, Worker).Success);
        var before = env.TicketSnapshot(id); var events = env.Events.GetAll().Count;
        var resolved = env.Supervisor.ResolveLegacyExecution(started.Session!.SessionId, Worker,
            new("result_unknown", "the legacy worker is gone", "the ticket was closed through another path", true));
        Assert.Equal("unknown", resolved.Outcome); Assert.NotNull(resolved.EndedAt); Assert.Null(resolved.ExitCode);
        Assert.Equal(before, env.TicketSnapshot(id));
        Assert.Equal(events, env.Events.GetAll().Count);
        // The legacy attempt is recorded without inventing a durable intent for it.
        using var connection = env.Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM execution_intent_events WHERE attempt_id=$id AND reason='recovery_execution_absent_result_unknown'";
        command.Parameters.AddWithValue("$id", started.Session!.SessionId.ToString());
        Assert.Equal(1L, command.ExecuteScalar());
    }

    [Fact(DisplayName = "RESOLVE-1: a terminal-ticket resolve clears the project spawn gate")]
    public async Task TerminalTicketResolveClearsTheSpawnGate()
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        var marker = Path.Combine(env.Directory, "fixture-child"); using var owner = LaunchFixture(env, id, "accepted", marker);
        try
        {
            var pending = await env.UncertainIntent(id, marker, owner);
            var source = new MeOwVERsE.KittenKitten.Doctor.Infrastructure.SqliteDoctorSource(
                env.DatabaseConnectionString, env.Directory, env.Directory);
            // The stale intent fences the whole project: no new spawn may start.
            Assert.Contains(source.Diagnose(DateTimeOffset.UtcNow), d => d.Code == "execution-recovery-required");
            var blocked = await env.Start(env.Ready());
            Assert.Equal("recovery_required", blocked.Error!.Code); Assert.Equal(0, env.Adapter.SpawnCalls);
            env.DriveTerminal(id, TicketStatus.Accepted);
            var resolved = env.Supervisor.ResolveExecution(pending.IntentId, pending.Version, Worker,
                new("result_unknown", "the worker is gone; the ticket was closed elsewhere",
                    "the ticket reached a terminal state through a separate path", true));
            Assert.Equal("finished", resolved.State);
            // Recovery no longer reports uncertainty for this intent, so the project admits a new spawn.
            Assert.False(env.Supervisor.ReconcileExecution());
            Assert.DoesNotContain(source.Diagnose(DateTimeOffset.UtcNow), d => d.Code == "execution-recovery-required");
            var admitted = await env.Start(env.Ready());
            Assert.NotEqual("recovery_required", admitted.Error?.Code);
            Assert.Equal(1, env.Adapter.SpawnCalls);
        }
        finally { if (!owner.HasExited) { owner.Kill(); await owner.WaitForExitAsync(); } StopFixtureChild(marker); }
    }

    [Fact]
    public async Task Schema18MigrationPreservesBusinessRowsAndBlocksLegacyWithoutInventingIntent()
    {
        await using var env = await Environment.Create(); var id = env.Ready(); var started = await env.Start(id);
        await started.Completion!.WaitAsync(Timeout);
        env.Execute("ALTER TABLE dev_milestones DROP COLUMN progress_note; ALTER TABLE dev_milestones DROP COLUMN progress_note_at; ALTER TABLE dev_milestones DROP COLUMN progress_note_by; DELETE FROM meta WHERE key IN ('migration:0020','migration:0021','migration:0022','migration:0023','selection_model'); DROP TABLE execution_intent_events; DROP TABLE execution_intents; DELETE FROM meta WHERE key='migration:0019'; DROP VIEW sessions; CREATE VIEW sessions AS SELECT a.attempt_id AS session_id,e.external_session_id,a.ticket_id,a.worker_actor_id,a.cli_kind,a.model,a.started_at,a.ended_at,a.exit_code,a.error_kind,a.capture_provenance,a.external_session_pk,a.attempt_no,a.recorded_order,a.legacy_order,a.operation,a.outcome FROM session_attempts a JOIN external_sessions e ON e.external_session_pk=a.external_session_pk; ALTER TABLE session_attempts DROP COLUMN worker_pid; DROP TABLE IF EXISTS corrections; DROP TABLE IF EXISTS external_refs; DELETE FROM meta WHERE key='migration:0029'; DELETE FROM meta WHERE key='migration:0028'; DELETE FROM meta WHERE key='migration:0027'; DELETE FROM meta WHERE key='migration:0026'; DROP TABLE IF EXISTS verdict_prompts; DELETE FROM meta WHERE key='migration:0025'; DROP TABLE IF EXISTS participant_actors; DROP TABLE IF EXISTS participants; ALTER TABLE tickets DROP COLUMN implementer_participant_id; ALTER TABLE tickets DROP COLUMN auditor_participant_id; ALTER TABLE archives DROP COLUMN summary; ALTER TABLE archives DROP COLUMN implementer_participant_id; ALTER TABLE archives DROP COLUMN auditor_participant_id; DELETE FROM meta WHERE key='migration:0024'; UPDATE meta SET value='18' WHERE key='schema_version'; UPDATE session_attempts SET ended_at=NULL,exit_code=NULL,outcome='unknown'");
        var business = env.Dump("actors", "external_sessions", "events");
        // tickets gains two nullable participant columns in schema 24; compare the business columns.
        const string ticketColumns = "ticket_id,title,kind,status,previous_status,assignee_actor_id,instruction_ref,baseline_json,reject_count,last_reject_reason_code,created_at,updated_at,milestone_id";
        var tickets = env.DumpColumns("tickets", ticketColumns);
        // session_attempts gains the nullable worker PID column in schema 25; compare the business columns.
        const string attemptColumns = "attempt_id,external_session_pk,attempt_no,ticket_id,worker_actor_id,cli_kind,model," +
            "started_at,ended_at,exit_code,error_kind,capture_provenance,operation,outcome,legacy_order,recorded_order";
        var attempts = env.DumpColumns("session_attempts", attemptColumns);
        using (var db = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString)) { }
        Assert.Equal(business, env.Dump("actors", "external_sessions", "events"));
        Assert.Equal(tickets, env.DumpColumns("tickets", ticketColumns));
        Assert.Equal(attempts, env.DumpColumns("session_attempts", attemptColumns));
        Assert.True(env.Supervisor.ReconcileExecution()); Assert.True(env.Supervisor.ReconcileExecution());
        var source = new MeOwVERsE.KittenKitten.Doctor.Infrastructure.SqliteDoctorSource(env.DatabaseConnectionString, env.Directory, env.Directory);
        var controlBefore = env.Dump("execution_intents", "execution_intent_events");
        Assert.Contains(source.Diagnose(DateTimeOffset.UtcNow), d => d.Code == "execution-unowned-attempt");
        Assert.Equal(controlBefore, env.Dump("execution_intents", "execution_intent_events"));
        using var c = env.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT count(*) FROM execution_intents";
        Assert.Equal(0L, cmd.ExecuteScalar()); cmd.CommandText = "SELECT count(*) FROM execution_intent_events WHERE reason='legacy_unowned'";
        Assert.Equal(1L, cmd.ExecuteScalar());
        Assert.Equal("recovery_required", (await env.Start(env.Ready())).Error!.Code);
        var resolved = env.Supervisor.ResolveLegacyExecution(started.Session!.SessionId, Worker,
            new("result_unknown", "legacy fixture is absent", "fixture completion was already awaited", true));
        Assert.Equal("unknown", resolved.Outcome); Assert.NotNull(resolved.EndedAt);
        Assert.False(env.Supervisor.ReconcileExecution());
        Assert.Contains(source.Diagnose(DateTimeOffset.UtcNow), d => d.Code == "execution-result-unknown");
    }

    [Fact]
    public async Task DoctorReadsPendingStaleUncertainInconsistentLegacyAndUnknownWithoutWriting()
    {
        await using var env = await Environment.Create(); var id = env.Ready();
        using var db = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString);
        var store = new SqliteExecutionIntentStore(db);
        var intent = store.Reserve("diagnose", id, Worker, "fake", "spawn", env.Directory, "{}", "now", null, null, DateTimeOffset.UtcNow.AddMinutes(-6));
        var source = new MeOwVERsE.KittenKitten.Doctor.Infrastructure.SqliteDoctorSource(env.DatabaseConnectionString, env.Directory, env.Directory);
        var before = env.Dump("execution_intents", "execution_intent_events");
        var pending = source.Diagnose(DateTimeOffset.UtcNow);
        Assert.Contains(pending, d => d.Code == "execution-intent-pending"); Assert.Contains(pending, d => d.Code == "execution-intent-stale");
        Assert.Equal(before, env.Dump("execution_intents", "execution_intent_events"));
        store.Change(intent, "uncertain", DateTimeOffset.UtcNow, "test");
        Assert.Contains(source.Diagnose(DateTimeOffset.UtcNow), d => d.Code == "execution-recovery-required");
        env.Execute("UPDATE execution_intents SET state='accepted'");
        Assert.Contains(source.Diagnose(DateTimeOffset.UtcNow), d => d.Code == "execution-intent-inconsistent");
        env.Execute("UPDATE execution_intents SET state='abandoned'");
        var started = await env.Start(id); await started.Completion!.WaitAsync(Timeout);
        env.Execute("UPDATE execution_intents SET resolution_kind='recovery_execution_absent_result_unknown' WHERE state='finished'");
        Assert.Contains(source.Diagnose(DateTimeOffset.UtcNow), d => d.Code == "execution-result-unknown");
        env.Execute("DROP TABLE execution_intent_events; DROP TABLE execution_intents; UPDATE session_attempts SET ended_at=NULL");
        // Older schemas retain the existing diagnostics and never migrate during doctor.
        before = env.Dump(); _ = source.Diagnose(DateTimeOffset.UtcNow); Assert.Equal(before, env.Dump());
    }

    [Fact]
    public async Task CanonicalDbAliasUsesSamePersistentLockAndWorkspaceBinding()
    {
        await using var env = await Environment.Create();
        var alias = Path.Combine(env.Directory, "alias.db");
        var original = new SqliteConnectionStringBuilder(env.DatabaseConnectionString).DataSource;
        File.CreateSymbolicLink(alias, original);
        using var db = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString);
        using var aliasDb = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(new SqliteConnectionStringBuilder { DataSource = alias, Pooling = false }.ToString());
        var first = new SqliteExecutionIntentStore(db); var second = new SqliteExecutionIntentStore(aliasDb);
        using (var held = first.TryAcquire()) { Assert.NotNull(held); Assert.Null(second.TryAcquire()); }
        using (var held = second.TryAcquire()) { Assert.NotNull(held); Assert.Null(first.TryAcquire()); }
        var id = env.Ready(); var reserved = first.Reserve("binding", id, Worker, "fake", "spawn", env.Directory, "{}", "now", null, null, DateTimeOffset.UtcNow);
        first.Change(reserved, "abandoned", DateTimeOffset.UtcNow, "never_launched");
        var wrongWorkspace = Path.Combine(env.Directory, "other"); Directory.CreateDirectory(wrongWorkspace);
        Assert.Throws<InvalidOperationException>(() => second.Reserve("wrong", id, Worker, "fake", "spawn", wrongWorkspace, "{}", "now", null, null, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task Migration19FailureRollsBackDdlAndMetadata()
    {
        await using var env = await Environment.Create(); env.Ready();
        env.Execute("ALTER TABLE dev_milestones DROP COLUMN progress_note; ALTER TABLE dev_milestones DROP COLUMN progress_note_at; ALTER TABLE dev_milestones DROP COLUMN progress_note_by; DELETE FROM meta WHERE key IN ('migration:0020','migration:0021','migration:0022','migration:0023','selection_model'); DROP TABLE execution_intent_events; DROP TABLE execution_intents; DELETE FROM meta WHERE key='migration:0019'; DROP VIEW sessions; CREATE VIEW sessions AS SELECT a.attempt_id AS session_id,e.external_session_id,a.ticket_id,a.worker_actor_id,a.cli_kind,a.model,a.started_at,a.ended_at,a.exit_code,a.error_kind,a.capture_provenance,a.external_session_pk,a.attempt_no,a.recorded_order,a.legacy_order,a.operation,a.outcome FROM session_attempts a JOIN external_sessions e ON e.external_session_pk=a.external_session_pk; ALTER TABLE session_attempts DROP COLUMN worker_pid; DROP TABLE IF EXISTS corrections; DROP TABLE IF EXISTS external_refs; DELETE FROM meta WHERE key='migration:0029'; DELETE FROM meta WHERE key='migration:0028'; DELETE FROM meta WHERE key='migration:0027'; DELETE FROM meta WHERE key='migration:0026'; DROP TABLE IF EXISTS verdict_prompts; DELETE FROM meta WHERE key='migration:0025'; DROP TABLE IF EXISTS participant_actors; DROP TABLE IF EXISTS participants; ALTER TABLE tickets DROP COLUMN implementer_participant_id; ALTER TABLE tickets DROP COLUMN auditor_participant_id; ALTER TABLE archives DROP COLUMN summary; ALTER TABLE archives DROP COLUMN implementer_participant_id; ALTER TABLE archives DROP COLUMN auditor_participant_id; DELETE FROM meta WHERE key='migration:0024'; UPDATE meta SET value='18' WHERE key='schema_version'; CREATE TABLE execution_intent_events(conflict TEXT)");
        var before = env.Dump();
        Assert.Throws<SqliteException>(() => new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString));
        Assert.Equal(before, env.Dump());
        using var c = env.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE name='execution_intents'";
        Assert.Equal(0L, cmd.ExecuteScalar());
        env.Execute("DROP TABLE execution_intent_events");
        using var migrated = new MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase(env.DatabaseConnectionString);
        cmd.CommandText = "SELECT value FROM meta WHERE key='schema_version'"; Assert.Equal("29", cmd.ExecuteScalar());
    }

    /// <summary>Delegates to the registry projection and may rewrite the probe snapshot it carries.</summary>
    private sealed class ProbeRewritingRegistry(IExecutionRegistry inner, Environment env) : IExecutionRegistry
    {
        public ExecutionActor? GetExecutionActor(string actorId)
        {
            var actor = inner.GetExecutionActor(actorId);
            if (actor is null || env.ProbeOverride is null) return actor;
            return actor with { ProbeSnapshot = env.ProbeOverride(actor, actor.ProbeSnapshot) };
        }

        public void UpdateProbe(string actorId, ProbeResult probe) => inner.UpdateProbe(actorId, probe);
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
        /// <summary>Rewrites the probe snapshot carried by the execution projection.</summary>
        public Func<ExecutionActor, ProbeResult?, ProbeResult?>? ProbeOverride { get; set; }
        public string DatabaseConnectionString => ConnectionString;
        private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        public static async Task<Environment> Create(string scenario = "success", CliKind cliKind = CliKind.Fake)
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
                return new WorkerAdapterResolver(new Dictionary<CliKind, IWorkerAdapter> { [cliKind] = env.Adapter });
            });
            // The projection is the dispatch boundary: a test may rewrite the probe it carries.
            services.AddSingleton<MeOwVERsE.KittenKitten.Registry.Application.ExecutionRegistry>();
            services.AddSingleton<IExecutionRegistry>(p => new ProbeRewritingRegistry(
                p.GetRequiredService<MeOwVERsE.KittenKitten.Registry.Application.ExecutionRegistry>(), env));
            env.provider = services.BuildServiceProvider();
            env.Registry.RegisterActor(new(Worker, "Fake", ActorKind.Cli, DateTimeOffset.UtcNow,
                cliKind, "fake-cli.sh", "probe"));
            // Admission scenarios can fail their probe too; obtain a genuine success probe separately.
            await using var probeAdapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh")));
            var probe = await probeAdapter.ProbeAsync();
            env.Registry.UpdateProbe(Worker, new ProbeResult(cliKind, probe.Version, probe.AuthStatus, probe.Models, probe.ProbedAt, probe.RawSummary));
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
        public SpawnRequest Request(TicketId id, string model = "fake-model") => new(id.Value, "instruction.md", Directory, "workspace-write", model, "prompt.md");
        public Task<ExecutionResult> Start(TicketId id, string model = "fake-model") => Supervisor.StartExecution(id, Worker, Request(id, model)).WaitAsync(Timeout);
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
        // Dumps the business columns of a table, so a migration that appends nullable
        // columns does not change the evidence a preservation check compares.
        public string DumpColumns(string table, string columns)
        {
            using var connection = Open();
            List<string> result = [];
            using var command = connection.CreateCommand(); command.CommandText = $"SELECT {columns} FROM {table} ORDER BY rowid";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            { var row = new object[reader.FieldCount]; reader.GetValues(row); result.Add(JsonSerializer.Serialize(row)); }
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

        /// <summary>The ledger row of the single execution intent of this project.</summary>
        public ExecutionIntent Intent()
        {
            using var connection = Open(); using var command = connection.CreateCommand();
            command.CommandText = "SELECT intent_id FROM execution_intents";
            var id = (string?)command.ExecuteScalar();
            Assert.NotNull(id);
            return Supervisor.GetIntent(id!)!;
        }

        /// <summary>The recorded resolution kind of an intent.</summary>
        public string ResolutionKind(string intentId)
        {
            using var connection = Open(); using var command = connection.CreateCommand();
            command.CommandText = "SELECT resolution_kind FROM execution_intents WHERE intent_id=$id";
            command.Parameters.AddWithValue("$id", intentId);
            return (string)command.ExecuteScalar()!;
        }

        /// <summary>The business columns of a ticket, so an untouched ticket compares equal.</summary>
        public string TicketSnapshot(TicketId id) => DumpColumns("tickets",
            "ticket_id,title,kind,status,previous_status,assignee_actor_id,instruction_ref,baseline_json," +
            "reject_count,last_reject_reason_code,created_at,updated_at,milestone_id," +
            "implementer_participant_id,auditor_participant_id");

        /// <summary>Kills the owning fixture process and leaves an uncertain intent with an open session.</summary>
        public async Task<ExecutionIntent> UncertainIntent(TicketId id, string marker, Process owner)
        {
            Assert.Equal("barrier:accepted", await owner.StandardOutput.ReadLineAsync().WaitAsync(Timeout));
            owner.Kill(); await owner.WaitForExitAsync().WaitAsync(Timeout); StopFixtureChild(marker);
            Assert.True(Supervisor.ReconcileExecution());
            var pending = Intent();
            Assert.Equal("uncertain", pending.State);
            Assert.NotNull(pending.AttemptId);
            // The stalled attempt is still open: the ticket completed through another path.
            var attempt = Sessions.Get(pending.AttemptId!.Value)!;
            Assert.Null(attempt.EndedAt);
            Assert.Equal(TicketStatus.InProgress, Ticket(id).Status);
            return pending;
        }

        /// <summary>Drives a ticket to a terminal state while its earlier attempt stays open.</summary>
        public void DriveTerminal(TicketId id, TicketStatus terminal)
        {
            if (terminal == TicketStatus.Accepted)
            {
                Assert.True(Ticketing.Transition(id, TicketStatus.Processed, Worker).Success);
                Assert.True(Ticketing.Transition(id, TicketStatus.InReview, Worker).Success);
                Assert.True(Ticketing.Transition(id, TicketStatus.Accepted, Worker).Success);
            }
            else if (terminal == TicketStatus.Cancelled)
            {
                Assert.True(Ticketing.Transition(id, TicketStatus.Interrupted, Worker).Success);
                Assert.True(Ticketing.Transition(id, TicketStatus.Cancelled, Worker, "the operator cancelled the ticket").Success);
            }
            else throw new ArgumentOutOfRangeException(nameof(terminal));
            Assert.Equal(terminal, Ticket(id).Status);
        }

        public async ValueTask DisposeAsync()
        {
            await provider.DisposeAsync();
            System.IO.Directory.Delete(Directory, true);
            File.Delete(databasePath);
        }
    }
}
