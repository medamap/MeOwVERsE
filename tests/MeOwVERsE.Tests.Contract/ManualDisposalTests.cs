using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Verification.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// MANUAL-DISP-1: a manual intent must not fence a launch, an interrupt must not strand an
/// intent in "stopping", and a manual intent already in "stopping" must have a disposal path.
/// </summary>
public sealed class ManualDisposalTests
{
    private static readonly ActorId ManualActor = new("manual-worker");
    private static readonly ActorId Worker = new("fake-worker");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [Fact(DisplayName = "MANUAL-DISP-1/1: an open manual session does not fence a process spawn on another ticket")]
    public async Task AnOpenManualSessionDoesNotFenceAProcessSpawnOnAnotherTicket()
    {
        await using var env = await Environment.Create();
        var manual = env.Ready(ManualActor);
        Assert.True((await env.Supervisor.StartExecution(manual, ManualActor, env.Request(manual))).Succeeded);
        var session = Assert.Single(env.Sessions.GetByTicket(manual));
        // The manual intent stays non-terminal: the session is open and the intent is accepted.
        Assert.Equal("accepted", env.IntentFor(session.SessionId)!.State);
        // The workspace is free again, so the next spawn reaches the intent INSERT.
        Assert.True(env.Ticketing.Transition(manual, TicketStatus.Interrupted, ManualActor, "the operator parked the ticket").Success);
        Assert.Equal(TicketStatus.Interrupted, env.Ticket(manual).Status);

        var other = env.Ready(Worker);
        var result = await env.Supervisor.StartExecution(other, Worker, env.Request(other));
        // A manual intent fences no launch: the spawn is admitted and the worker starts.
        Assert.True(result.Succeeded);
        Assert.Equal(1, env.Adapter.SpawnCalls);
        // The manual intent is untouched by the spawn that followed it.
        Assert.Equal("accepted", env.IntentFor(session.SessionId)!.State);
    }

    [Fact(DisplayName = "MANUAL-DISP-1/2: a failed ticket transition leaves the manual intent exactly as it was")]
    public async Task AFailedTicketTransitionLeavesTheManualIntentExactlyAsItWas()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        Assert.True((await env.Supervisor.StartExecution(id, ManualActor, env.Request(id))).Succeeded);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        var intent = env.IntentFor(session.SessionId)!;
        Assert.Equal("accepted", intent.State);
        // The ticket is parked at Ready: Ready -> Interrupted is forbidden.
        env.Execute($"UPDATE tickets SET status='ready' WHERE ticket_id='{id.Value}'");
        Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);

        var refused = await env.Supervisor.InterruptExecution(id).WaitAsync(Timeout);
        Assert.False(refused.Succeeded);
        Assert.Equal("transition_failed", refused.Error!.Code);
        // The intent change to "stopping" never happened: it is stranded nowhere.
        Assert.Equal("accepted", env.IntentFor(session.SessionId)!.State);
        var still = env.Sessions.Get(session.SessionId)!;
        Assert.Null(still.EndedAt);
        Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);
        // A failed interrupt observes nothing: there is no stopping state to report.
        Assert.Empty(env.Observer.Observations.Where(o => o.Boundary == "stopping"));

        // The ticket is workable again: the interrupt completes the disposal.
        env.Execute($"UPDATE tickets SET status='in_progress' WHERE ticket_id='{id.Value}'");
        var retried = await env.Supervisor.InterruptExecution(id).WaitAsync(Timeout);
        Assert.True(retried.Succeeded);
        Assert.Equal("finished", env.IntentFor(session.SessionId)!.State);
        var ended = env.Sessions.Get(session.SessionId)!;
        Assert.NotNull(ended.EndedAt);
        Assert.Equal("interrupted", ended.Outcome);
        Assert.Equal(TicketStatus.Interrupted, env.Ticket(id).Status);
        // Exactly one "stopping" observation, and it carries the intent in the stopping state.
        var observed = Assert.Single(env.Observer.Observations.Where(o => o.Boundary == "stopping"));
        Assert.Equal("stopping", observed.Intent.State);
    }

    [Fact(DisplayName = "MANUAL-DISP-1/3: a manual intent stranded in stopping is disposed of by execution resolve")]
    public async Task AManualIntentStrandedInStoppingIsDisposedOfByResolve()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        Assert.True((await env.Supervisor.StartExecution(id, ManualActor, env.Request(id))).Succeeded);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        // A pre-fix build left the intent in "stopping" while the session stayed open.
        var intent = env.Intents.Change(env.IntentFor(session.SessionId)!, "stopping", DateTimeOffset.UtcNow, "interrupt_requested");
        Assert.Equal("stopping", intent.State);
        Assert.Equal(TicketStatus.InProgress, env.Ticket(id).Status);

        // A manual session has no process exit to evidence: only the absent result qualifies.
        var refused = Assert.Throws<InvalidOperationException>(() => env.Supervisor.ResolveExecution(intent.IntentId, intent.Version, ManualActor,
            new("completed_with_evidence", "the worker finished", "the exit status was observed", true, 0, DateTimeOffset.UtcNow)));
        Assert.Contains("Resolution does not match acceptance state.", refused.Message);
        Assert.Equal("stopping", env.IntentFor(session.SessionId)!.State);

        var resolved = env.Supervisor.ResolveExecution(intent.IntentId, intent.Version, ManualActor,
            new("result_unknown", "the manual session has no worker to wait for",
                "the manual session record is the whole evidence; no process exit exists", true));
        Assert.Equal("finished", resolved.State);
        var ended = env.Sessions.Get(session.SessionId)!;
        Assert.NotNull(ended.EndedAt);
        Assert.Equal("unknown", ended.Outcome);
        Assert.Null(ended.ExitCode);
        Assert.Equal(TicketStatus.Interrupted, env.Ticket(id).Status);

        // The disposal released the project: a new spawn is admitted.
        var other = env.Ready(Worker);
        var spawned = await env.Supervisor.StartExecution(other, Worker, env.Request(other));
        Assert.True(spawned.Succeeded);
        Assert.Equal(1, env.Adapter.SpawnCalls);
    }

    [Fact(DisplayName = "MANUAL-DISP-1/4: a stopping intent of a non-manual session still refuses the resolution")]
    public async Task AStoppingIntentOfANonManualSessionStillRefusesTheResolution()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(Worker);
        // A process session with its own intent: the intent reaches "stopping" and stays there.
        var session = env.OpenProcessSession(id, Worker);
        var intent = env.Intents.Change(env.Intents.ForAttempt(session.SessionId)!, "stopping", DateTimeOffset.UtcNow, "interrupt_requested");
        Assert.Equal("stopping", intent.State);
        Assert.Equal(CliKind.Fake, env.Sessions.Get(session.SessionId)!.CliKind);

        var error = Assert.Throws<InvalidOperationException>(() => env.Supervisor.ResolveExecution(intent.IntentId, intent.Version, Worker,
            new("result_unknown", "unknown", "the worker is gone", true)));
        Assert.Contains("execution_intent_conflict", error.Message);
        // The refusal changed nothing.
        Assert.Equal("stopping", env.IntentFor(session.SessionId)!.State);
        Assert.Null(env.Sessions.Get(session.SessionId)!.EndedAt);
        Assert.Equal(TicketStatus.Ready, env.Ticket(id).Status);
    }

    [Fact(DisplayName = "MANUAL-DISP-1/5: a migrated database stops fencing manual intents")]
    public void AMigratedDatabaseStopsFencingManualIntents()
    {
        using var fixture = new MigrationFixture();
        using (var database = new SqliteTicketingDatabase(fixture.Connection)) { }

        Assert.Equal("27", fixture.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("1", fixture.Scalar("SELECT count(*) FROM meta WHERE key='migration:0027'"));
        var definition = fixture.Scalar("SELECT sql FROM sqlite_master WHERE type='index' AND name='execution_project_active'");
        Assert.Contains("cli_kind<>'manual'", definition);
        Assert.Contains("execution_intents(project_key)", definition);
        Assert.Equal("[]", fixture.Rows("PRAGMA foreign_key_check"));
    }

    [Fact(DisplayName = "MANUAL-DISP-1/5: a v26 database carries the old index and the migration replaces it")]
    public void AV26DatabaseCarriesTheOldIndexAndTheMigrationReplacesIt()
    {
        using var fixture = new MigrationFixture();
        // Before the migration the index fences manual intents as well.
        var before = fixture.Scalar("SELECT sql FROM sqlite_master WHERE type='index' AND name='execution_project_active'");
        Assert.DoesNotContain("cli_kind<>'manual'", before);

        using (var database = new SqliteTicketingDatabase(fixture.Connection)) { }

        Assert.Equal("27", fixture.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("1", fixture.Scalar("SELECT count(*) FROM meta WHERE key='migration:0027'"));
        var after = fixture.Scalar("SELECT sql FROM sqlite_master WHERE type='index' AND name='execution_project_active'");
        Assert.Contains("cli_kind<>'manual'", after);
        Assert.Equal("[]", fixture.Rows("PRAGMA foreign_key_check"));
    }

    [Fact(DisplayName = "MANUAL-DISP-1/5: a fresh database carries the same index definition")]
    public void AFreshDatabaseCarriesTheSameIndexDefinition()
    {
        using var fixture = new MigrationFixture(atV26: false);
        using (var database = new SqliteTicketingDatabase(fixture.Connection)) { }

        Assert.Equal("27", fixture.Scalar("SELECT value FROM meta WHERE key='schema_version'"));
        var definition = fixture.Scalar("SELECT sql FROM sqlite_master WHERE type='index' AND name='execution_project_active'");
        Assert.Contains("cli_kind<>'manual'", definition);
        Assert.Equal("[]", fixture.Rows("PRAGMA foreign_key_check"));
    }

    private sealed class Environment : IAsyncDisposable
    {
        private readonly string databasePath = Path.Combine(Path.GetTempPath(), "kkt-manual-disposal-db-" + Guid.NewGuid() + ".db");
        private ServiceProvider provider = null!;
        public CountingAdapter Adapter { get; private set; } = null!;
        public RecordingObserver Observer { get; } = new();
        public ExecutionSupervisor Supervisor => provider.GetRequiredService<ExecutionSupervisor>();
        public RegistryService Registry => provider.GetRequiredService<RegistryService>();
        public TicketingService Ticketing => provider.GetRequiredService<TicketingService>();
        public ISessionRepository Sessions => provider.GetRequiredService<ISessionRepository>();
        public IExecutionIntentStore Intents => provider.GetRequiredService<IExecutionIntentStore>();
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "kkt-manual-disposal-" + Guid.NewGuid());
        private string ConnectionString => new SqliteConnectionStringBuilder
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
            services.AddSingleton<MeOwVERsE.KittenKitten.Registry.Application.ExecutionRegistry>();
            services.AddSingleton<IExecutionRegistry>(p => new RegistryProjection(
                p.GetRequiredService<MeOwVERsE.KittenKitten.Registry.Application.ExecutionRegistry>()));
            services.AddSingleton<IExecutionObserver>(env.Observer);
            env.provider = services.BuildServiceProvider();
            env.Registry.RegisterActor(new(Worker, "Fake", ActorKind.Cli, DateTimeOffset.UtcNow,
                CliKind.Fake, "fake-cli.sh", "probe"));
            await using var probeAdapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh")));
            var probe = await probeAdapter.ProbeAsync();
            env.Registry.UpdateProbe(Worker, new ProbeResult(CliKind.Fake, probe.Version, probe.AuthStatus, probe.Models, probe.ProbedAt, probe.RawSummary));
            env.Registry.SetState(Worker, ActorState.Active);
            env.Registry.RegisterActor(new(ManualActor, "Manual", ActorKind.Manual, DateTimeOffset.UtcNow,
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

        public ExecutionIntent? IntentFor(Guid attempt) => Intents.ForAttempt(attempt);

        /// <summary>Records a process session and its intent without a worker: the intent
        /// reaches "accepted" with the attempt bound, so a later change to "stopping" is legal.</summary>
        public ExecutionSession OpenProcessSession(TicketId id, ActorId actor)
        {
            var reserved = Intents.Reserve("process-intent", id, actor, "fake", "spawn", Directory, "{}", "now", null, null, DateTimeOffset.UtcNow);
            var session = new ExecutionSession(reserved.ProposedAttemptId, "external-" + reserved.ProposedAttemptId, id, actor,
                CliKind.Fake, "fake-model", DateTimeOffset.UtcNow, "process.v1");
            Sessions.Create(session);
            Intents.Change(reserved, "launching", DateTimeOffset.UtcNow, "launch_authorized");
            Intents.Change(Intents.Get(reserved.IntentId)!, "accepted", DateTimeOffset.UtcNow, "attempt_accepted", attempt: session.SessionId);
            return session;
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

    /// <summary>Delegates to the registry projection without rewriting it.</summary>
    private sealed class RegistryProjection(IExecutionRegistry inner) : IExecutionRegistry
    {
        public ExecutionActor? GetExecutionActor(string actorId) => inner.GetExecutionActor(actorId);
        public void UpdateProbe(string actorId, ProbeResult probe) => inner.UpdateProbe(actorId, probe);
    }

    /// <summary>Records every observed boundary and the intent it carried.</summary>
    private sealed class RecordingObserver : IExecutionObserver
    {
        public List<(string Boundary, ExecutionIntent Intent)> Observations { get; } = [];
        public Task Observe(string boundary, ExecutionIntent intent)
        { Observations.Add((boundary, intent)); return Task.CompletedTask; }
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

    /// <summary>The migration fixture: a project database built at schema v26.</summary>
    private sealed class MigrationFixture : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "manual-disp-1-v26-" + Guid.NewGuid());
        public string Connection => new SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

        /// <summary>Builds the fixture at schema v26, the version before the index change.</summary>
        public MigrationFixture() : this(true) { }

        /// <summary>Builds the fixture empty, so the first open creates the database from scratch.</summary>
        public MigrationFixture(bool atV26)
        {
            Directory.CreateDirectory(directory);
            if (!atV26) return;
            Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
            var migrations = (string[])typeof(SqliteTicketingDatabase)
                .GetField("Migrations", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
            foreach (var migration in migrations.Take(26)) Sql(migration);
            Sql("INSERT INTO meta VALUES('schema_version','26')");
            // A v26 database carries the index of its own time: it fenced manual intents as well.
            Sql("""
                DROP INDEX execution_project_active;
                CREATE UNIQUE INDEX execution_project_active ON execution_intents(project_key)
                    WHERE state IN ('reserved','launching','accepted','stopping','uncertain');
                """);
        }

        public void Sql(string sql)
        {
            using var connection = new SqliteConnection(Connection); connection.Open();
            using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
        }

        public string Scalar(string sql)
        {
            using var connection = new SqliteConnection(Connection); connection.Open();
            using var command = connection.CreateCommand(); command.CommandText = sql;
            var value = command.ExecuteScalar();
            return value switch { null => "", long number => number.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => value.ToString() ?? "" };
        }

        public string Rows(string sql)
        {
            using var connection = new SqliteConnection(Connection); connection.Open();
            using var command = connection.CreateCommand(); command.CommandText = sql;
            using var reader = command.ExecuteReader(); var rows = new List<object?[]>();
            while (reader.Read())
            {
                var row = new object[reader.FieldCount]; reader.GetValues(row);
                rows.Add(row.Select(value => value is DBNull ? null : value).ToArray());
            }
            return JsonSerializer.Serialize(rows);
        }

        public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(directory, true); }
    }
}
