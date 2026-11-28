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

public sealed class ProjectDiscoveryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-add01-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, ".mewmew", "project.db");
    private string Deep => Path.Combine(root, "src", "nested", "deep");

    public ProjectDiscoveryTests() => Directory.CreateDirectory(Deep);

    private static void Seed(string database)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(database)!);
        var services = new ServiceCollection();
        services.AddTicketingSqlite(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString())
            .AddRegistrySqlite(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<RegistryService>().RegisterActor(new(new("boss"), "Boss", ActorKind.Human,
            DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
    }

    // Separate processes isolate cwd/environment from every other test running in parallel.
    private async Task<(int Code, JsonElement Json)> Invoke(string cwd, string[] args,
        Dictionary<string, string>? environment = null)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var arg in new[] { "--json", "--actor", "boss" }.Concat(args)) start.ArgumentList.Add(arg);
        foreach (var name in new[] { "MEOWVERSE_DB", "MEOWVERSE_REGISTRY_DB", "MEOWVERSE_WORKSPACE", "MEOWVERSE_MEW_MEW" })
            start.Environment.Remove(name);
        start.Environment["HOME"] = Path.Combine(root, "home");
        foreach (var (name, value) in environment ?? []) start.Environment[name] = value;
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("", await stderr);
        using var document = JsonDocument.Parse(await stdout);
        return (process.ExitCode, document.RootElement.Clone());
    }

    private async Task AssertPaths(string cwd, string workspace, string mewMew, string[] options,
        Dictionary<string, string>? environment = null, bool instruction = true)
    {
        if (instruction)
        {
            Directory.CreateDirectory(Path.Combine(mewMew, "Instructions"));
            File.WriteAllText(Path.Combine(mewMew, "Instructions", "task.md"), "Discovered instruction.");
        }
        var registered = await Invoke(cwd, [.. options, "register", "--title", "Discovered ticket",
            .. (instruction ? new[] { "--instruction", "Instructions/task.md" } : Array.Empty<string>())], environment);
        Assert.True(registered.Code == 0, registered.Json.ToString());
        var context = await Invoke(cwd, [.. options, "context"], environment);
        Assert.True(context.Code == 0, context.Json.ToString());
        Assert.Contains("Discovered ticket", File.ReadAllText(Path.Combine(workspace, "ContextFiles", "10_status.md")));
        if (instruction)
            Assert.Contains(Path.Combine(mewMew, "Instructions", "task.md"),
                File.ReadAllText(Path.Combine(workspace, "ContextFiles", "30_open_items.md")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindsRootFromRootOrDeepDirectory(bool deep)
    {
        Seed(Database);
        await AssertPaths(deep ? Deep : root, root, Path.Combine(root, "MewMew"), []);
        Assert.False(Directory.Exists(Path.Combine(Deep, "ContextFiles")));
        var list = await Invoke(Deep, ["list"]);
        Assert.Equal(0, list.Code);
        Assert.Single(list.Json.EnumerateArray()); // Existing array JSON shape is preserved.
    }

    [Fact]
    public async Task WorkerCanReportProgressAndSetWindFromNestedWorkingDirectory()
    {
        Seed(Database);
        string id;
        var connection = new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ToString();
        var services = new ServiceCollection(); services.AddTicketingSqlite(connection).AddRegistrySqlite(connection);
        using (var provider = services.BuildServiceProvider())
        {
            var ticketing = provider.GetRequiredService<TicketingService>();
            var ticket = ticketing.RegisterTicket("Working", new("boss")).Value!;
            id = ticket.Id.Value;
            Assert.True(ticketing.Transition(ticket.Id, TicketStatus.Ready, new("boss")).Success);
            Assert.True(ticketing.Transition(ticket.Id, TicketStatus.InProgress, new("boss")).Success);
        }
        var set = await Invoke(Deep, ["kk", "project", "wind", "breeze"]);
        Assert.True(set.Code == 0, set.Json.ToString());
        var get = await Invoke(Deep, ["kk", "project", "wind"]);
        Assert.Equal("breeze", get.Json.GetProperty("progress_wind").GetString());
        var progress = await Invoke(Deep, ["kk", "progress", id, "--percent", "42", "--note", "[42%] Working"]);
        Assert.True(progress.Code == 0, progress.Json.ToString());
        Assert.Equal(42, progress.Json.GetProperty("progress").GetProperty("percent").GetInt32());
        Assert.False(File.Exists(Path.Combine(Deep, ".mewmew", "project.db")));
    }

    [Fact]
    public async Task NearestProjectWins()
    {
        Seed(Database);
        Seed(Path.Combine(root, "src", ".mewmew", "project.db"));
        await AssertPaths(Deep, Path.Combine(root, "src"), Path.Combine(root, "src", "MewMew"), []);
        var outer = await Invoke(root, ["list"]);
        Assert.Equal(0, outer.Code);
        Assert.Empty(outer.Json.EnumerateArray());
    }

    [Theory]
    [InlineData("db")]
    [InlineData("workspace")]
    [InlineData("mew-mew")]
    public async Task ExplicitOptionOverridesOnlyItsOwnDiscoveredPath(string option)
    {
        Seed(Database);
        var db = Path.Combine(root, "explicit.db");
        if (option == "db") Seed(db);
        var workspace = option == "workspace" ? Path.Combine(root, "explicit-workspace") : root;
        var mewMew = option == "mew-mew" ? Path.Combine(root, "explicit-mew") : Path.Combine(root, "MewMew");
        var value = option switch { "db" => db, "workspace" => workspace, _ => mewMew };
        await AssertPaths(Deep, workspace, mewMew, ["--" + option, value]);
        if (option == "db")
        {
            var discovered = await Invoke(Deep, ["list"]);
            Assert.Empty(discovered.Json.EnumerateArray());
        }
    }

    [Fact]
    public async Task EnvironmentOverridesDiscoveryAndOptionsOverrideEnvironment()
    {
        Seed(Database);
        var envDb = Path.Combine(root, "env.db");
        Seed(envDb);
        var environment = new Dictionary<string, string>
        {
            ["MEOWVERSE_DB"] = envDb,
            ["MEOWVERSE_WORKSPACE"] = Path.Combine(root, "env-workspace"),
            ["MEOWVERSE_MEW_MEW"] = "env-mew"
        };
        await AssertPaths(Deep, environment["MEOWVERSE_WORKSPACE"],
            Path.Combine(environment["MEOWVERSE_WORKSPACE"], "env-mew"), [], environment);
        var workspace = Path.Combine(root, "option-workspace");
        await AssertPaths(Deep, workspace, Path.Combine(workspace, "option-mew"),
            ["--db", Database, "--workspace", workspace, "--mew-mew", "option-mew"], environment);
        var discovered = await Invoke(root, ["list"]);
        Assert.Single(discovered.Json.EnumerateArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrFileMarkerKeepsOriginalMissingDatabaseError(bool markerIsFile)
    {
        if (markerIsFile) File.WriteAllText(Path.Combine(root, ".mewmew"), "not a directory");
        var result = await Invoke(Deep, ["list"]);
        Assert.Equal(1, result.Code);
        Assert.Contains("--db or MEOWVERSE_DB", result.Json.GetProperty("message").GetString());
        Assert.False(File.Exists(Path.Combine(Deep, "project.db")));
    }

    [Fact]
    public async Task FileMarkerIsSkippedWhenParentProjectExists()
    {
        Seed(Database);
        File.WriteAllText(Path.Combine(root, "src", ".mewmew"), "not a directory");
        await AssertPaths(Deep, root, Path.Combine(root, "MewMew"), []);
    }

    [Fact]
    public async Task NoDiscoveryKeepsExplicitDatabaseAndLegacyWorkspaceDefaults()
    {
        var db = Path.Combine(root, "explicit.db");
        Seed(db);
        // Creating an instruction under .mewmew would itself enable project discovery.
        await AssertPaths(Deep, Deep, Path.Combine(Deep, ".mewmew"), ["--db", db], instruction: false);
    }

    [Fact]
    public async Task RegistryWithoutIdentityGivesGuidanceBeforeLegacyDiscovery()
    {
        Seed(Database);
        var result = await Invoke(Deep, ["--registry-db", Path.Combine(root, "installation.db"), "list"]);
        Assert.Equal(1, result.Code);
        Assert.Contains("No project root marker", result.Json.GetProperty("message").GetString());
        Assert.Contains("--project <id>", result.Json.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("language")]
    [InlineData("snapshot")]
    public async Task DefaultRegistryWithoutIdentityGivesGuidanceAndPreservesNoRegistryError(string command)
    {
        var env = new Dictionary<string, string> { ["HOME"] = Path.Combine(root, "home") };
        var registry = Path.Combine(env["HOME"], ".local/share/meowverse/installation.db");
        string[] args = command == "language"
            ? ["project", "language"] : ["snapshot", "--out", Path.Combine(root, "snapshot.json")];

        var legacy = await Invoke(Deep, args, env);
        Assert.Equal(1, legacy.Code);
        Assert.Contains("--db or MEOWVERSE_DB", legacy.Json.GetProperty("message").GetString());
        Assert.False(File.Exists(registry));

        // Management commands create the default registry even before actor authorization.
        await Invoke(Deep, ["project", "list"], env);
        Assert.True(File.Exists(registry));
        var result = await Invoke(Deep, args, env);
        var explicitRegistry = await Invoke(Deep, ["--registry-db", registry, .. args], env);
        const string guidance = "No project root marker (.meowverse/project.json) was found. Run inside a project root, pass --db, or pass --project <id>.";
        Assert.Equal(1, result.Code);
        Assert.Equal(1, explicitRegistry.Code);
        Assert.Equal(guidance, result.Json.GetProperty("message").GetString());
        Assert.Equal(explicitRegistry.Json.ToString(), result.Json.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExplicitProjectRoutesOutsideRootAndPreservesExplicitPaths(bool explicitPaths)
    {
        Seed(Database);
        var selectedRoot = Path.Combine(root, "selected");
        var selectedDb = Path.Combine(selectedRoot, "datastore", "project.db");
        Seed(selectedDb);
        var installation = Path.Combine(root, "installation.db");
        var services = new ServiceCollection();
        services.AddProjectRegistrySqlite(new SqliteConnectionStringBuilder { DataSource = installation, Pooling = false }.ToString());
        using (var provider = services.BuildServiceProvider())
        {
            var store = provider.GetRequiredService<IProjectStore>();
            var plan = new ProjectPlan("Selected", selectedRoot, "unused", "github", "unused", "unused", "Test", new());
            store.Save(new("selected", plan, ProjectInitStep.Complete, DateTimeOffset.UtcNow));
            store.Register(new("selected", plan.Name, selectedRoot, plan.RemoteUrl, plan.HostKind, plan.Strategy,
                selectedDb, DateTimeOffset.UtcNow));
            store.Select("selected");
        }
        var workspace = explicitPaths ? Path.Combine(root, "explicit-workspace") : selectedRoot;
        var mewMew = explicitPaths ? Path.Combine(workspace, "custom-mew") : Path.Combine(selectedRoot, "MewMew");
        string[] options = explicitPaths
            ? ["--registry-db", installation, "--project", "selected", "--workspace", workspace, "--mew-mew", "custom-mew"]
            : ["--registry-db", installation, "--project", "selected"];
        await AssertPaths(Deep, workspace, mewMew, options);
        var discovered = await Invoke(root, ["list"]);
        Assert.Empty(discovered.Json.EnumerateArray());
    }

    private static void RegisterProject(string registry, string id, string projectRoot, string database, string prefix)
    {
        Seed(database);
        var services = new ServiceCollection();
        services.AddProjectRegistrySqlite(new SqliteConnectionStringBuilder { DataSource = registry, Pooling = false }.ToString());
        using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<IProjectStore>();
        var plan = new ProjectPlan(id, projectRoot, "unused", "github", "unused", "unused", "Test", new(), TicketPrefix: prefix);
        store.Save(new(id, plan, ProjectInitStep.Complete, DateTimeOffset.UtcNow));
        store.Register(new(id, id, projectRoot, plan.RemoteUrl, plan.HostKind, plan.Strategy, database, DateTimeOffset.UtcNow));
        store.Select(id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MarkerBeatsStaleSelectionIncludingSnapshotAndDefaultRegistry(bool useDefault)
    {
        var registry = useDefault ? Path.Combine(root, ".local/share/meowverse/installation.db") : Path.Combine(root, "registry.db");
        Directory.CreateDirectory(Path.GetDirectoryName(registry)!);
        var b = Guid.NewGuid().ToString("D"); var a = Guid.NewGuid().ToString("D");
        RegisterProject(registry, b, root, Database, "B-");
        RegisterProject(registry, a, Path.Combine(root, "other"), Path.Combine(root, "other/project.db"), "A-");
        MeOwVERsE.Cli.Infrastructure.ProjectRootIdentity.Write(root, b);
        // A nearer legacy directory must not displace the marker root.
        Seed(Path.Combine(root, "src/.mewmew/project.db"));
        string[] options = useDefault ? [] : ["--registry-db", registry];
        var env = new Dictionary<string, string> { ["HOME"] = root };
        var ticket = await Invoke(Deep, [.. options, "--project", a, "register", "--title", "B ticket"], env);
        Assert.True(ticket.Code == 0, ticket.Json.ToString());
        Assert.Equal("B-0001", ticket.Json.GetProperty("id").GetString());
        var snapshot = Path.Combine(root, "snapshot.json");
        var result = await Invoke(Deep, [.. options, "snapshot", "--out", snapshot], env);
        Assert.True(result.Code == 0, result.Json.ToString());
        using var document = JsonDocument.Parse(File.ReadAllText(snapshot));
        Assert.Equal(b, document.RootElement.GetProperty("project").GetProperty("id").GetString());
        var selectedOnly = await Invoke(Path.GetTempPath(), ["--registry-db", registry, "list"], env);
        Assert.Equal(1, selectedOnly.Code);
        Assert.Contains("No project root marker", selectedOnly.Json.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("option")]
    [InlineData("environment")]
    [InlineData("default")]
    public async Task RegistryManagementInsideMarkedRootListsRegistryAndMarksAnotherProject(string registrySource)
    {
        var registry = registrySource == "default"
            ? Path.Combine(root, ".local/share/meowverse/installation.db") : Path.Combine(root, "registry.db");
        Seed(registry);
        var a = Guid.NewGuid().ToString("D"); var b = Guid.NewGuid().ToString("D");
        var aRoot = Path.Combine(root, "a");
        RegisterProject(registry, a, aRoot, Path.Combine(aRoot, "project.db"), "A-");
        RegisterProject(registry, b, root, Database, "B-");
        MeOwVERsE.Cli.Infrastructure.ProjectRootIdentity.Write(root, b);
        var env = new Dictionary<string, string> { ["HOME"] = root };
        if (registrySource == "environment") env["MEOWVERSE_REGISTRY_DB"] = registry;
        string[] options = registrySource == "option" ? ["--registry-db", registry] : [];

        var list = await Invoke(Deep, [.. options, "project", "list"], env);
        Assert.True(list.Code == 0, list.Json.ToString());
        Assert.Equal(new[] { a, b }, list.Json.GetProperty("projects").EnumerateArray()
            .Select(p => p.GetProperty("project_id").GetString()).ToArray());
        var mark = await Invoke(Deep, [.. options, "project", "mark", "--project-id", a, "--root", aRoot], env);
        Assert.True(mark.Code == 0, mark.Json.ToString());
        Assert.Equal(a, mark.Json.GetProperty("project_id").GetString());
        using var aMarker = JsonDocument.Parse(File.ReadAllText(Path.Combine(aRoot, ".meowverse/project.json")));
        Assert.Equal(a, aMarker.RootElement.GetProperty("project_id").GetString());
        using var bMarker = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, ".meowverse/project.json")));
        Assert.Equal(b, bMarker.RootElement.GetProperty("project_id").GetString());
    }

    [Fact]
    public async Task DefaultRegistryCreationUnknownIdsAndMarkConflicts()
    {
        var registry = Path.Combine(root, ".local/share/meowverse/installation.db");
        var env = new Dictionary<string, string> { ["HOME"] = root };
        var missing = await Invoke(Deep, ["--project", "missing", "list"], env);
        Assert.Equal(1, missing.Code);
        Assert.Contains("does not exist", missing.Json.GetProperty("message").GetString());
        await Invoke(Deep, ["project", "list"], env);
        Assert.True(File.Exists(registry));
        Seed(registry);
        var empty = await Invoke(Deep, ["project", "list"], env);
        Assert.Equal(0, empty.Code);
        Assert.Empty(empty.Json.GetProperty("projects").EnumerateArray());
        var a = Guid.NewGuid().ToString("D"); var b = Guid.NewGuid().ToString("D");
        RegisterProject(registry, a, Path.Combine(root, "a"), Path.Combine(root, "a/project.db"), "A-");
        RegisterProject(registry, b, Path.Combine(root, "b"), Path.Combine(root, "b/project.db"), "B-");
        var unknown = await Invoke(Deep, ["--project", Guid.NewGuid().ToString("D"), "list"], env);
        Assert.Equal(1, unknown.Code);
        Assert.Contains("Unknown registered project id", unknown.Json.GetProperty("message").GetString());
        var markedRoot = Path.Combine(root, "marked");
        var mark = await Invoke(Deep, ["project", "mark", "--project-id", a, "--root", markedRoot], env);
        Assert.True(mark.Code == 0, mark.Json.ToString());
        Assert.Equal(a, mark.Json.GetProperty("project_id").GetString());
        var path = mark.Json.GetProperty("path").GetString()!;
        Assert.Equal(a, JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("project_id").GetString());
        var conflict = await Invoke(Deep, ["project", "mark", "--project-id", b, "--root", markedRoot], env);
        Assert.Equal(1, conflict.Code);
        Assert.Contains("--force", conflict.Json.GetProperty("message").GetString());
        var forced = await Invoke(Deep, ["project", "mark", "--project-id", b, "--root", markedRoot, "--force"], env);
        Assert.Equal(0, forced.Code);
        Assert.Equal(b, JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("project_id").GetString());
        var defaultRoot = await Invoke(Deep, ["project", "mark", "--project-id", a], env);
        Assert.Equal(0, defaultRoot.Code);
        Assert.Equal(File.ReadAllText(Path.Combine(Deep, ".meowverse/project.json")),
            File.ReadAllText(defaultRoot.Json.GetProperty("path").GetString()!));
    }

    [Fact]
    public async Task MarkerWithoutRegistryUsesRootLegacyDatabaseAndMalformedNearestMarkerErrors()
    {
        Seed(Database);
        MeOwVERsE.Cli.Infrastructure.ProjectRootIdentity.Write(root, Guid.NewGuid().ToString("D"));
        Seed(Path.Combine(root, "src/.mewmew/project.db"));
        var env = new Dictionary<string, string> { ["HOME"] = Path.Combine(root, "no-home") };
        await AssertPaths(Deep, root, Path.Combine(root, "MewMew"), [], env);
        Directory.CreateDirectory(Path.Combine(root, "src/.meowverse"));
        File.WriteAllText(Path.Combine(root, "src/.meowverse/project.json"), "{broken");
        var result = await Invoke(Deep, ["list"], env);
        Assert.Equal(1, result.Code);
        Assert.Contains("Invalid project root marker", result.Json.GetProperty("message").GetString());
        var explicitDb = await Invoke(Deep, ["--db", Database, "list"], env);
        Assert.Equal(0, explicitDb.Code);
    }

    [Fact]
    public async Task HelpAndVersionNeedNoProjectOrRegisteredActor()
    {
        var help = await Invoke(Deep, ["--help"]);
        Assert.Equal(0, help.Code);
        Assert.Contains("Project discovery:", help.Json.GetProperty("help").GetString());
        var version = await Invoke(Deep, ["version"]);
        Assert.Equal(0, version.Code);
        Assert.Equal("0.1.0", version.Json.GetProperty("version").GetString());
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
