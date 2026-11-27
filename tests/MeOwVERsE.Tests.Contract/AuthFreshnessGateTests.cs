using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.Common.Domain;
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

/// <summary>AUTH-1: an AGY actor must hold a fresh authenticated probe snapshot before it is dispatched.</summary>
public sealed class AuthFreshnessGateTests
{
    private static readonly ActorId AgyWorker = new("agy-worker");
    private static readonly ActorId ManualActor = new("manual-worker");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-27T00:00:00Z");

    [Fact(DisplayName = "AUTH-1(a): a fresh valid snapshot is trusted and no probe runs again")]
    public async Task FreshValidSnapshotSkipsTheProbe()
    {
        await using var env = await Environment.Create();
        env.StoredProbe = env.Snapshot("valid", Now.AddHours(-1));
        var id = env.Ready();
        var result = await env.Start(id);
        Assert.True(result.Succeeded);
        await result.Completion!.WaitAsync(Timeout);
        Assert.Equal(0, env.Adapter.ProbeCalls);
        Assert.Equal(1, env.Adapter.SpawnCalls);
    }

    [Fact(DisplayName = "AUTH-1(b): a stale snapshot is replaced by a fresh authenticated probe")]
    public async Task StaleSnapshotIsReplacedByAFreshProbe()
    {
        await using var env = await Environment.Create();
        env.StoredProbe = env.Snapshot("valid", Now.AddHours(-25));
        var id = env.Ready();
        var result = await env.Start(id);
        Assert.True(result.Succeeded);
        await result.Completion!.WaitAsync(Timeout);
        Assert.Equal(1, env.Adapter.ProbeCalls);
        Assert.Equal(1, env.Adapter.SpawnCalls);
        // The stored snapshot is the fresh one, not the stale one that was there before.
        var stored = env.Registry.GetActor(AgyWorker)!.ProbeSnapshot!;
        Assert.True(stored.IsAuthenticated);
        Assert.Equal(env.Adapter.ProbeAt, stored.ProbedAt);
        Assert.NotEqual(Now.AddHours(-25), stored.ProbedAt);
    }

    [Fact(DisplayName = "AUTH-1(c): a stale snapshot and an unauthenticated probe fail fast")]
    public async Task StaleSnapshotAndUnauthenticatedProbeFailFast()
    {
        await using var env = await Environment.Create();
        env.StoredProbe = env.Snapshot("valid", Now.AddHours(-25));
        env.Adapter.ProbeResult = env.Snapshot("unknown", Now);
        var id = env.Ready();
        var result = await env.Start(id);
        Assert.False(result.Succeeded);
        Assert.Equal("auth_required", result.Error!.Code);
        Assert.Equal(ErrorKind.auth, result.Error.Kind);
        Assert.Equal($"Actor '{AgyWorker.Value}' requires sign-in. Sign in with 'agy acp --login' (the boss's step), then probe again.",
            result.Error.Message);
        // The admission failure leaves the ticket untouched and creates no session.
        Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);
        Assert.Empty(env.Sessions.GetByTicket(id));
        Assert.Equal(0, env.Adapter.SpawnCalls);
        Assert.Equal(1, env.Adapter.ProbeCalls);
    }

    [Fact(DisplayName = "AUTH-1(d): a missing snapshot and an unauthenticated probe fail fast")]
    public async Task MissingSnapshotAndUnauthenticatedProbeFailFast()
    {
        await using var env = await Environment.Create();
        env.StoredProbe = null;
        env.Adapter.ProbeResult = env.Snapshot("unknown", Now);
        var id = env.Ready();
        var result = await env.Start(id);
        Assert.False(result.Succeeded);
        Assert.Equal("auth_required", result.Error!.Code);
        Assert.Equal(ErrorKind.auth, result.Error.Kind);
        Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);
        Assert.Empty(env.Sessions.GetByTicket(id));
        Assert.Equal(0, env.Adapter.SpawnCalls);
        Assert.Equal(1, env.Adapter.ProbeCalls);
    }

    [Fact(DisplayName = "AUTH-1(e): a non-AGY process actor keeps the existing gate behavior")]
    public async Task NonAgyProcessActorIsNotReprobed()
    {
        await using var env = await Environment.Create(cliKind: CliKind.Fake);
        env.StoredProbe = env.Snapshot("valid", Now.AddHours(-25));
        var id = env.Ready();
        var result = await env.Start(id);
        Assert.True(result.Succeeded);
        await result.Completion!.WaitAsync(Timeout);
        Assert.Equal(0, env.Adapter.ProbeCalls);
        Assert.Equal(1, env.Adapter.SpawnCalls);
    }

    [Fact(DisplayName = "AUTH-1(f): the resume entry applies the same freshness gate")]
    public async Task ResumeAppliesTheSameFreshnessGate()
    {
        await using var env = await Environment.Create();
        env.StoredProbe = env.Snapshot("valid", Now);
        var id = env.Ready();
        var started = await env.Start(id);
        Assert.True(started.Succeeded);
        await started.Completion!.WaitAsync(Timeout);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Interrupted, AgyWorker, "test interruption").Success);
        // The stored snapshot went stale while the ticket was interrupted.
        env.StoredProbe = env.Snapshot("valid", Now.AddHours(-25));
        env.Adapter.ProbeResult = env.Snapshot("valid", Now);
        var resumed = await env.Supervisor.ResumeExecution(id, AgyWorker).WaitAsync(Timeout);
        Assert.True(resumed.Succeeded);
        Assert.Equal(1, env.Adapter.ProbeCalls);
        Assert.Equal(1, env.Adapter.ResumeCalls);
        var stored = env.Registry.GetActor(AgyWorker)!.ProbeSnapshot!;
        Assert.Equal(env.Adapter.ProbeAt, stored.ProbedAt);
    }

    [Fact(DisplayName = "AUTH-1(f): the resume entry fails fast on an unauthenticated probe")]
    public async Task ResumeFailsFastOnAnUnauthenticatedProbe()
    {
        await using var env = await Environment.Create();
        env.StoredProbe = env.Snapshot("valid", Now);
        var id = env.Ready();
        var started = await env.Start(id);
        Assert.True(started.Succeeded);
        await started.Completion!.WaitAsync(Timeout);
        Assert.True(env.Ticketing.Transition(id, TicketStatus.Interrupted, AgyWorker, "test interruption").Success);
        env.StoredProbe = env.Snapshot("valid", Now.AddHours(-25));
        env.Adapter.ProbeResult = env.Snapshot("unknown", Now);
        var resumed = await env.Supervisor.ResumeExecution(id, AgyWorker).WaitAsync(Timeout);
        Assert.False(resumed.Succeeded);
        Assert.Equal("auth_required", resumed.Error!.Code);
        Assert.Equal(ErrorKind.auth, resumed.Error.Kind);
        // The ticket keeps its interrupted state and no new attempt is recorded.
        Assert.Equal(TicketStatus.Interrupted, env.Ticket(id).Status);
        Assert.Single(env.Sessions.GetByTicket(id));
        Assert.Equal(0, env.Adapter.ResumeCalls);
        Assert.Equal(1, env.Adapter.ProbeCalls);
    }

    [Fact(DisplayName = "AUTH-1(h): a manual actor is unaffected by the pre-step")]
    public async Task ManualActorIsUnaffectedByThePreStep()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        var result = await env.Supervisor.StartExecution(id, ManualActor, env.Request(id)).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Null(result.Completion);
        Assert.Equal(0, env.Adapter.ProbeCalls);
        Assert.Equal(0, env.Adapter.SpawnCalls);
        Assert.Equal(TicketStatus.InProgress, env.Ticket(id).Status);
    }

    [Fact(DisplayName = "AUTH-1: a probe that throws keeps the existing probe_required verdict")]
    public async Task AThrowingProbeFallsThroughToTheExistingVerdict()
    {
        await using var env = await Environment.Create();
        // The stored snapshot is stale and no longer authenticated, so the verdict is probe_required.
        env.StoredProbe = env.Snapshot("unknown", Now.AddHours(-25));
        env.Adapter.ProbeThrows = true;
        var id = env.Ready();
        var result = await env.Start(id);
        // The pre-step invents no code of its own: probe_required still applies.
        Assert.False(result.Succeeded);
        Assert.Equal("probe_required", result.Error!.Code);
        Assert.Equal(ErrorKind.unknown, result.Error.Kind);
        Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);
        Assert.Empty(env.Sessions.GetByTicket(id));
        Assert.Equal(0, env.Adapter.SpawnCalls);
    }

    [Fact(DisplayName = "AUTH-1B: a throwing probe never admits on an authenticated but stale snapshot")]
    public async Task AThrowingProbeDoesNotAdmitOnAStaleAuthenticatedSnapshot()
    {
        await using var env = await Environment.Create();
        // The snapshot is still authenticated but older than the freshness window: it is untrusted.
        env.StoredProbe = env.Snapshot("valid", Now.AddHours(-25));
        env.Adapter.ProbeThrows = true;
        var id = env.Ready();
        var result = await env.Start(id);
        // A failed re-probe leaves no fresh evidence: the spawn is refused, not admitted.
        Assert.False(result.Succeeded);
        Assert.Equal("probe_required", result.Error!.Code);
        Assert.Equal(ErrorKind.unknown, result.Error.Kind);
        Assert.Equal($"A fresh authenticated probe could not be completed for actor '{AgyWorker.Value}'. Probe again.",
            result.Error.Message);
        // The failure leaves the ticket untouched and creates no session.
        Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);
        Assert.Empty(env.Sessions.GetByTicket(id));
        // The adapter's spawn is never reached: the same adapter whose probe failed is not used.
        Assert.Equal(0, env.Adapter.SpawnCalls);
        Assert.Equal(1, env.Adapter.ProbeCalls);
    }

    private sealed class Environment : IAsyncDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "kkt-auth1-" + Guid.NewGuid());
        private readonly string databasePath = Path.Combine(Path.GetTempPath(), "kkt-auth1-db-" + Guid.NewGuid() + ".db");
        private ServiceProvider provider = null!;
        public CountingAdapter Adapter { get; private set; } = null!;
        public ExecutionSupervisor Supervisor => provider.GetRequiredService<ExecutionSupervisor>();
        public RegistryService Registry => provider.GetRequiredService<RegistryService>();
        public TicketingService Ticketing => provider.GetRequiredService<TicketingService>();
        public ISessionRepository Sessions => provider.GetRequiredService<ISessionRepository>();
        /// <summary>The probe snapshot the registry projection carries; null means never probed.</summary>
        public ProbeResult? StoredProbe { get; set; }
        /// <summary>The CLI kind of the registered actor; the snapshot must carry the same kind.</summary>
        public CliKind CliKind { get; private set; } = CliKind.Antigravity;
        public DateTimeOffset UtcNow => Now;

        public static async Task<Environment> Create(CliKind cliKind = CliKind.Antigravity)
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
            // The clock is registered first: the freshness window is measured against it.
            services.AddSingleton<IClock>(new FixedClock());
            services.AddRegistrySqlite(env.ConnectionString);
            services.AddAgentDispatchSqlite(env.ConnectionString,
                new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh")));
            services.AddSingleton<IWorkerAdapterResolver>(p =>
            {
                env.Adapter = new CountingAdapter { CliKind = cliKind };
                return new WorkerAdapterResolver(new Dictionary<CliKind, IWorkerAdapter> { [cliKind] = env.Adapter });
            });
            // The projection is the dispatch boundary: a test may rewrite the probe it carries.
            services.AddSingleton<MeOwVERsE.KittenKitten.Registry.Application.ExecutionRegistry>();
            services.AddSingleton<IExecutionRegistry>(p => new ProbeRewritingRegistry(
                p.GetRequiredService<MeOwVERsE.KittenKitten.Registry.Application.ExecutionRegistry>(), env));
            env.provider = services.BuildServiceProvider();
            env.CliKind = cliKind;
            env.StoredProbe = env.Snapshot("valid", Now);
            env.Registry.RegisterActor(new(AgyWorker, "Agy", ActorKind.Cli, Now,
                cliKind, "agy", "probe"));
            env.Registry.RegisterActor(new(ManualActor, "Manual", ActorKind.Manual, Now,
                state: ActorState.Active));
            // The registry keeps an active CLI actor authenticated; the projection carries the probe state.
            env.Registry.UpdateProbe(AgyWorker, env.StoredProbe);
            env.Registry.SetState(AgyWorker, ActorState.Active);
            _ = env.Supervisor;
            return env;
        }

        public ProbeResult Snapshot(string authStatus, DateTimeOffset probedAt) =>
            new(CliKind, "agy 1.5.12-fake", authStatus, ["model-a"], probedAt, "summary");

        public TicketId Ready(ActorId? assignee = null)
        {
            var owner = assignee ?? AgyWorker;
            var id = Ticketing.RegisterTicket("auth", owner, assignee: owner, instructionRef: "instruction.md").Value!.Id;
            Assert.True(Ticketing.Transition(id, TicketStatus.Ready, owner).Success);
            return id;
        }

        public Ticket Ticket(TicketId id) => provider.GetRequiredService<ITicketRepository>().Get(id)!;
        public SpawnRequest Request(TicketId id, string model = "fake-model") =>
            new(id.Value, "instruction.md", Directory, "workspace-write", model, "prompt.md");
        public Task<ExecutionResult> Start(TicketId id, string model = "fake-model") =>
            Supervisor.StartExecution(id, AgyWorker, Request(id, model)).WaitAsync(Timeout);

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

        private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
    }

    /// <summary>The supervisor clock; the freshness window is measured against it.</summary>
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>Delegates to the registry projection and may rewrite the probe snapshot it carries.</summary>
    private sealed class ProbeRewritingRegistry(IExecutionRegistry inner, Environment env) : IExecutionRegistry
    {
        public ExecutionActor? GetExecutionActor(string actorId)
        {
            var actor = inner.GetExecutionActor(actorId);
            if (actor is null) return actor;
            return actor with { ProbeSnapshot = env.StoredProbe };
        }

        public void UpdateProbe(string actorId, ProbeResult probe)
        {
            env.StoredProbe = probe;
            inner.UpdateProbe(actorId, probe);
        }
    }

    /// <summary>Counts the calls the freshness gate makes and answers with a scripted probe.</summary>
    private sealed class CountingAdapter : IWorkerAdapter
    {
        public int ProbeCalls { get; private set; }
        public int SpawnCalls { get; private set; }
        public int ResumeCalls { get; private set; }
        public DateTimeOffset ProbeAt { get; set; } = Now;
        /// <summary>The CLI kind the scripted probe carries; it must match the registered actor.</summary>
        public CliKind CliKind { get; set; } = CliKind.Antigravity;
        /// <summary>The probe the adapter answers with; a fresh authenticated one by default.</summary>
        public ProbeResult? ProbeResult { get; set; }
        public bool ProbeThrows { get; set; }

        public Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
        {
            ProbeCalls++;
            if (ProbeThrows) throw new InvalidOperationException("probe failed");
            return Task.FromResult(ProbeResult ?? new ProbeResult(CliKind, "agy 1.5.12-fake", "valid",
                ["model-a"], ProbeAt, "summary"));
        }

        public Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default)
        {
            SpawnCalls++;
            var completion = Task.FromResult(new WorkerCompletion(0, false, null, [], []));
            return Task.FromResult(new SpawnResult("agy-session", DateTimeOffset.UtcNow, null, completion)
            { InterruptOwnedRun = _ => Task.FromResult(new InterruptResult(true, null)) });
        }

        public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default)
        {
            ResumeCalls++;
            var completion = Task.FromResult(new WorkerCompletion(0, false, null, [], []));
            return Task.FromResult(new SpawnResult(request.RecordedSessionId, DateTimeOffset.UtcNow, null, completion)
            { InterruptOwnedRun = _ => Task.FromResult(new InterruptResult(true, null)) });
        }

        public Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default) =>
            Task.FromResult(new InterruptResult(true, null));
    }
}
