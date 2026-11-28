using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.KittenKitten.Verification.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>Manual dispatch: a manual actor opens a session without starting a process.</summary>
public sealed class ManualExecutionTests
{
    private static readonly ActorId ManualActor = new("manual-worker");
    private static readonly ActorId HumanActor = new("human-owner");
    private static readonly ActorId Worker = new("fake-worker");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task ManualSpawnOpensSessionWithoutAdapterAndMovesTicketToInProgress()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        var result = await env.Supervisor.StartExecution(id, ManualActor, env.Request(id));
        Assert.True(result.Succeeded);
        // The CLI returns immediately: a manual session has no completion task.
        Assert.Null(result.Completion);
        Assert.Equal(TicketStatus.InProgress, env.Ticket(id).Status);

        var session = Assert.Single(env.Sessions.GetByTicket(id));
        Assert.Equal(CliKind.Manual, session.CliKind);
        Assert.Equal("manual:" + session.SessionId.ToString("D"), session.ExternalSessionId);
        Assert.Equal("fake-model", session.Model);
        Assert.Equal("spawn", session.Operation);
        Assert.Null(session.EndedAt);
        Assert.Null(session.ExitCode);
        Assert.Equal(ManualActor, session.WorkerActorId);

        using var provenance = JsonDocument.Parse(session.CaptureProvenance);
        Assert.Equal("manual.v1", provenance.RootElement.GetProperty("Capture").GetString());
        Assert.Equal("spawn", provenance.RootElement.GetProperty("Operation").GetString());

        // No adapter is resolved or invoked, and no git baseline is required.
        Assert.Equal(0, env.Adapter.SpawnCalls);
        Assert.Equal(0, env.Adapter.ResumeCalls);
        Assert.Null(env.Ticket(id).BaselineJson);
        Assert.Equal("manual", env.DumpCliKind());
    }

    [Fact]
    public async Task ManualSpawnUsesManualModelWhenTheRequestCarriesNone()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        var result = await env.Supervisor.StartExecution(id, ManualActor, env.Request(id) with { Model = "" });
        Assert.True(result.Succeeded);
        Assert.Equal("manual", Assert.Single(env.Sessions.GetByTicket(id)).Model);
    }

    [Fact]
    public async Task CliActorWithoutProbeStillFailsProbeRequiredAndHumanActorFailsActorNotWorker()
    {
        await using var env = await Environment.Create();
        // The projection carries the probe state: a CLI actor without an authenticated probe is refused.
        env.ProbeOverride = (actor, probe) => probe is null ? null :
            new ProbeResult(probe.CliKind, probe.Version, "expired", probe.Models, probe.ProbedAt, probe.RawSummary);
        var id = env.Ready(Worker);
        var before = env.Dump();
        var result = await env.Supervisor.StartExecution(id, Worker, env.Request(id));
        Assert.False(result.Succeeded);
        Assert.Equal("probe_required", result.Error!.Code);
        Assert.Contains(Worker.Value, result.Error.Message);
        Assert.Equal(before, env.Dump());
        Assert.Equal(0, env.Adapter.SpawnCalls);

        var human = env.Ready(HumanActor);
        var humanBefore = env.Dump();
        var humanResult = await env.Supervisor.StartExecution(human, HumanActor, env.Request(human));
        Assert.False(humanResult.Succeeded);
        Assert.Equal("actor_not_worker", humanResult.Error!.Code);
        Assert.Equal(humanBefore, env.Dump());
        Assert.Equal(0, env.Adapter.SpawnCalls);
    }

    [Fact]
    public async Task ManualMaxConcurrencyAppliesToASecondManualSpawn()
    {
        await using var env = await Environment.Create();
        var first = env.Ready(ManualActor);
        Assert.True((await env.Supervisor.StartExecution(first, ManualActor, env.Request(first))).Succeeded);
        var second = env.Ready(ManualActor);
        var refused = await env.Supervisor.StartExecution(second, ManualActor, env.Request(second));
        Assert.False(refused.Succeeded);
        Assert.Equal("max_concurrency", refused.Error!.Code);
        Assert.Equal(TicketStatus.Ready, env.Ticket(second).Status);
        Assert.Single(env.Sessions.GetByTicket(first));
        Assert.Empty(env.Sessions.GetByTicket(second));
    }

    [Fact]
    public async Task ManualInterruptEndsTheSessionAndInterruptsTheTicket()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        Assert.True((await env.Supervisor.StartExecution(id, ManualActor, env.Request(id))).Succeeded);
        var result = await env.Supervisor.InterruptExecution(id).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Equal(TicketStatus.Interrupted, env.Ticket(id).Status);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        Assert.NotNull(session.EndedAt);
        Assert.Equal("interrupted", session.Outcome);
        Assert.Null(session.ExitCode);
        var intent = env.IntentFor(session.SessionId);
        Assert.Equal("finished", intent!.State);
        Assert.Contains("manual_interrupt", env.IntentEventReason(session.SessionId));
        Assert.Contains("manual.interrupt", env.IntentEvidence(session.SessionId));
    }

    [Fact]
    public async Task ManualResumeOpensANewManualSession()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        Assert.True((await env.Supervisor.StartExecution(id, ManualActor, env.Request(id))).Succeeded);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded);
        var resumed = await env.Supervisor.ResumeExecution(id, ManualActor).WaitAsync(Timeout);
        Assert.True(resumed.Succeeded);
        Assert.Null(resumed.Completion);
        Assert.Equal(TicketStatus.InProgress, env.Ticket(id).Status);
        var history = env.Sessions.GetByTicket(id);
        Assert.Equal(2, history.Count);
        Assert.Equal("interrupted", history[0].Outcome);
        Assert.Equal(CliKind.Manual, history[1].CliKind);
        Assert.Equal("resume", history[1].Operation);
        Assert.Null(history[1].EndedAt);
        Assert.NotEqual(history[0].SessionId, history[1].SessionId);
        Assert.NotEqual(history[0].ExternalSessionId, history[1].ExternalSessionId);
        Assert.Equal("manual:" + history[1].SessionId.ToString("D"), history[1].ExternalSessionId);
        using var provenance = JsonDocument.Parse(history[1].CaptureProvenance);
        Assert.Equal("manual.v1", provenance.RootElement.GetProperty("Capture").GetString());
        Assert.Equal("resume", provenance.RootElement.GetProperty("Operation").GetString());
        Assert.Equal(0, env.Adapter.ResumeCalls);
    }

    [Fact]
    public async Task ManualSessionCannotBeResumedByAnotherActorOrByAProcessActor()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        Assert.True((await env.Supervisor.StartExecution(id, ManualActor, env.Request(id))).Succeeded);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded);
        var before = env.Dump();
        var other = await env.Supervisor.ResumeExecution(id, Worker).WaitAsync(Timeout);
        Assert.False(other.Succeeded);
        Assert.Equal("session_owner_mismatch", other.Error!.Code);
        Assert.Equal(before, env.Dump());
        Assert.Equal(0, env.Adapter.ResumeCalls);
    }

    [Fact]
    public async Task ReportRegistrationClosesTheOpenManualSessionAndFinishesItsIntent()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        Assert.True((await env.Supervisor.StartExecution(id, ManualActor, env.Request(id))).Succeeded);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        var report = await env.RegisterReport(id);
        var closed = env.Sessions.Get(session.SessionId)!;
        Assert.NotNull(closed.EndedAt);
        Assert.Equal("succeeded", closed.Outcome);
        Assert.Null(closed.ExitCode);
        var intent = env.IntentFor(session.SessionId);
        Assert.Equal("finished", intent!.State);
        Assert.Contains(report.ToString(), env.IntentEvidence(session.SessionId));
    }

    [Fact]
    public async Task ReportDoesNotCloseAProcessSession()
    {
        // The interruptible worker keeps its session open while the report is registered.
        await using var env = await Environment.Create("interruptible");
        var id = env.Ready(Worker);
        var started = await env.Supervisor.StartExecution(id, Worker, env.Request(id));
        Assert.True(started.Succeeded);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        await env.RegisterReport(id);
        // A process session keeps its own completion path: the report never touches it.
        var after = env.Sessions.Get(session.SessionId)!;
        Assert.Null(after.EndedAt);
        Assert.Equal("unknown", after.Outcome);
        Assert.True((await env.Supervisor.InterruptExecution(id)).Succeeded);
        await started.Completion!.WaitAsync(Timeout);
    }

    [Fact]
    public async Task AFailedReportDoesNotCloseTheManualSession()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        Assert.True((await env.Supervisor.StartExecution(id, ManualActor, env.Request(id))).Succeeded);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        // The report is rejected: the ticket is no longer in progress.
        env.Ticketing.Transition(id, TicketStatus.Interrupted, ManualActor, "test");
        await Assert.ThrowsAnyAsync<Exception>(() => env.RegisterReport(id));
        var open = env.Sessions.Get(session.SessionId)!;
        Assert.Null(open.EndedAt);
        Assert.Equal("unknown", open.Outcome);
    }

    private sealed class Environment : IAsyncDisposable
    {
        private readonly string databasePath = Path.Combine(Path.GetTempPath(), "kkt-manual-db-" + Guid.NewGuid() + ".db");
        private ServiceProvider provider = null!;
        public CountingAdapter Adapter { get; private set; } = null!;
        public ExecutionSupervisor Supervisor => provider.GetRequiredService<ExecutionSupervisor>();
        public RegistryService Registry => provider.GetRequiredService<RegistryService>();
        public TicketingService Ticketing => provider.GetRequiredService<TicketingService>();
        public ISessionRepository Sessions => provider.GetRequiredService<ISessionRepository>();
        public IExecutionIntentStore Intents => provider.GetRequiredService<IExecutionIntentStore>();
        /// <summary>Rewrites the probe snapshot carried by the execution projection.</summary>
        public Func<ExecutionActor, ProbeResult?, ProbeResult?>? ProbeOverride { get; set; }
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "kkt-manual-" + Guid.NewGuid());
        private string ConnectionString => new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = databasePath, Pooling = false }.ToString();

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
            services.AddVerificationSqlite(env.ConnectionString);
            services.AddAgentDispatchSqlite(env.ConnectionString,
                new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh"), scenario));
            services.AddSingleton<IWorkerAdapterResolver>(p =>
            {
                env.Adapter = new(new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh"), scenario)));
                return new WorkerAdapterResolver(new Dictionary<CliKind, IWorkerAdapter> { [CliKind.Fake] = env.Adapter });
            });
            // The projection is the dispatch boundary: a test may rewrite the probe it carries.
            services.AddSingleton<MeOwVERsE.KittenKitten.Registry.Application.ExecutionRegistry>();
            services.AddSingleton<IExecutionRegistry>(p => new ProbeRewritingRegistry(
                p.GetRequiredService<MeOwVERsE.KittenKitten.Registry.Application.ExecutionRegistry>(), env));
            env.provider = services.BuildServiceProvider();
            env.Registry.RegisterActor(new(Worker, "Fake", ActorKind.Cli, DateTimeOffset.UtcNow,
                CliKind.Fake, "fake-cli.sh", "probe"));
            await using var probeAdapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh")));
            var probe = await probeAdapter.ProbeAsync();
            env.Registry.UpdateProbe(Worker, new ProbeResult(CliKind.Fake, probe.Version, probe.AuthStatus, probe.Models, probe.ProbedAt, probe.RawSummary));
            env.Registry.SetState(Worker, ActorState.Active);
            env.Registry.RegisterActor(new(ManualActor, "Manual", ActorKind.Manual, DateTimeOffset.UtcNow,
                state: ActorState.Active));
            env.Registry.RegisterActor(new(HumanActor, "Human", ActorKind.Human, DateTimeOffset.UtcNow,
                state: ActorState.Active));
            _ = env.Supervisor;
            return env;
        }

        public TicketId Ready(ActorId? assignee = null)
        {
            var owner = assignee ?? Worker;
            var id = Ticketing.RegisterTicket("manual", owner, assignee: owner, instructionRef: "instruction.md").Value!.Id;
            Assert.True(Ticketing.Transition(id, TicketStatus.Ready, owner).Success);
            return id;
        }

        public void Execute(string sql)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        public Ticket Ticket(TicketId id) => provider.GetRequiredService<ITicketRepository>().Get(id)!;
        public SpawnRequest Request(TicketId id, string model = "fake-model") =>
            new(id.Value, "instruction.md", Directory, "workspace-write", model, "prompt.md");

        public async Task<Guid> RegisterReport(TicketId id)
        {
            var relative = $"Reports/{id.Value}/{Guid.NewGuid():N}.md";
            var target = Path.Combine(MewMew, relative);
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, "Manual work completed.\n");
            var service = provider.GetRequiredService<VerificationService>();
            var report = await service.RegisterReport(id, ManualActor, relative,
                new Claim[] { new FileExistsClaim("file.txt") }, Directory, mewMewRoot: MewMew);
            return report.ReportId;
        }

        public string MewMew => Path.Combine(Directory, "MewMew");

        public ExecutionIntent? IntentFor(Guid attempt) => Intents.ForAttempt(attempt);

        public string IntentEvidence(Guid attempt)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COALESCE(completion_evidence,'') FROM execution_intents WHERE attempt_id=$id";
            command.Parameters.AddWithValue("$id", attempt.ToString());
            return (string)(command.ExecuteScalar() ?? "");
        }

        public string IntentEventReason(Guid attempt)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT reason FROM execution_intent_events WHERE attempt_id=$id ORDER BY rowid DESC LIMIT 1";
            command.Parameters.AddWithValue("$id", attempt.ToString());
            return (string)(command.ExecuteScalar() ?? "");
        }

        public string DumpCliKind()
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT cli_kind FROM execution_intents";
            return (string)(command.ExecuteScalar() ?? "");
        }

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

        public Microsoft.Data.Sqlite.SqliteConnection Open()
        { var connection = new Microsoft.Data.Sqlite.SqliteConnection(ConnectionString); connection.Open(); return connection; }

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
        public int ResumeCalls { get; private set; }
        public Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default) => inner.ProbeAsync(cancellationToken);
        public Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default)
        { SpawnCalls++; return inner.SpawnAsync(request, cancellationToken); }
        public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default)
        { ResumeCalls++; return inner.ResumeAsync(request, cancellationToken); }
        public Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default) =>
            inner.InterruptAsync(sessionRef, cancellationToken);
    }
}
