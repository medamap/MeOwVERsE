using MeOwVERsE.Tower.Application.Auth;
using MeOwVERsE.Tower.Application.Bootstrap;
using MeOwVERsE.Tower.Application.Dequeue;
using MeOwVERsE.Tower.Application.Front;
using MeOwVERsE.Tower.Application.Leases;
using MeOwVERsE.Tower.Application.Pull;
using MeOwVERsE.Tower.Application.Push;
using MeOwVERsE.Tower.Application.Queue;
using MeOwVERsE.Tower.Application.Registry;
using MeOwVERsE.Tower.Bootstrap.Seed;
using MeOwVERsE.Tower.Domain.Front;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Time;
using MeOwVERsE.Tower.Infrastructure.Bootstrap;
using MeOwVERsE.Tower.Infrastructure.Front;
using MeOwVERsE.Tower.Infrastructure.Persistence;
using MeOwVERsE.Tower.Infrastructure.Time;
using MeOwVERsE.Tower.Presentation;
using MeOwVERsE.Tower.Presentation.Front;

namespace MeOwVERsE.Tower.Bootstrap;

/// <summary>
/// The composition root of the tower.
/// This is the only place that knows the concrete implementations. The onion layers depend on the
/// abstractions of the inner layers; the wiring is done here, once, and it is the only place that
/// may mention a concrete class of a layer that is not the innermost one.
/// The bootstrap holds no rule of the tower: it builds the object graph and hands it over.
/// </summary>
public sealed class TowerBootstrap : IDisposable
{
    /// <summary>The name of the environment variable that carries the path of the database file.</summary>
    public const string DatabasePathVariable = "TOWER_DATABASE_PATH";

    /// <summary>The name of the environment variable that turns the seeding of the tower on.</summary>
    public const string SeedVariable = "TOWER_SEED";

    private TowerDatabase? _database;
    private SqliteRepositoryRegistry? _repositories;
    private SqliteTokenRegistry? _tokens;
    private SqliteNodeRegistry? _nodes;
    private IClock? _clock;
    private LocalAccountStore? _accounts;

    /// <summary>
    /// Builds the object graph of the tower and returns the controller that serves it.
    /// </summary>
    /// <param name="databasePath">The path of the SQLite database file. When it is null the path
    /// is read from the environment and falls back to the default under the data directory of the
    /// repository.</param>
    public TowerController Kernel(string? databasePath = null)
    {
        var controller = Build(databasePath);
        return controller.Api;
    }

    /// <summary>
    /// Builds the object graph of the tower and returns the kernel that serves it.
    /// The kernel answers the two kinds of paths the tower has: the paths under
    /// /{name}.mewmew/api belong to the protocol, and every other path under /{name}.mewmew
    /// belongs to the front (spec 9.2).
    /// </summary>
    /// <param name="databasePath">The path of the SQLite database file. When it is null the path
    /// is read from the environment and falls back to the default under the data directory of the
    /// repository.</param>
    public TowerKernel Build(string? databasePath = null)
    {
        _database = new TowerDatabase(databasePath ?? DatabasePath());
        _clock = new SystemClock();
        _repositories = new SqliteRepositoryRegistry(_database, _clock);
        _tokens = new SqliteTokenRegistry(_database);
        _nodes = new SqliteNodeRegistry(_database);
        _accounts = new LocalAccountStore(_database);

        var authentication = new AuthenticationService(_tokens, _nodes, _clock);
        var pull = new PullService();
        var push = new PushService();
        var queue = new QueueService(_clock);
        var dequeue = new DequeueService(_clock);
        var leaseExtend = new LeaseExtendService(_clock);

        // The bootstrap of the tower (TOWER-M2 design 2). The configuration file is looked for
        // outside the web root, and the state of the bootstrap lives in the database of the
        // tower. The credential of the bootstrap is never stored in the database.
        var bootstrapConfig = new BootstrapConfigProvider(
            SourceRoot(),
            Directory.GetCurrentDirectory());
        var bootstrap = new BootstrapService(
            new BootstrapStateStore(_database),
            _accounts,
            _clock);

        // The authentication of the human front users. The provider is replaceable: the local
        // accounts are the first implementation of the boundary, and an OIDC, SAML or LDAP
        // provider takes its place when a company deploys the tower.
        //
        // The same service is the credential of the front and one of the two credential planes
        // of the operations on the users (design 8.3).
        var frontAuthentication = new FrontAuthenticationService(FrontAuthProvider());

        // The registration and the administration of the users of the front (TOWER-M2 design
        // 3.3). The service holds the rules of the users; the controller turns its answers into
        // responses.
        var users = new UserRegistrationService(_accounts);

        var api = new TowerController(_repositories, authentication, pull, push, queue, dequeue,
            leaseExtend, _clock, bootstrap, bootstrapConfig, users, frontAuthentication);

        // The front of the tower (spec 9). The authentication provider of the human users is
        // replaceable: the local accounts are the first implementation of the boundary, and an
        // OIDC, SAML or LDAP provider takes its place when a company deploys the tower.
        //
        // The themes of the front are discovered from the directory of the themes, and the
        // options of the display are resolved out of the request and the cookies of the consent
        // (MCT-0029, TOWER-6-THEME).
        var themes = FrontThemes();
        var panel = new FrontOptionsPanel();
        FrontStyles.UseThemes(themes);

        var front = new FrontController(_repositories, new ProjectionService(), frontAuthentication,
            FrontRenderer(themes, panel), new LoginPageRenderer(themes, panel),
            new FrontOptionsResolver(themes), new BootstrapPageRenderer(themes, panel),
            bootstrapConfig, bootstrap, new UserPageRenderer(themes, panel), users,
            new AdminPageRenderer(themes, panel));

        return new TowerKernel(api, front);
    }

    /// <summary>
    /// The registry of the themes of the front (MCT-0029, TOWER-6-THEME).
    ///
    /// The themes are discovered from the directory of the themes: dropping a file of a style
    /// sheet in there makes a new theme selectable.
    /// </summary>
    public FrontThemes FrontThemes() => new();

    /// <summary>
    /// The authentication provider of the human front users (spec 5.5).
    /// The provider is the boundary that lets an identity provider of a company take the place
    /// of the local accounts. The tower holds no password either way.
    /// </summary>
    public IFrontAuthProvider FrontAuthProvider()
    {
        RequireBuilt();
        return new LocalAccountProvider(_accounts!, _clock!);
    }

    /// <summary>
    /// The renderer of the front (the scope item 5 of the instruction).
    /// The design of the front is not decided yet, so the renderer is plain HTML and it is
    /// replaceable: another implementation of IFrontRenderer takes its place here.
    /// </summary>
    /// <param name="themes">The registry of the themes of the front.</param>
    /// <param name="panel">The panel of the display options.</param>
    public IFrontRenderer FrontRenderer(FrontThemes? themes = null, FrontOptionsPanel? panel = null) =>
        new PlainHtmlRenderer(themes, panel);

    /// <summary>
    /// The registration of the nodes, for the operations the tower performs on itself.
    /// </summary>
    public NodeRegistrationService Registration()
    {
        RequireBuilt();
        return new NodeRegistrationService(_nodes!, _tokens!, _clock!);
    }

    /// <summary>
    /// The registry of the actor tokens, for the seeding of the tower.
    /// </summary>
    public SqliteTokenRegistry TokenRegistry()
    {
        RequireBuilt();
        return _tokens!;
    }

    /// <summary>
    /// The registry of the nodes, for the seeding of the tower.
    /// </summary>
    public SqliteNodeRegistry NodeRegistry()
    {
        RequireBuilt();
        return _nodes!;
    }

    /// <summary>
    /// The store of the local accounts of the front, for the seeding of the tower.
    /// </summary>
    public LocalAccountStore AccountStore()
    {
        RequireBuilt();
        return _accounts!;
    }

    /// <summary>
    /// The clock of the tower, for the seeding of the tower.
    /// </summary>
    public IClock TowerClock()
    {
        RequireBuilt();
        return _clock!;
    }

    /// <summary>
    /// Applies the seed plan to the tower, when the environment asks for the seeding.
    /// </summary>
    public void SeedIfAsked()
    {
        if (!SeedingAsked()) return;
        RequireBuilt();
        ConformanceSeed.Apply(_nodes!, _tokens!, _clock!, SeedPlan.FromEnvironment());
        FrontSeedPlan.Apply(_accounts!, _clock!);
    }

    /// <summary>
    /// Applies the plan of the nodes and the actor tokens to the tower, and nothing else.
    ///
    /// The plan of the accounts of the front is not applied: a test that walks the machine plane
    /// needs the actor tokens, and it needs no account of the front. The helper is the mirror of
    /// tools/seed_boss_actor.php of the PHP tower.
    /// </summary>
    public void SeedActors()
    {
        RequireBuilt();
        ConformanceSeed.Apply(_nodes!, _tokens!, _clock!, SeedPlan.FromEnvironment());
    }

    /// <summary>Closes the database of the tower.</summary>
    public void Dispose() => _database?.Dispose();

    /// <summary>Fails when the tower has not been built yet.</summary>
    private void RequireBuilt()
    {
        if (_database is null || _repositories is null || _tokens is null || _nodes is null
            || _accounts is null || _clock is null)
            throw new InvalidOperationException("The bootstrap must build the tower before it is used.");
    }

    /// <summary>
    /// The path of the SQLite database file.
    /// The path is configurable through the environment variable TOWER_DATABASE_PATH, so that the
    /// production host and the test run may use different files. The default is a file under the
    /// data directory of the repository.
    /// </summary>
    public static string DatabasePath()
    {
        var configured = Environment.GetEnvironmentVariable(DatabasePathVariable);
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
        return DefaultDatabasePath();
    }

    /// <summary>
    /// The default path of the SQLite database file: data/tower.sqlite under the repository.
    /// </summary>
    public static string DefaultDatabasePath() =>
        Path.Combine(RepositoryRoot(), "data", "tower.sqlite");

    /// <summary>
    /// The root of the repository the tower runs from.
    /// </summary>
    public static string RepositoryRoot()
    {
        // The host runs from the output directory of the build, so the root is found by walking
        // up from the current directory until the marker of the repository is found.
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MeOwVERsE.sln"))) return directory.FullName;
            directory = directory.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    /// <summary>
    /// The root of the source of the tower.
    /// It is the directory the source of the tower lives in: src/Tower under the repository. The
    /// configuration file of the bootstrap is looked for in the `config/` directory next to it,
    /// and never below the web root (TOWER-M2 design 2.1 and 8.6).
    /// </summary>
    public static string SourceRoot()
    {
        var root = RepositoryRoot();
        var candidate = Path.Combine(root, "src", "Tower");
        if (Directory.Exists(candidate)) return candidate;
        return root;
    }

    /// <summary>
    /// Whether the seeding of the tower is asked for.
    /// The environment variable TOWER_SEED decides it. The seeding is off unless it is asked
    /// for, so that a production host never seeds itself.
    /// </summary>
    public static bool SeedingAsked()
    {
        var configured = Environment.GetEnvironmentVariable(SeedVariable);
        if (configured is null) return false;
        var value = configured.Trim().ToLowerInvariant();
        return value is "1" or "true" or "yes" or "on";
    }
}
