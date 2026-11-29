using System.Diagnostics;
using System.Reflection;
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
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// PROC-1: the worker process PID travels from the adapter to the persisted session record
/// (schema v25). The migration keeps every existing column in place and appends the new one.
/// </summary>
public sealed class WorkerProcessPidTests : IDisposable
{
    private static readonly ActorId Worker = new("fake-worker");
    private static readonly ActorId ManualActor = new("manual-worker");
    private const string ExistingId = "11111111-2222-4333-8444-555555555555";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "proc1-" + Guid.NewGuid());
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public WorkerProcessPidTests() => Directory.CreateDirectory(directory);
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(directory, true); }

    private void Sql(string sql)
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private string Rows(string sql)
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
    private string[] Migrations() => (string[])typeof(SqliteTicketingDatabase)
        .GetField("Migrations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    /// <summary>Builds a datastore at schema v24 with one recorded attempt.</summary>
    private void CreateV24()
    {
        var migrations = Migrations();
        Assert.Equal(27, migrations.Length);
        Sql("CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL)");
        foreach (var migration in migrations.Take(24)) Sql(migration);
        Sql("INSERT INTO meta VALUES('schema_version','24')");
        Sql("""
            INSERT INTO actors(actor_id,display_name,actor_kind,state,is_boss,created_at,updated_at)
                VALUES('fake-worker','Fake','cli','active',0,'created','updated');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('KKT-0001','legacy ticket','implement','ready','created','updated');
            INSERT INTO external_sessions(external_session_pk,external_session_id,ticket_id,owner_actor_id,cli_kind,first_observed_at,recorded_at)
                VALUES('body-0001','external-0001','KKT-0001','fake-worker','fake','created','recorded');
            INSERT INTO session_attempts(attempt_id,external_session_pk,attempt_no,ticket_id,worker_actor_id,cli_kind,model,
                started_at,capture_provenance,operation,outcome,recorded_order)
                VALUES('attempt-0001','body-0001',1,'KKT-0001','fake-worker','fake','fake-model','created','legacy','spawn','unknown',1);
            """);
    }

    [Fact(DisplayName = "T-PROC1-01: v24 migrates to v25 and keeps the pre-existing attempt with a null PID")]
    public void V24MigratesToV25AndKeepsExistingAttempts()
    {
        CreateV24();
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[\"27\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0025'"));
        // The new column exists on the attempt table.
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM pragma_table_info('session_attempts') WHERE name='worker_pid'"));
        // The pre-existing attempt is preserved and reads back with a null PID.
        Assert.Equal("[[\"attempt-0001\"]]", Rows("SELECT attempt_id FROM session_attempts ORDER BY attempt_id"));
        Assert.Equal("[[null]]", Rows("SELECT worker_pid FROM session_attempts ORDER BY attempt_id"));
        Assert.Equal("[[null]]", Rows("SELECT worker_pid FROM sessions ORDER BY session_id"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact(DisplayName = "T-PROC1-01: the sessions view exposes worker_pid as its last column")]
    public void TheSessionsViewExposesWorkerPidAsItsLastColumn()
    {
        CreateV24();
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('sessions')";
        using var reader = command.ExecuteReader();
        var columns = new List<string>();
        while (reader.Read()) columns.Add(reader.GetString(0));
        Assert.Equal("worker_pid", columns[^1]);
        // Every column that existed before v25 keeps its name and its position.
        Assert.Equal(new[] { "session_id", "external_session_id", "ticket_id", "worker_actor_id", "cli_kind",
            "model", "started_at", "ended_at", "exit_code", "error_kind", "capture_provenance",
            "external_session_pk", "attempt_no", "recorded_order", "legacy_order", "operation", "outcome", "worker_pid" },
            columns);
    }

    [Fact(DisplayName = "T-PROC1-01: a fresh database is created directly at v25")]
    public void FreshDatabaseIsCreatedAtV25()
    {
        using (var database = new SqliteTicketingDatabase(Connection)) { }

        Assert.Equal("[[\"27\"]]", Rows("SELECT value FROM meta WHERE key='schema_version'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM pragma_table_info('session_attempts') WHERE name='worker_pid'"));
        Assert.Equal("[[1]]", Rows("SELECT count(*) FROM meta WHERE key='migration:0025'"));
        Assert.Equal("[]", Rows("PRAGMA foreign_key_check"));
    }

    [Fact(DisplayName = "T-PROC1-02: the session repository round-trips the worker PID")]
    public void TheRepositoryRoundTripsTheWorkerPid()
    {
        using var database = new SqliteTicketingDatabase(Connection);
        var repository = new SqliteSessionRepository(database);
        var withPidTicket = RegisterTicketAndActor(Connection, "KKT-0001");
        var withoutPidTicket = RegisterTicketAndActor(Connection, "KKT-0002");

        var withPid = Guid.NewGuid();
        repository.Create(new(withPid, "external-with-pid", withPidTicket, Worker, CliKind.Fake,
            "fake-model", DateTimeOffset.UtcNow, "test", WorkerPid: 4242));
        var withoutPid = Guid.NewGuid();
        repository.Create(new(withoutPid, "external-without-pid", withoutPidTicket, Worker, CliKind.Fake,
            "fake-model", DateTimeOffset.UtcNow, "test"));

        var stored = repository.Get(withPid);
        Assert.NotNull(stored);
        Assert.Equal(4242, stored!.WorkerPid);
        Assert.Equal(4242, Assert.Single(repository.GetByTicket(withPidTicket)).WorkerPid);
        Assert.Null(repository.Get(withoutPid)!.WorkerPid);
        Assert.Null(Assert.Single(repository.GetByTicket(withoutPidTicket)).WorkerPid);
        // The value is bound to the column, not derived from the session id.
        Assert.Equal("[[4242],[null]]", Rows("SELECT worker_pid FROM session_attempts ORDER BY recorded_order"));
    }

    [Fact(DisplayName = "T-PROC1-03: the fake adapter returns the PID of a live worker process")]
    public async Task TheFakeAdapterReturnsThePidOfALiveProcess()
    {
        var script = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        await using var adapter = new FakeWorkerAdapter(new(script, "interruptible"));
        var request = new SpawnRequest("KKT-PROC1", "instruction.md", directory, "workspace-write",
            "fake-model", "prompt.md");

        var result = await adapter.SpawnAsync(request).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.NotNull(result.ProcessId);
        Assert.True(result.ProcessId > 0);

        // The reported PID names a process that is alive while the fake run is alive.
        using var process = Process.GetProcessById(result.ProcessId!.Value);
        Assert.False(process.HasExited);
        Assert.Equal(result.ProcessId!.Value, process.Id);

        // The run is still running, so the PID cannot belong to an already reaped process.
        Assert.False(result.Completion!.IsCompleted);
        Assert.True((await adapter.InterruptAsync(result.SessionId!).WaitAsync(Timeout)).Succeeded);
        Assert.True((await result.Completion!.WaitAsync(Timeout)).Interrupted);
    }

    [Fact(DisplayName = "T-PROC1-03: a failed launch reports no PID")]
    public async Task AFailedLaunchReportsNoPid()
    {
        var script = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        await using var adapter = new FakeWorkerAdapter(new(script, "no-session-id"));
        var request = new SpawnRequest("KKT-PROC1", "instruction.md", directory, "workspace-write",
            "fake-model", "prompt.md");

        var result = await adapter.SpawnAsync(request).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Null(result.ProcessId);
    }

    [Fact(DisplayName = "T-PROC1-03: a worker that exits at once still reports its PID")]
    public async Task AWorkerThatExitsAtOnceStillReportsItsPid()
    {
        // The worker announces its session ID and exits immediately, so the adapter
        // disposes the raw process while the spawn result is still being assembled.
        // The PID is captured at launch, so the result never reads a disposed process.
        var path = Path.Combine(directory, "fast fixture.sh");
        File.WriteAllText(path, "#!/bin/sh\nset -eu\nprintf '%s\\n' '{\"type\":\"thread.started\",\"thread_id\":\"" +
            ExistingId + "\"}'\nexit 0\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await using var adapter = new FakeWorkerAdapter(new(path));
        var request = new SpawnRequest("KKT-PROC1", "instruction.md", directory, "workspace-write",
            "fake-model", "prompt.md");

        var result = await adapter.SpawnAsync(request).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.NotNull(result.ProcessId);
        Assert.True(result.ProcessId > 0);
        await result.Completion!.WaitAsync(Timeout);
    }

    [Fact(DisplayName = "T-PROC1-04: the supervisor persists the adapter PID on the session record")]
    public async Task TheSupervisorPersistsTheAdapterPid()
    {
        await using var env = await Environment.Create();
        var id = env.Ready();
        var result = await env.Start(id);
        Assert.True(result.Succeeded);

        // The adapter reported a PID and the persisted session carries the very same one.
        var pid = env.Adapter.LastSpawn!.ProcessId;
        Assert.NotNull(pid);
        Assert.True(pid > 0);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        Assert.Equal(pid, session.WorkerPid);
        Assert.Equal(pid, env.Sessions.Get(session.SessionId)!.WorkerPid);
        Assert.Equal($"[[{pid}]]", env.Pids());
    }

    [Fact(DisplayName = "T-PROC1-04: a manual session keeps a null PID")]
    public async Task AManualSessionKeepsANullPid()
    {
        await using var env = await Environment.Create();
        var id = env.Ready(ManualActor);
        var result = await env.Supervisor.StartExecution(id, ManualActor, env.Request(id));
        Assert.True(result.Succeeded);

        // No adapter is resolved for a manual session, so no process PID exists.
        Assert.Equal(0, env.Adapter.SpawnCalls);
        var session = Assert.Single(env.Sessions.GetByTicket(id));
        Assert.Equal(CliKind.Manual, session.CliKind);
        Assert.Null(session.WorkerPid);
        Assert.Equal("[[null]]", env.Pids());
    }

    private static TicketId RegisterTicketAndActor(string connectionString, string ticketId)
    {
        using var connection = new SqliteConnection(connectionString); connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT OR IGNORE INTO actors(actor_id,display_name,actor_kind,cli_kind,state,created_at,updated_at)
                VALUES('fake-worker','Fake','cli','fake','active','now','now');
            INSERT INTO tickets(ticket_id,title,kind,status,created_at,updated_at)
                VALUES('{ticketId}','ticket','implement','ready','now','now');
            """;
        command.ExecuteNonQuery();
        return new(ticketId);
    }

    /// <summary>A minimal supervisor environment that resolves the fake adapter.</summary>
    private sealed class Environment : IAsyncDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "proc1-env-" + Guid.NewGuid());
        private readonly string databasePath = Path.Combine(Path.GetTempPath(), "proc1-env-" + Guid.NewGuid() + ".db");
        private ServiceProvider provider = null!;
        public CountingAdapter Adapter { get; private set; } = null!;
        public ExecutionSupervisor Supervisor => provider.GetRequiredService<ExecutionSupervisor>();
        public RegistryService Registry => provider.GetRequiredService<RegistryService>();
        public TicketingService Ticketing => provider.GetRequiredService<TicketingService>();
        public ISessionRepository Sessions => provider.GetRequiredService<ISessionRepository>();

        public static async Task<Environment> Create()
        {
            var env = new Environment();
            System.IO.Directory.CreateDirectory(env.Directory);
            // A spawn captures a git baseline, so the workspace must be a repository.
            await env.Git("init", "--quiet");
            await env.Git("config", "user.email", "test@example.invalid");
            await env.Git("config", "user.name", "KKT test");
            await File.WriteAllTextAsync(Path.Combine(env.Directory, "file.txt"), "initial\n");
            await env.Git("add", "file.txt");
            await env.Git("-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "initial");
            var services = new ServiceCollection();
            services.AddRegistrySqlite(env.ConnectionString);
            services.AddAgentDispatchSqlite(env.ConnectionString,
                new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh"), "success"));
            services.AddSingleton<IWorkerAdapterResolver>(p =>
            {
                env.Adapter = new(p.GetRequiredService<FakeWorkerAdapter>());
                return new WorkerAdapterResolver(new Dictionary<CliKind, IWorkerAdapter> { [CliKind.Fake] = env.Adapter });
            });
            env.provider = services.BuildServiceProvider();
            env.Registry.RegisterActor(new(Worker, "Fake", ActorKind.Cli, DateTimeOffset.UtcNow,
                CliKind.Fake, "fake-cli.sh", "probe"));
            await using var probeAdapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh")));
            var probe = await probeAdapter.ProbeAsync();
            env.Registry.UpdateProbe(Worker, new ProbeResult(CliKind.Fake, probe.Version, probe.AuthStatus,
                probe.Models, probe.ProbedAt, probe.RawSummary));
            env.Registry.SetState(Worker, ActorState.Active);
            env.Registry.RegisterActor(new(ManualActor, "Manual", ActorKind.Manual, DateTimeOffset.UtcNow,
                state: ActorState.Active));
            _ = env.Supervisor;
            return env;
        }

        private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();

        public TicketId Ready(ActorId? assignee = null)
        {
            var owner = assignee ?? Worker;
            var id = Ticketing.RegisterTicket("execution", owner, assignee: owner, instructionRef: "instruction.md").Value!.Id;
            Assert.True(Ticketing.Transition(id, TicketStatus.Ready, owner).Success);
            return id;
        }
        public SpawnRequest Request(TicketId id, string model = "fake-model") =>
            new(id.Value, "instruction.md", Directory, "workspace-write", model, "prompt.md");
        public Task<ExecutionResult> Start(TicketId id, string model = "fake-model") =>
            Supervisor.StartExecution(id, Worker, Request(id, model)).WaitAsync(Timeout);

        /// <summary>The persisted worker PIDs of every recorded attempt.</summary>
        public string Pids()
        {
            using var connection = new SqliteConnection(ConnectionString); connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT worker_pid FROM session_attempts ORDER BY recorded_order";
            var rows = new List<object?[]>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var row = new object[reader.FieldCount]; reader.GetValues(row);
                rows.Add(row.Select(value => value is DBNull ? null : value).ToArray());
            }
            return JsonSerializer.Serialize(rows);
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

    /// <summary>Counts the adapter calls and keeps the last spawn result.</summary>
    private sealed class CountingAdapter(FakeWorkerAdapter inner) : IWorkerAdapter
    {
        public int SpawnCalls { get; private set; }
        public SpawnResult? LastSpawn { get; private set; }
        public Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default) => inner.ProbeAsync(cancellationToken);
        public async Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default)
        {
            SpawnCalls++;
            LastSpawn = await inner.SpawnAsync(request, cancellationToken);
            return LastSpawn;
        }
        public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default) =>
            inner.ResumeAsync(request, cancellationToken);
        public Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default) =>
            inner.InterruptAsync(sessionRef, cancellationToken);
    }
}
