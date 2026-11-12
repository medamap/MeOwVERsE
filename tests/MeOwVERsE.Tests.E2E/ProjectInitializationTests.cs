using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeOwVERsE.Cli.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Vcs.Application;
using MeOwVERsE.KittenKitten.Vcs.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class ProjectInitializationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0503-" + Guid.NewGuid().ToString("N"));
    private static readonly ActorId Boss = new("boss"), Worker = new("worker");
    private string Database => Path.Combine(root, "installation.db");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ToString();
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };
    public ProjectInitializationTests()
    {
        Directory.CreateDirectory(root);
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        registry.RegisterActor(new(Boss, "Boss", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(Worker, "Worker", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active));
    }
    private ServiceProvider Provider(Faults? faults = null)
    {
        var services = new ServiceCollection();
        services.AddProjectRegistrySqlite(Connection).AddRegistrySqlite(Connection).AddVcs();
        services.AddSingleton<IProjectWorkspace, ProjectWorkspace>();
        if (faults is not null)
        {
            services.AddSingleton<IProjectVcsAdapter>(faults);
            services.AddSingleton<IProjectWorkspace>(p => new FaultWorkspace(new ProjectWorkspace(p.GetRequiredService<IActorRepository>()), faults));
        }
        return services.BuildServiceProvider();
    }
    private ProjectPlan Plan(string name = "first")
    {
        var module = Path.Combine(root, "module");
        if (!Directory.Exists(module))
        {
            Directory.CreateDirectory(module);
            Git(module, "init", "--initial-branch=main");
            File.WriteAllText(Path.Combine(module, "README.md"), "local test module");
            Git(module, "add", "README.md");
            Git(module, "-c", "user.name=Test", "-c", "user.email=test@localhost", "commit", "-m", "seed");
        }
        return new(name, Path.Combine(root, name), Path.Combine(root, name + ".git"), "github", module,
            Git(module, "rev-parse", "HEAD"), "Build the project", new(), TicketPrefix: name == "second" ? "APP-" : "KKT-");
    }
    [Fact]
    public void T_E2E10_CliCreatesPinnedProjectRegistersFirstTicketAndSwitchesBetweenDatabases()
    {
        var first = InitializeCli(Plan());
        Assert.Equal(0L, Scalar(Database, "SELECT COUNT(*) FROM tickets"));
        foreach (var path in new[] { "MeOwVERsE/.git", ".gitmodules", "datastore/project.db", "MewMew/project-plan.md", "ContextFiles/00_purpose.md", "ContextFiles/50_memory.md" })
            Assert.True(File.Exists(Path.Combine(root, "first", path)), path);
        foreach (var directory in new[] { ".staging", "Archive", "Reports", "Instructions" })
            Assert.True(Directory.Exists(Path.Combine(root, "first", "MewMew", directory)));
        Assert.Equal(Plan().FrameworkRef, Git(Path.Combine(root, "first", "MeOwVERsE"), "rev-parse", "HEAD"));
        Assert.Equal("develop", Git(Path.Combine(root, "first"), "branch", "--show-current"));
        Assert.Contains("main", Git(Path.Combine(root, "first"), "branch", "--list"));
        Cli("project", "switch", first);
        var ticket = Cli("register", "--title", "First ticket");
        Assert.Equal("KKT-0001", ticket.GetProperty("id").GetString());
        Assert.Equal(0L, Scalar(Path.Combine(root, "first/datastore/project.db"), "SELECT COUNT(*) FROM sqlite_master WHERE name='projects'"));
        var second = InitializeCli(Plan("second"));
        Cli("project", "switch", second);
        Assert.Equal("APP-0001", Cli("register", "--title", "Second project ticket").GetProperty("id").GetString());
        Cli("project", "switch", first);
        Assert.Single(Cli("list").EnumerateArray());
        Assert.Equal(2, Cli("project", "list").GetProperty("projects").GetArrayLength());
        Assert.Equal(0L, Scalar(Database, "SELECT COUNT(*) FROM tickets"));
        Assert.Equal(12L, Scalar(Database, "SELECT COUNT(*) FROM events WHERE event_kind='project_step_completed'"));
    }
    [Fact]
    public void UnauthorizedOrInvalidPlansDoNotCreateCheckpointsOrProjects()
    {
        using var provider = Provider();
        var projects = provider.GetRequiredService<ProjectService>();
        var plan = Plan();
        Assert.Throws<InvalidOperationException>(() => projects.Start(plan, Worker));
        Assert.Throws<InvalidOperationException>(() => projects.Start(plan, new("unknown")));
        foreach (var datastore in new[] { "../escape", "/tmp/escape", "MewMew", "MeOwVERsE/db", ".git", "ContextFiles", "data\n/" })
            Assert.Throws<ArgumentException>(() => projects.Start(plan with { Datastore = datastore }, Boss));
        Assert.Empty(projects.List());
        Assert.False(Directory.Exists(plan.LocalPath));
        Assert.Equal(0L, Scalar(Database, "SELECT COUNT(*) FROM project_initializations"));
        Assert.Empty(provider.GetRequiredService<ITicketEventStore>().GetAll());
    }

    private string InitializeCli(ProjectPlan plan)
    {
        var file = Path.Combine(root, plan.Name + ".json");
        File.WriteAllText(file, JsonSerializer.Serialize(plan, Json));
        var current = Cli("project", "init", "--plan", file);
        var id = current.GetProperty("initialization").GetProperty("id").GetString()!;
        for (var step = 0; step < 6; step++)
        {
            var presentation = current.GetProperty("presentation").GetProperty("event_id").GetString()!;
            Cli("project", "approve", presentation, "--result", "Reviewed stage", "--decision", "approve");
            current = Cli("project", "init", "--resume", id);
        }
        Assert.Equal("complete", current.GetProperty("initialization").GetProperty("step").GetString());
        return id;
    }
    [Theory]
    [InlineData(ProjectInitStep.Remote)]
    [InlineData(ProjectInitStep.Clone)]
    [InlineData(ProjectInitStep.Submodule)]
    [InlineData(ProjectInitStep.Datastore)]
    [InlineData(ProjectInitStep.MewMew)]
    [InlineData(ProjectInitStep.Branches)]
    public async Task EveryStageRequiresApprovalAndFailuresResumeWithoutPartialRegistration(ProjectInitStep failure)
    {
        var faults = new Faults { FailAt = failure };
        string id;
        using (var provider = Provider(faults)) id = provider.GetRequiredService<ProjectService>().Start(Plan(), Boss).Id;
        for (var step = ProjectInitStep.Remote; step < ProjectInitStep.Complete; step++)
        {
            // Reopen the application to prove checkpoints and approvals survive process lifetime.
            using var provider = Provider(faults);
            var projects = provider.GetRequiredService<ProjectService>();
            var guidance = provider.GetRequiredService<GuidanceService>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => projects.ResumeAsync(id, Boss));
            var presentation = projects.Present(id, Worker);
            Assert.Throws<InvalidOperationException>(() => guidance.Complete(presentation.EventId, Worker, "review", "approve"));
            guidance.Complete(presentation.EventId, Boss, "review", "reject");
            await Assert.ThrowsAsync<InvalidOperationException>(() => projects.ResumeAsync(id, Boss));
            presentation = projects.Present(id, Boss);
            guidance.Complete(presentation.EventId, Boss, "review", "approve");
            if (step == failure)
            {
                await Assert.ThrowsAsync<IOException>(() => projects.ResumeAsync(id, Boss));
                Assert.Empty(projects.List());
                Assert.Equal(step, projects.Get(id).Step);
                Assert.Contains(provider.GetRequiredService<ITicketEventStore>().GetAll(), e => e.EventKind == TicketEventKind.ProjectStepFailed);
                faults.FailAt = null;
            }
            await projects.ResumeAsync(id, Boss);
            if (step != ProjectInitStep.Branches) Assert.Empty(projects.List());
        }
        using var final = Provider();
        Assert.Single(final.GetRequiredService<ProjectService>().List());
        Assert.Equal(ProjectInitStep.Complete, (await final.GetRequiredService<ProjectService>().ResumeAsync(id, Boss)).Step);
    }
    private JsonElement Cli(params string[] args)
    {
        using var output = new StringWriter(); using var error = new StringWriter();
        var code = MeOwVERsE.Cli.Program.Run(["--registry-db", Database, "--actor", "boss", "--json", .. args], output, error);
        Assert.True(code == 0, output + "\n" + error);
        return JsonDocument.Parse(output.ToString()).RootElement.Clone();
    }
    private static object? Scalar(string path, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open(); using var command = connection.CreateCommand(); command.CommandText = sql; return command.ExecuteScalar();
    }
    private static string Git(string directory, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd(); var error = process.StandardError.ReadToEnd(); process.WaitForExit();
        Assert.True(process.ExitCode == 0, error); return output.Trim();
    }
    private sealed class Faults : IProjectVcsAdapter
    {
        public ProjectInitStep? FailAt { get; set; }
        public void Check(ProjectInitStep step) { if (step == FailAt) throw new IOException("Injected stage failure"); }
        public async Task ExecuteProjectStepAsync(ProjectInitStep step, ProjectPlan plan, CancellationToken cancellationToken = default)
        { await new CliVcsAdapter(new()).ExecuteProjectStepAsync(step, plan, cancellationToken); Check(step); }
    }
    private sealed class FaultWorkspace(IProjectWorkspace inner, Faults faults) : IProjectWorkspace
    {
        public async Task CreateDatastoreAsync(ProjectPlan plan, ActorId boss, CancellationToken cancellationToken = default)
        { await inner.CreateDatastoreAsync(plan, boss, cancellationToken); faults.Check(ProjectInitStep.Datastore); }
        public async Task CreateMewMewAsync(ProjectPlan plan, CancellationToken cancellationToken = default)
        { await inner.CreateMewMewAsync(plan, cancellationToken); faults.Check(ProjectInitStep.MewMew); }
    }
    public void Dispose() => Directory.Delete(root, recursive: true);
}
