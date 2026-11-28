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
        var first = InitializeCli(Plan() with { Prompt = "This is the project and we should write the reports for the user with the information that you have from your work and our instructions" });
        var projectDb = Path.Combine(root, "first/datastore/project.db");
        Assert.Equal("en", Scalar(projectDb, "SELECT value FROM meta WHERE key='user_language'"));
        Assert.Equal("detected", Scalar(projectDb, "SELECT value FROM meta WHERE key='user_language_source'"));
        Assert.Contains("User-facing language: en (detected from the user's own writing).", File.ReadAllText(Path.Combine(root, "first/ContextFiles/00_purpose.md")));
        Assert.Equal(0L, Scalar(Database, "SELECT COUNT(*) FROM tickets"));
        foreach (var path in new[] { "MeOwVERsE/.git", ".gitmodules", "datastore/project.db", "MewMew/project-plan.md", "ContextFiles/00_purpose.md", "ContextFiles/50_memory.md" })
            Assert.True(File.Exists(Path.Combine(root, "first", path)), path);
        foreach (var directory in new[] { ".staging", "Archive", "Reports", "Instructions" })
            Assert.True(Directory.Exists(Path.Combine(root, "first", "MewMew", directory)));
        Assert.Equal(Plan().FrameworkRef, Git(Path.Combine(root, "first", "MeOwVERsE"), "rev-parse", "HEAD"));
        Assert.Equal("develop", Git(Path.Combine(root, "first"), "branch", "--show-current"));
        Assert.Contains("main", Git(Path.Combine(root, "first"), "branch", "--list"));
        Cli("project", "switch", first);
        var ticket = Cli("--project", first, "register", "--title", "First ticket");
        Assert.Equal("KKT-0001", ticket.GetProperty("id").GetString());
        Assert.Equal(0L, Scalar(Path.Combine(root, "first/datastore/project.db"), "SELECT COUNT(*) FROM sqlite_master WHERE name='projects'"));
        var second = InitializeCli(Plan("second"));
        Cli("project", "switch", second);
        Assert.Equal("APP-0001", Cli("--project", second, "register", "--title", "Second project ticket").GetProperty("id").GetString());
        Cli("project", "switch", first);
        Assert.Single(Cli("--project", first, "list").EnumerateArray());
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

    [Fact]
    public void ExistingEntryValidatesDestinationAndPersistsModeAndEvidence()
    {
        using var provider = Provider();
        var projects = provider.GetRequiredService<ProjectService>();
        var plan = Plan();
        Assert.Throws<ArgumentException>(() => projects.StartExisting(plan, Boss));
        File.WriteAllText(plan.LocalPath, "file");
        Assert.Throws<ArgumentException>(() => projects.StartExisting(plan, Boss));
        File.Delete(plan.LocalPath);
        Directory.CreateDirectory(plan.LocalPath);
        Assert.Throws<InvalidOperationException>(() => projects.StartExisting(plan, Worker));
        Assert.Throws<ArgumentException>(() => projects.Start(plan with { ExistingCheckout = true }, Boss));
        foreach (var marker in new[] { "datastore/project.db", "MewMew/project-plan.md" })
        {
            var path = Path.Combine(plan.LocalPath, marker);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "existing");
            Assert.Contains(marker, Assert.Throws<ArgumentException>(() => projects.StartExisting(plan, Boss)).Message);
            File.Delete(path);
        }
        Assert.Equal(0L, Scalar(Database, "SELECT COUNT(*) FROM project_initializations"));
        var run = projects.StartExisting(plan, Boss);
        using var reopened = Provider();
        Assert.True(reopened.GetRequiredService<ProjectService>().Get(run.Id).Plan.ExistingCheckout);
        var evidence = provider.GetRequiredService<ITicketEventStore>().GetAll().Single(e => e.EventKind == TicketEventKind.ProjectInitializationStarted);
        Assert.True(JsonDocument.Parse(evidence.Reason!).RootElement.GetProperty("Plan").GetProperty("ExistingCheckout").GetBoolean());
    }

    [Theory]
    [InlineData("https://HOST/org/repo.git/", "git@host:org/repo")]
    [InlineData("ssh://git@Host/org/repo.git", "https://user:secret@host/org/repo/")]
    [InlineData("git@HOST:org/repo.git", "ssh://host/org/repo/")]
    [InlineData("https://host/org/repo/", "https://host/org/repo.git")]
    public void RepositoryUrlsNormalizeEquivalentTransports(string left, string right)
        => Assert.Equal(CliVcsAdapter.NormalizeRepositoryUrl(left), CliVcsAdapter.NormalizeRepositoryUrl(right));

    [Theory]
    [InlineData("https://host/org/repo", "https://host/org/other")]
    [InlineData("https://host/org/Repo", "https://host/org/repo")]
    [InlineData("/tmp/Repo.git", "/tmp/other.git")]
    public void RepositoryUrlsKeepDistinctRepositories(string left, string right)
        => Assert.NotEqual(CliVcsAdapter.NormalizeRepositoryUrl(left), CliVcsAdapter.NormalizeRepositoryUrl(right));

    private ProjectPlan ExistingPlan(string datastore = "datastore")
    {
        var plan = Plan() with { ExistingCheckout = true, Datastore = datastore };
        Directory.CreateDirectory(plan.LocalPath);
        Git(plan.LocalPath, "init", "--initial-branch=main");
        Git(plan.LocalPath, "remote", "add", "origin", plan.RemoteUrl);
        File.WriteAllText(Path.Combine(plan.LocalPath, "existing.txt"), "preserve this project");
        Git(plan.LocalPath, "add", ".");
        Git(plan.LocalPath, "-c", "user.name=Test", "-c", "user.email=test@localhost", "commit", "-m", "existing history");
        Git(root, "clone", "--bare", "--", plan.LocalPath, plan.RemoteUrl);
        return plan;
    }

    [Fact]
    public async Task CloneUsesNormalizedOriginsInBothModesAndAcceptsGitFiles()
    {
        var plan = ExistingPlan();
        var adapter = new CliVcsAdapter(new());
        Git(plan.LocalPath, "remote", "set-url", "origin", "git@HOST:org/repo.git");
        foreach (var existing in new[] { false, true })
            await adapter.ExecuteProjectStepAsync(ProjectInitStep.Clone, plan with { ExistingCheckout = existing, RemoteUrl = "https://host/org/repo/" });
        Assert.Equal("git@HOST:org/repo.git", Git(plan.LocalPath, "remote", "get-url", "origin"));
        var worktree = Path.Combine(root, "worktree");
        Git(plan.LocalPath, "worktree", "add", "-b", "existing-worktree", worktree);
        Assert.True(File.Exists(Path.Combine(worktree, ".git")));
        await adapter.ExecuteProjectStepAsync(ProjectInitStep.Clone, plan with { LocalPath = worktree, RemoteUrl = "ssh://git@host/org/repo.git" });
    }

    [Fact]
    public void LegacyPlanJsonDefaultsToNewCheckoutMode()
    {
        var plan = Plan();
        var json = JsonSerializer.SerializeToNode(plan, Json)!.AsObject();
        json.Remove("existing_checkout");
        Assert.False(JsonSerializer.Deserialize<ProjectPlan>(json.ToJsonString(), Json)!.ExistingCheckout);
    }

    [Theory]
    [InlineData("datastore")]
    [InlineData("state/project-data")]
    public void ExistingCheckoutCliPreservesHistoryOriginAndRemoteAndRegistersProjectAndTicket(string datastore)
    {
        var plan = ExistingPlan(datastore);
        Assert.False(File.Exists(Path.Combine(plan.LocalPath, ".gitmodules")));
        Assert.False(Directory.Exists(Path.Combine(plan.LocalPath, "MeOwVERsE")));
        var exclude = File.ReadAllText(Path.Combine(plan.LocalPath, ".git/info/exclude"));
        var original = Git(plan.LocalPath, "rev-parse", "HEAD");
        var origin = Git(plan.LocalPath, "remote", "get-url", "origin");
        var refs = Git(plan.RemoteUrl, "show-ref");
        var pushMarker = Path.Combine(plan.RemoteUrl, "push-attempted");
        var hook = Path.Combine(plan.RemoteUrl, "hooks/pre-receive");
        File.WriteAllText(hook, "#!/bin/sh\ntouch \"$(git rev-parse --git-dir)/push-attempted\"\nexit 1\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var id = InitializeCli(plan);
        Assert.Equal("preserve this project", File.ReadAllText(Path.Combine(plan.LocalPath, "existing.txt")));
        Assert.Equal(original, Git(plan.LocalPath, "rev-parse", "HEAD^"));
        Assert.Equal("2", Git(plan.LocalPath, "rev-list", "--count", "HEAD"));
        Assert.Equal(origin, Git(plan.LocalPath, "remote", "get-url", "origin"));
        Assert.Equal(refs, Git(plan.RemoteUrl, "show-ref"));
        Assert.False(File.Exists(pushMarker));
        Assert.Equal(exclude, File.ReadAllText(Path.Combine(plan.LocalPath, ".git/info/exclude")));
        Assert.Equal(new[] { ".gitignore", ".gitmodules", "MeOwVERsE" },
            Git(plan.LocalPath, "diff-tree", "--no-commit-id", "--name-only", "-r", "HEAD").Split('\n'));
        Assert.Equal("develop", Git(plan.LocalPath, "branch", "--show-current"));
        Assert.Equal(plan.FrameworkRef, Git(Path.Combine(plan.LocalPath, "MeOwVERsE"), "rev-parse", "HEAD"));
        Assert.Equal(Git(plan.LocalPath, "rev-parse", "HEAD"), Git(plan.LocalPath, "rev-parse", "main"));
        foreach (var path in new[] { plan.Datastore + "/project.db", "MewMew/project-plan.md", "ContextFiles/00_purpose.md", "ContextFiles/50_memory.md" })
            Assert.True(File.Exists(Path.Combine(plan.LocalPath, path)), path);
        foreach (var name in new[] { ".staging", "Archive", "Reports", "Instructions" })
            Assert.True(Directory.Exists(Path.Combine(plan.LocalPath, "MewMew", name)));
        Assert.Single(Cli("project", "list").GetProperty("projects").EnumerateArray());
        Cli("project", "switch", id);
        Assert.Equal("KKT-0001", Cli("--project", id, "register", "--title", "Imported project ticket").GetProperty("id").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingDirtyBranchesPreservesIgnoreBranchIndexAndWorktree(bool staged)
    {
        var plan = ExistingPlan();
        File.WriteAllText(Path.Combine(plan.LocalPath, ".gitignore"), "# preserve\n");
        if (staged) Git(plan.LocalPath, "add", ".gitignore");
        var status = Git(plan.LocalPath, "status", "--porcelain");
        var index = File.ReadAllBytes(Path.Combine(plan.LocalPath, ".git/index"));
        var head = Git(plan.LocalPath, "rev-parse", "HEAD");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new CliVcsAdapter(new()).ExecuteProjectStepAsync(ProjectInitStep.Branches, plan));
        Assert.Contains("clean", error.Message);
        Assert.Equal("# preserve\n", File.ReadAllText(Path.Combine(plan.LocalPath, ".gitignore")));
        Assert.Equal("main", Git(plan.LocalPath, "branch", "--show-current"));
        Assert.Equal(head, Git(plan.LocalPath, "rev-parse", "HEAD"));
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(plan.LocalPath, ".git/index")));
        Assert.Equal(status, Git(plan.LocalPath, "status", "--porcelain"));
        Assert.Equal("", Git(plan.LocalPath, "branch", "--list", "develop"));
    }

    [Theory]
    [InlineData("memo.txt")]
    [InlineData("memo with spaces.txt")]
    [InlineData("メモ.txt")]
    [InlineData("datastore-other/memo.txt")]
    [InlineData("MewMew-other/memo.txt")]
    [InlineData("ContextFiles-other")]
    [InlineData(".context-generations-other/memo.txt")]
    public async Task ExistingBranchesRejectsUserFilesAlongsideWizardChangesWithoutMutation(string path)
    {
        var plan = ExistingPlan();
        var adapter = new CliVcsAdapter(new());
        await adapter.ExecuteProjectStepAsync(ProjectInitStep.Submodule, plan);
        var file = Path.Combine(plan.LocalPath, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "user notes");
        var status = Git(plan.LocalPath, "--no-optional-locks", "status", "--porcelain");
        var index = File.ReadAllBytes(Path.Combine(plan.LocalPath, ".git/index"));
        var head = Git(plan.LocalPath, "rev-parse", "HEAD");
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.ExecuteProjectStepAsync(ProjectInitStep.Branches, plan));
        Assert.False(File.Exists(Path.Combine(plan.LocalPath, ".gitignore")));
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(plan.LocalPath, ".git/index")));
        Assert.Equal(head, Git(plan.LocalPath, "rev-parse", "HEAD"));
        Assert.Equal("main", Git(plan.LocalPath, "branch", "--show-current"));
        Assert.Equal("", Git(plan.LocalPath, "branch", "--list", "develop"));
        Assert.Equal(status, Git(plan.LocalPath, "--no-optional-locks", "status", "--porcelain"));
        Assert.Equal("user notes", File.ReadAllText(file));
    }

    [Theory]
    [InlineData(".gitmodules")]
    [InlineData("MeOwVERsE/README.md")]
    public async Task ExistingBranchesRejectsUnstagedChangesOnStagedWizardPaths(string path)
    {
        var plan = ExistingPlan();
        var adapter = new CliVcsAdapter(new());
        await adapter.ExecuteProjectStepAsync(ProjectInitStep.Submodule, plan);
        File.AppendAllText(Path.Combine(plan.LocalPath, path), "\n# user edit\n");
        var status = Git(plan.LocalPath, "--no-optional-locks", "status", "--porcelain");
        var index = File.ReadAllBytes(Path.Combine(plan.LocalPath, ".git/index"));
        var head = Git(plan.LocalPath, "rev-parse", "HEAD");
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.ExecuteProjectStepAsync(ProjectInitStep.Branches, plan));
        Assert.False(File.Exists(Path.Combine(plan.LocalPath, ".gitignore")));
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(plan.LocalPath, ".git/index")));
        Assert.Equal(head, Git(plan.LocalPath, "rev-parse", "HEAD"));
        Assert.Equal("main", Git(plan.LocalPath, "branch", "--show-current"));
        Assert.Equal("", Git(plan.LocalPath, "branch", "--list", "develop"));
        Assert.Equal(status, Git(plan.LocalPath, "--no-optional-locks", "status", "--porcelain"));
    }

    [Fact]
    public async Task ExistingRemoteMustExistAndBeBareAndCloneMustAlreadyExist()
    {
        var plan = Plan() with { ExistingCheckout = true };
        var adapter = new CliVcsAdapter(new());
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.ExecuteProjectStepAsync(ProjectInitStep.Remote, plan));
        Assert.False(Directory.Exists(plan.RemoteUrl));
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.ExecuteProjectStepAsync(ProjectInitStep.Remote, plan with { RemoteUrl = plan.FrameworkUrl }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.ExecuteProjectStepAsync(ProjectInitStep.Clone, plan));
        Assert.False(Directory.Exists(plan.LocalPath));
    }

    [Theory]
    [InlineData("github", false)]
    [InlineData("gitlab", false)]
    [InlineData("github", true)]
    [InlineData("gitlab", true)]
    public async Task ExistingHttpsRemoteOnlyViewsAndNeverCreates(string host, bool available)
    {
        var plan = Plan() with { ExistingCheckout = true, HostKind = host, RemoteUrl = "https://example.invalid/org/project.git" };
        var script = Path.Combine(root, "fake-host");
        var log = Path.Combine(root, "host-calls");
        File.WriteAllText(script, "#!/bin/sh\nprintf '%s\\n' \"$*\" >> \"$(dirname \"$0\")/host-calls\"\nexit " + (available ? "0" : "1") + "\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var adapter = new CliVcsAdapter(new(Github: script, Gitlab: script));
        var operation = adapter.ExecuteProjectStepAsync(ProjectInitStep.Remote, plan);
        if (available) await operation;
        else await Assert.ThrowsAsync<InvalidOperationException>(() => operation);
        Assert.Equal(new[] { "repo view " + plan.RemoteUrl }, File.ReadAllLines(log));
    }

    [Fact]
    public async Task ExistingOriginMustMatchAndSelfHostingFailsWithoutChanges()
    {
        var plan = ExistingPlan();
        var adapter = new CliVcsAdapter(new());
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.ExecuteProjectStepAsync(ProjectInitStep.Clone, plan with { RemoteUrl = plan.FrameworkUrl }));
        var status = Git(plan.LocalPath, "status", "--porcelain");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.ExecuteProjectStepAsync(ProjectInitStep.Submodule, plan with { FrameworkUrl = plan.RemoteUrl + "/" }));
        Assert.Contains("自己ホスティング", error.Message);
        Assert.Equal(status, Git(plan.LocalPath, "status", "--porcelain"));
    }

    [Fact]
    public async Task ExistingMewMewRejectsDifferentPromptAndAllowsIdenticalRetry()
    {
        var plan = ExistingPlan();
        using var provider = Provider();
        var workspace = provider.GetRequiredService<IProjectWorkspace>();
        await workspace.CreateDatastoreAsync(plan, Boss);
        var path = Path.Combine(plan.LocalPath, "MewMew/project-plan.md");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "someone else's plan");
        await Assert.ThrowsAsync<InvalidOperationException>(() => workspace.CreateMewMewAsync(plan));
        Assert.Equal("someone else's plan", File.ReadAllText(path));
        File.WriteAllText(path, plan.Prompt);
        var timestamp = File.GetLastWriteTimeUtc(path);
        await workspace.CreateMewMewAsync(plan);
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(path));
        Assert.Equal(plan.Prompt, File.ReadAllText(path));
        await workspace.CreateMewMewAsync(plan with { ExistingCheckout = false, Prompt = "new mode overwrites" });
        Assert.Equal("new mode overwrites", File.ReadAllText(path));
    }

    private string InitializeCli(ProjectPlan plan)
    {
        var file = Path.Combine(root, plan.Name + ".json");
        File.WriteAllText(file, JsonSerializer.Serialize(plan, Json));
        var current = Cli(["project", "init", "--plan", file, .. plan.ExistingCheckout ? new[] { "--existing" } : Array.Empty<string>()]);
        var id = current.GetProperty("initialization").GetProperty("id").GetString()!;
        for (var step = 0; step < 6; step++)
        {
            var presentation = current.GetProperty("presentation").GetProperty("event_id").GetString()!;
            Cli("project", "approve", presentation, "--result", "Reviewed stage", "--decision", "approve");
            current = Cli("project", "init", "--resume", id);
        }
        Assert.Equal("complete", current.GetProperty("initialization").GetProperty("step").GetString());
        var marker = Path.Combine(plan.LocalPath, ".meowverse/project.json");
        Assert.Equal(id, JsonDocument.Parse(File.ReadAllText(marker)).RootElement.GetProperty("project_id").GetString());
        var timestamp = File.GetLastWriteTimeUtc(marker);
        Cli("project", "init", "--resume", id);
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(marker));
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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AbandonPreservesHistoryAndCheckoutAndAllowsFreshInit(bool fail)
    {
        var plan = ExistingPlan();
        var faults = new Faults { FailAt = fail ? ProjectInitStep.Clone : null };
        string id;
        TicketEvent[] history;
        using (var provider = Provider(faults))
        {
            var projects = provider.GetRequiredService<ProjectService>();
            id = projects.StartExisting(plan, Boss).Id;
            var guidance = provider.GetRequiredService<GuidanceService>();
            var presentation = projects.Present(id, Boss);
            guidance.Complete(presentation.EventId, Boss, "review", "approve");
            await projects.ResumeAsync(id, Boss);
            presentation = projects.Present(id, Boss);
            if (fail)
            {
                guidance.Complete(presentation.EventId, Boss, "review", "approve");
                await Assert.ThrowsAsync<IOException>(() => projects.ResumeAsync(id, Boss));
            }
            // Simulate a legacy partial registration and selection.
            var store = provider.GetRequiredService<IProjectStore>();
            store.Register(new(id, plan.Name, plan.LocalPath, plan.RemoteUrl, plan.HostKind,
                plan.Strategy, Path.Combine(plan.LocalPath, plan.Datastore, "project.db"), DateTimeOffset.UtcNow));
            store.Select(id);
            history = provider.GetRequiredService<ITicketEventStore>().GetAll().ToArray();
        }
        var other = InitializeCli(Plan("second"));
        var files = Directory.GetFiles(plan.LocalPath, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, File.ReadAllBytes);
        var result = Cli("project", "abandon", id, "--reason", "Replace failed plan");
        Assert.Equal("abandoned", result.GetProperty("result").GetString());
        using var reopened = Provider();
        var events = reopened.GetRequiredService<ITicketEventStore>().GetAll();
        Assert.Equal(history, events.Take(history.Length));
        var abandoned = Assert.Single(events, e => e.EventKind == TicketEventKind.ProjectInitializationAbandoned);
        Assert.Equal(Boss, abandoned.ActorId);
        var evidence = JsonDocument.Parse(abandoned.Reason!).RootElement;
        Assert.Equal(id, evidence.GetProperty("Id").GetString());
        Assert.Equal((int)ProjectInitStep.Clone, evidence.GetProperty("Step").GetInt32());
        Assert.Equal(plan.LocalPath, evidence.GetProperty("Plan").GetProperty("LocalPath").GetString());
        Assert.Equal("Replace failed plan", evidence.GetProperty("Reason").GetString());
        var storeAfter = reopened.GetRequiredService<IProjectStore>();
        Assert.Null(storeAfter.Get(id));
        Assert.Null(storeAfter.SelectedId);
        Assert.Equal(other, Assert.Single(storeAfter.List()).ProjectId);
        foreach (var (path, bytes) in files) Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(files.Keys.Order(), Directory.GetFiles(plan.LocalPath, "*", SearchOption.AllDirectories).Order());
        var file = Path.Combine(root, "retry.json");
        File.WriteAllText(file, JsonSerializer.Serialize(plan, Json));
        var retry = Cli("project", "init", "--plan", file, "--existing");
        Assert.NotEqual(id, retry.GetProperty("initialization").GetProperty("id").GetString());
        Assert.Contains(events, e => e.EventKind == TicketEventKind.ProjectStepCompleted);
        Assert.Contains(events, e => e.EventKind == TicketEventKind.WizardPresented);
        Assert.Contains(events, e => e.EventKind == TicketEventKind.WizardCompleted);
    }

    [Theory]
    [InlineData(ProjectInitStep.Remote)]
    [InlineData(ProjectInitStep.Clone)]
    [InlineData(ProjectInitStep.Submodule)]
    [InlineData(ProjectInitStep.Datastore)]
    [InlineData(ProjectInitStep.MewMew)]
    [InlineData(ProjectInitStep.Branches)]
    public async Task EveryFailedStageCanBeAbandonedAndReinitializedWithoutChangingCheckout(ProjectInitStep failure)
    {
        var plan = ExistingPlan();
        using var provider = Provider(new Faults { FailAt = failure });
        var projects = provider.GetRequiredService<ProjectService>();
        var guidance = provider.GetRequiredService<GuidanceService>();
        var run = projects.StartExisting(plan, Boss);
        for (var step = ProjectInitStep.Remote; step <= failure; step++)
        {
            var presentation = projects.Present(run.Id, Boss);
            guidance.Complete(presentation.EventId, Boss, "review", "approve");
            if (step == failure) await Assert.ThrowsAsync<IOException>(() => projects.ResumeAsync(run.Id, Boss));
            else await projects.ResumeAsync(run.Id, Boss);
        }
        var files = Directory.GetFiles(plan.LocalPath, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, File.ReadAllBytes);
        projects.Abandon(run.Id, Boss, "Retry initialization");
        foreach (var (path, bytes) in files) Assert.Equal(bytes, File.ReadAllBytes(path));
        using var reopened = Provider();
        var retry = reopened.GetRequiredService<ProjectService>().StartExisting(plan, Boss);
        Assert.NotEqual(run.Id, retry.Id);
        Assert.Equal(ProjectInitStep.Remote, retry.Step);
        foreach (var (path, bytes) in files) Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void AbandonRefusalsLeaveRegistryUnchanged()
    {
        var complete = InitializeCli(Plan());
        using var provider = Provider();
        var projects = provider.GetRequiredService<ProjectService>();
        var active = projects.Start(Plan("pending"), Boss);
        var before = File.ReadAllBytes(Database);
        Assert.Throws<InvalidOperationException>(() => projects.Abandon(complete, Boss, "reason"));
        Assert.Throws<ArgumentException>(() => projects.Abandon("missing", Boss, "reason"));
        Assert.Throws<InvalidOperationException>(() => projects.Abandon(active.Id, Worker, "reason"));
        Assert.Throws<ArgumentException>(() => projects.Abandon(active.Id, Boss, " "));
        Assert.Equal(before, File.ReadAllBytes(Database));
    }

    [Fact]
    public void AbandonRecordsBeforeRemovalAndRollsBackIfRemovalFails()
    {
        using var provider = Provider();
        var projects = provider.GetRequiredService<ProjectService>();
        var run = projects.Start(Plan(), Boss);
        var history = provider.GetRequiredService<ITicketEventStore>().GetAll().ToArray();
        Scalar(Database, """
            CREATE TRIGGER block_abandon BEFORE DELETE ON project_initializations
            BEGIN SELECT RAISE(ABORT, 'injected delete failure'); END;
            """);
        Assert.Throws<SqliteException>(() => projects.Abandon(run.Id, Boss, "reason"));
        Assert.Equal(run, projects.Get(run.Id));
        Assert.Equal(history, provider.GetRequiredService<ITicketEventStore>().GetAll());
        Scalar(Database, "DROP TRIGGER block_abandon");
        Scalar(Database, """
            CREATE TRIGGER require_abandonment BEFORE DELETE ON project_initializations
            WHEN NOT EXISTS (SELECT 1 FROM events WHERE event_kind='project_initialization_abandoned')
            BEGIN SELECT RAISE(ABORT, 'missing abandonment event'); END;
            """);
        projects.Abandon(run.Id, Boss, "reason");
        Assert.Throws<ArgumentException>(() => projects.Get(run.Id));
    }

    [Fact]
    public void AbandonCannotRaceAnExecutingStage()
    {
        using var provider = Provider();
        var projects = provider.GetRequiredService<ProjectService>();
        var run = projects.Start(Plan(), Boss);
        var history = provider.GetRequiredService<ITicketEventStore>().GetAll().ToArray();
        using var lease = new FileStream(Path.Combine(root, $".kk-init-{run.Id}.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Assert.Throws<IOException>(() => projects.Abandon(run.Id, Boss, "reason"));
        Assert.Equal(run, projects.Get(run.Id));
        Assert.Equal(history, provider.GetRequiredService<ITicketEventStore>().GetAll());
    }

    [Theory]
    [InlineData("localPath", false)]
    [InlineData("ticketPattern", true)]
    public void CamelCasePlanErrorsNameKeyAndRequiredConvention(string key, bool nested)
    {
        var plan = JsonSerializer.SerializeToNode(Plan(), Json)!.AsObject();
        var target = nested ? plan["strategy"]!.AsObject() : plan;
        var expected = JsonNamingPolicy.SnakeCaseLower.ConvertName(key);
        target[key] = target[expected]!.DeepClone();
        target.Remove(expected);
        var file = Path.Combine(root, "invalid.json");
        File.WriteAllText(file, plan.ToJsonString());
        using var output = new StringWriter(); using var error = new StringWriter();
        Assert.Equal(1, MeOwVERsE.Cli.Program.Run(["--registry-db", Database, "--actor", "boss", "--json",
            "project", "init", "--plan", file], output, error));
        var message = JsonDocument.Parse(output.ToString()).RootElement.GetProperty("message").GetString()!;
        Assert.Contains("snake_case", message);
        Assert.Contains(key, message);
        Assert.Equal(0L, Scalar(Database, "SELECT COUNT(*) FROM project_initializations"));
    }

    [Theory]
    [InlineData("git@example.invalid:org/repo.git")]
    [InlineData("ssh://git@example.invalid/org/repo.git")]
    [InlineData("relative/repo.git")]
    [InlineData("https://example.invalid/")]
    public async Task RemoteErrorsDescribeAcceptedForms(string remote)
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(() => new CliVcsAdapter(new())
            .ExecuteProjectStepAsync(ProjectInitStep.Remote, Plan() with { RemoteUrl = remote }));
        Assert.Contains("HTTPS URL with a repository path", error.Message);
        Assert.Contains("absolute local repository path", error.Message);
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
        public Task CompleteInitializationAsync(ProjectPlan plan, CancellationToken cancellationToken = default) =>
            inner.CompleteInitializationAsync(plan, cancellationToken);
        public async Task CreateDatastoreAsync(ProjectPlan plan, ActorId boss, CancellationToken cancellationToken = default)
        { await inner.CreateDatastoreAsync(plan, boss, cancellationToken); faults.Check(ProjectInitStep.Datastore); }
        public async Task CreateMewMewAsync(ProjectPlan plan, CancellationToken cancellationToken = default)
        { await inner.CreateMewMewAsync(plan, cancellationToken); faults.Check(ProjectInitStep.MewMew); }
    }
    public void Dispose() => Directory.Delete(root, recursive: true);
}
