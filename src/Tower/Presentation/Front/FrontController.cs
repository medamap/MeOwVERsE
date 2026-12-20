using System.Text.Json;
using MeOwVERsE.Tower.Application.Bootstrap;
using MeOwVERsE.Tower.Application.Front;
using MeOwVERsE.Tower.Domain.Bootstrap;
using MeOwVERsE.Tower.Domain.Front;
using MeOwVERsE.Tower.Domain.Repositories;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The controller of the front of the tower (spec 9.1, spec 9.2, spec 9.3).
/// The front answers two shapes of the same view:
/// - the unauthenticated front is the public projection. It is cut by the visibility rules, and
///   nothing private may appear in it. That is the hard security condition of the ticket.
/// - the authenticated front is the full view. It holds everything the repository holds.
/// The two are built by the same projection service, so a private item cannot leak into the
/// unauthenticated view by a mistake in one of the two paths. The only difference between them is
/// the visibility cut.
/// The controller holds no rule of the tower: the resolution of the path is the resolver's work
/// and the cut of the view is the projection service's work.
/// </summary>
public sealed class FrontController
{
    /// <summary>The media type of the HTML answer.</summary>
    public const string HtmlContentType = "text/html; charset=utf-8";

    /// <summary>The media type of the JSON answer.</summary>
    public const string JsonContentType = "application/json; charset=utf-8";

    /// <summary>The query parameter that asks for the JSON answer instead of the HTML one.</summary>
    public const string FormatParameter = "format";

    /// <summary>The query parameter that asks for the full view, with a credential that carries it.</summary>
    public const string CredentialParameter = "credential";

    /// <summary>The segment that asks the front to open a session of a human user.</summary>
    public const string SignInSegment = "sign-in";

    /// <summary>The segment that shows the page of the sign in of a human user.</summary>
    public const string LoginSegment = "login";

    /// <summary>The segment that closes the session of a human user.</summary>
    public const string LogoutSegment = "logout";

    /// <summary>The segment that shows the page of the own account (TOWER-M2-3A).</summary>
    public const string MeSegment = "me";

    /// <summary>The segment that opens the page of another account of the front (TOWER-M2-3A).</summary>
    public const string UsersSegment = "users";

    /// <summary>The segment that opens the page of the administration of the front (TOWER-M2-3B).</summary>
    public const string AdminSegment = "admin";

    /// <summary>The segment that names the icon of an account (TOWER-M2 design 5.7).</summary>
    public const string IconSegment = "icon";

    private readonly IRepositoryRegistry _repositories;
    private readonly ProjectionService _projection;
    private readonly FrontAuthenticationService _authentication;
    private readonly IFrontRenderer _renderer;
    private readonly LoginPageRenderer? _loginPage;
    private readonly FrontOptionsResolver? _options;
    private readonly BootstrapPageRenderer? _bootstrapPage;
    private readonly IBootstrapConfigProvider? _bootstrapConfig;
    private readonly BootstrapService? _bootstrap;
    private readonly UserPageRenderer? _userPages;
    private readonly UserRegistrationService? _users;
    private readonly AdminPageRenderer? _adminPage;

    /// <summary>
    /// Creates the controller.
    /// </summary>
    /// <param name="repositories">The registry of the repositories.</param>
    /// <param name="projection">The service that builds the projection.</param>
    /// <param name="authentication">The service that resolves the human user.</param>
    /// <param name="renderer">The renderer of the front.</param>
    /// <param name="loginPage">The renderer of the page of the sign in.</param>
    /// <param name="options">The resolver of the display options.</param>
    /// <param name="bootstrapPage">The renderer of the screens of the initialization.</param>
    /// <param name="bootstrapConfig">The finder of the configuration file of the bootstrap.</param>
    /// <param name="bootstrap">The service of the bootstrap.</param>
    /// <param name="userPages">The renderer of the pages of the users.</param>
    /// <param name="users">The service of the registration and of the administration of the users.</param>
    /// <param name="adminPage">The renderer of the page of the administration.</param>
    public FrontController(IRepositoryRegistry repositories, ProjectionService projection,
        FrontAuthenticationService authentication, IFrontRenderer renderer,
        LoginPageRenderer? loginPage = null, FrontOptionsResolver? options = null,
        BootstrapPageRenderer? bootstrapPage = null, IBootstrapConfigProvider? bootstrapConfig = null,
        BootstrapService? bootstrap = null, UserPageRenderer? userPages = null,
        UserRegistrationService? users = null, AdminPageRenderer? adminPage = null)
    {
        _repositories = repositories;
        _projection = projection;
        _authentication = authentication;
        _renderer = renderer;
        _loginPage = loginPage;
        _options = options;
        _bootstrapPage = bootstrapPage;
        _bootstrapConfig = bootstrapConfig;
        _bootstrap = bootstrap;
        _userPages = userPages;
        _users = users;
        _adminPage = adminPage;
    }

    /// <summary>
    /// Answers a request that addresses the front.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    public TowerResponse Handle(FrontRoute route, FrontRequest request)
    {
        var method = request.Method;
        var query = request.Query;

        // The sign in is the one operation of the front. It opens a session of the human front
        // user, and it is the only place the password of a user is handled.
        if (route.Segments.Count == 1 && route.Segments[0] == SignInSegment)
        {
            return HandleSignIn(method, request.Body);
        }

        // The logo of the tower is a static asset of the front. It is answered before the path is
        // resolved into a target of the tree, because it addresses no node of the tree.
        if (FrontLogo.Addresses(route.Segments))
        {
            return HandleLogo(request);
        }

        // The icon of an account is a static asset of the front as well (TOWER-M2 design 5.4).
        // Its path has three segments below the repository, so it is told apart from the logo by
        // its shape. The icon is answered without an authentication: an icon is a face, and not a
        // secret.
        if (FrontIconAsset.Addresses(route.Segments))
        {
            return HandleIcon(request, route.Segments[2]);
        }

        // The page of the sign in and the closing of a session are the browser way of the same
        // operation. They are reserved segments of the front, so they are answered before the
        // path is resolved into a target of the tree.
        if (route.Segments.Count == 1 && route.Segments[0] == LoginSegment)
        {
            return HandleLogin(route, request);
        }
        if (route.Segments.Count == 1 && route.Segments[0] == LogoutSegment)
        {
            return HandleLogout(route, request);
        }

        // The screen of the initialization takes the place of the projection while the tower
        // holds no administrator (TOWER-M2 design 2.3). Every path of the repository answers the
        // screen, and the screen carries no form: the registration is done by an API call.
        //
        // The screen is asked for only when the tower really holds no administrator. The state
        // of the tower decides it, and not the configuration file: the screen never comes back
        // once an administrator was registered, not even when that administrator was deleted
        // (design 2.3 and 2.5).
        var bootstrapScreen = BootstrapScreen();
        if (bootstrapScreen is not null)
        {
            return HandleBootstrapScreen(route, request, bootstrapScreen);
        }

        // The page of the own account and the page of another account are the reserved segments
        // of the users of the front (TOWER-M2-3A). They are answered before the path is resolved
        // into a target of the tree, because they address a user and not a node of the tree.
        if (route.Segments.Count == 1 && route.Segments[0] == MeSegment)
        {
            return HandleMe(route, request);
        }
        if (route.Segments.Count == 2 && route.Segments[0] == MeSegment && route.Segments[1] == IconSegment)
        {
            // The upload of the icon of the own account is the front plane of the upload
            // (TOWER-M2 design 5.7). It calls the same application entrance as the API plane.
            // The upload itself arrives with the actor profiles (TOWER-M2-6D): the segment is
            // reserved now, so that the 405 of the front does not swallow it.
            return HandleOwnIconUpload(request);
        }
        if (route.Segments.Count == 2 && route.Segments[0] == UsersSegment)
        {
            return HandleUserPage(route, request, route.Segments[1]);
        }

        // The page of the administration and the registration of a user are the reserved segments
        // of the administration of the front (TOWER-M2-3B). They are answered before the path is
        // resolved into a target of the tree, and the POST is answered before the GET-only check
        // below refuses it.
        if (route.Segments.Count == 1 && route.Segments[0] == AdminSegment)
        {
            return HandleAdminPage(route, request);
        }
        if (route.Segments.Count == 2
            && route.Segments[0] == AdminSegment
            && route.Segments[1] == UsersSegment)
        {
            return HandleAdminUsers(route, request);
        }

        if (method != "GET")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The front is a GET request.");
        }

        var repository = _repositories.Open(route.Repository);
        var tree = repository.DomainTree();

        var target = FrontResolver.Resolve(route.Repository, route.Segments, tree,
            domainId => repository.MilestoneSlugsOf(domainId));
        if (target is null)
        {
            return TowerResponse.Error(404, "not_found", "The path addresses nothing in the tower.");
        }

        // The credential of the request decides whether the answer is the public projection or
        // the full view. An absent credential is the public projection, and the public projection
        // is the safe side: the default is private (spec 9.3).
        var user = _authentication.Authenticate(CredentialOf(request));
        var complete = user is not null;

        var projection = _projection.Project(repository, target, complete);
        var wire = projection.ToWire();

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-Tower-Front-View"] = complete ? "full" : "public",
            ["X-Tower-Front-Provider"] = _authentication.ProviderName(),
            ["X-Tower-Front-Renderer"] = _renderer.Name()
        };

        if (WantsJson(query))
        {
            return new TowerResponse(200, wire, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = JsonContentType,
                ["X-Tower-Front-View"] = headers["X-Tower-Front-View"],
                ["X-Tower-Front-Provider"] = headers["X-Tower-Front-Provider"],
                ["X-Tower-Front-Renderer"] = headers["X-Tower-Front-Renderer"]
            });
        }

        var resolution = ResolveOptions(request);
        var context = new FrontRenderContext(
            resolution.Options,
            resolution.Consent,
            request.Path,
            true,
            user is null ? null : FrontViewer.Of(user));

        return WithCookies(new TowerResponse(200,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["html"] = _renderer.Render(wire, TitleOf(wire), context)
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType,
                ["X-Tower-Front-View"] = headers["X-Tower-Front-View"],
                ["X-Tower-Front-Provider"] = headers["X-Tower-Front-Provider"],
                ["X-Tower-Front-Renderer"] = headers["X-Tower-Front-Renderer"],
                ["X-Tower-Front-Theme"] = resolution.Options.Theme,
                ["X-Tower-Front-Font-Step"] = resolution.Options.FontStep.ToString(),
                ["X-Tower-Front-Refresh"] = resolution.Options.Refresh
            }),
            resolution.Cookies);
    }

    /// <summary>
    /// The sign in at the root of the tower.
    ///
    /// The path /login carries no repository, so it is answered before the repository of a path is
    /// resolved. When the tower holds exactly one repository, the answer is a redirect to the
    /// page of the sign in of that repository. When it holds several, the answer is a page that
    /// lists them.
    /// </summary>
    /// <param name="request">The request.</param>
    public TowerResponse HandleRootLogin(FrontRequest request)
    {
        if (request.Method != "GET")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The sign in is a GET request.");
        }

        var names = _repositories.All().Select(descriptor => descriptor.Name).ToArray();
        Array.Sort(names, StringComparer.Ordinal);

        if (names.Length == 1)
        {
            return TowerResponse.Redirect("/" + names[0] + FrontRoute.RepositorySuffix + "/" + LoginSegment,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Content-Type"] = HtmlContentType
                });
        }
        if (names.Length == 0)
        {
            return TowerResponse.Error(404, "not_found", "The tower holds no repository yet.");
        }

        var resolution = ResolveOptions(request);
        var context = new FrontRenderContext(
            resolution.Options,
            resolution.Consent,
            request.Path,
            false);

        return WithCookies(new TowerResponse(200,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["html"] = _loginPage?.RenderPicker(names, context) ?? string.Empty
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType,
                ["X-Tower-Front-Renderer"] = LoginPageRenderer.Name,
                ["X-Tower-Front-Theme"] = resolution.Options.Theme,
                ["X-Tower-Front-Font-Step"] = resolution.Options.FontStep.ToString(),
                ["X-Tower-Front-Refresh"] = resolution.Options.Refresh
            }),
            resolution.Cookies);
    }

    /// <summary>
    /// The configuration of the bootstrap, when the tower is wired for the initialization.
    ///
    /// The value is null when the tower holds no service of the bootstrap at all, and then the
    /// front shows the projection as it always did.
    ///
    /// The screen of the initialization is shown while the tower holds no administrator. It is
    /// shown never again once an administrator was registered: the state of the tower remembers
    /// that an administrator was there, even after that administrator was deleted (design 2.3
    /// and 2.5). A tower that was seeded with an administrator never shows the screen at all.
    /// </summary>
    private BootstrapConfig? BootstrapScreen()
    {
        if (_bootstrapPage is null || _bootstrapConfig is null || _bootstrap is null) return null;
        // An administrator was registered already: the screen of the initialization is over and
        // it never comes back (design 2.3 and 2.5).
        if (_bootstrap.AdministratorRegistered()) return null;
        // An administrator is in the tower right now: the tower is not uninitialized, so the
        // screen of the initialization is not its page (design 2.3).
        if (_bootstrap.AdministratorExists()) return null;
        return _bootstrapConfig.Config();
    }

    /// <summary>
    /// Answers the screen of the initialization of the tower (TOWER-M2 design 2.3 and 2.4).
    ///
    /// The guidance screen is shown when the configuration file exists and is enabled. The
    /// uninitialized screen is shown when it is missing or turned off: the steps of the guidance
    /// screen do not hold then, so another screen says which part is missing (design 2.4).
    ///
    /// A request that asks for the JSON form of the front gets the JSON form of the
    /// initialization, so that the convention of the front holds on every path (design 7.1). The
    /// document carries the state of the initialization and nothing else: no path of the
    /// configuration file, no part of its content, and no name of a user (design 8.4).
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    /// <param name="config">The configuration of the bootstrap.</param>
    private TowerResponse HandleBootstrapScreen(FrontRoute route, FrontRequest request,
        BootstrapConfig config)
    {
        if (request.Method != "GET")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The front is a GET request.");
        }

        var resolution = ResolveOptions(request);
        var context = new FrontRenderContext(
            resolution.Options,
            resolution.Consent,
            request.Path,
            false);

        if (WantsJson(request.Query))
        {
            return new TowerResponse(200,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["status"] = "ok",
                    ["repository"] = route.RepositoryFullName(),
                    ["initialized"] = false,
                    ["bootstrap_available"] = config.HoldsCredential(),
                    ["administrator_registered"] = false,
                    ["guidance"] = new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["steps"] = BootstrapPageRenderer.Steps.ToArray(),
                        ["endpoint"] = "/" + route.RepositoryFullName() + "/api/v1/bootstrap/register",
                        ["status_endpoint"] = "/" + route.RepositoryFullName() + "/api/v1/bootstrap/status"
                    },
                    ["notice"] = BootstrapPageRenderer.Notice
                },
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Content-Type"] = JsonContentType,
                    ["X-Tower-Front-Renderer"] = BootstrapPageRenderer.Name
                });
        }

        var html = config.HoldsCredential()
            ? _bootstrapPage!.RenderGuidance(route.Repository, context)
            : _bootstrapPage!.RenderUninitialized(route.Repository, config, context);

        return WithCookies(new TowerResponse(200,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["html"] = html
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType,
                ["X-Tower-Front-Renderer"] = BootstrapPageRenderer.Name,
                ["X-Tower-Front-Theme"] = resolution.Options.Theme,
                ["X-Tower-Front-Font-Step"] = resolution.Options.FontStep.ToString(),
                ["X-Tower-Front-Refresh"] = resolution.Options.Refresh
            }),
            resolution.Cookies);
    }

    /// <summary>
    /// Answers the page of the own account.
    ///
    /// The page shows the account that the session belongs to (TOWER-M2-3A). The screen is
    /// reserved for a signed in user: without a credential the page is not answered, and an
    /// absent credential is not a state that carries the page of an account.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    private TowerResponse HandleMe(FrontRoute route, FrontRequest request)
    {
        var missing = UserScreensMissing();
        if (missing is not null) return missing;

        // The repository is looked up with Find(), and not with Open(): Open() would create the
        // repository on the spot, and the page of an account must not create a repository.
        if (_repositories.Find(route.Repository) is null)
        {
            return TowerResponse.Error(404, "not_found", "The tower holds no such repository.");
        }

        var user = _authentication.Authenticate(CredentialOf(request));
        if (user is null)
        {
            return TowerResponse.Error(401, "unauthenticated", "The page of an account needs a session.");
        }

        var ownName = FrontViewer.Of(user).UserName;
        var outcome = _users!.Detail(UserOperator.OfUser(user), ownName);
        if (!outcome.Succeeded() || outcome.User is null)
        {
            return TowerResponse.Error(outcome.Status(), outcome.Reason, outcome.Detail);
        }

        var actors = ActorsOf(route, new[] { user.UserId });

        return RenderUserPage(route, request, outcome.User, actors);
    }

    /// <summary>
    /// Answers the page of another account of the front.
    ///
    /// The page of another account is the privilege of an administrator (TOWER-M2-3A). The
    /// refusal of a plain user is answered before the account is looked up, so that the existence
    /// of an account is not revealed to a caller without the privilege.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    /// <param name="name">The name of the account the page is about.</param>
    private TowerResponse HandleUserPage(FrontRoute route, FrontRequest request, string name)
    {
        var missing = UserScreensMissing();
        if (missing is not null) return missing;

        if (_repositories.Find(route.Repository) is null)
        {
            return TowerResponse.Error(404, "not_found", "The tower holds no such repository.");
        }

        var user = _authentication.Authenticate(CredentialOf(request));
        if (user is null)
        {
            return TowerResponse.Error(401, "unauthenticated", "The page of an account needs a session.");
        }

        if (!user.IsAdministrator())
        {
            return TowerResponse.Error(
                403,
                "permission_denied",
                "Only an administrator may open the page of another account.");
        }

        var outcome = _users!.Detail(UserOperator.OfUser(user), name);
        if (!outcome.Succeeded() || outcome.User is null)
        {
            return TowerResponse.Error(outcome.Status(), outcome.Reason, outcome.Detail);
        }

        var actors = ActorsOf(route, new[] { outcome.User.UserId });

        return RenderUserPage(route, request, outcome.User, actors);
    }

    /// <summary>
    /// Answers the page of the administration of the front.
    ///
    /// The page is the privilege of the boss (TOWER-M2-3B). The refusal of a plain user is
    /// answered before the list of the users is read, so that no account is revealed to a caller
    /// without the privilege.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    private TowerResponse HandleAdminPage(FrontRoute route, FrontRequest request)
    {
        var missing = AdminScreenMissing();
        if (missing is not null) return missing;

        if (_repositories.Find(route.Repository) is null)
        {
            return TowerResponse.Error(404, "not_found", "The tower holds no such repository.");
        }

        var user = _authentication.Authenticate(CredentialOf(request));
        if (user is null)
        {
            return TowerResponse.Error(401, "unauthenticated",
                "The page of the administration needs a session.");
        }

        if (!user.IsAdministrator())
        {
            return TowerResponse.Error(
                403,
                "permission_denied",
                "Only a boss may open the page of the administration.");
        }

        if (request.Method != "GET")
        {
            return TowerResponse.Error(405, "method_not_allowed",
                "The page of the administration is a GET request.");
        }

        var outcome = _users!.List(UserOperator.OfUser(user));
        if (!outcome.Succeeded())
        {
            return TowerResponse.Error(outcome.Status(), outcome.Reason, outcome.Detail);
        }

        var actors = ActorsOf(route, UserIdsOf(outcome.Users));

        return RenderAdminPage(route, request, outcome.Users, actors, null);
    }

    /// <summary>
    /// Answers the registration of a user from the administration page.
    ///
    /// The registration goes through the same application entry as the POST of the API
    /// (TOWER-M2-3B): the same service, the same request keys. On success the browser is sent back
    /// to the page of the administration; on failure the form is answered again with the error, and
    /// the tower does not crash.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    private TowerResponse HandleAdminUsers(FrontRoute route, FrontRequest request)
    {
        var missing = AdminScreenMissing();
        if (missing is not null) return missing;

        if (_repositories.Find(route.Repository) is null)
        {
            return TowerResponse.Error(404, "not_found", "The tower holds no such repository.");
        }

        var user = _authentication.Authenticate(CredentialOf(request));
        if (user is null)
        {
            return TowerResponse.Error(401, "unauthenticated", "The registration needs a session.");
        }

        if (!user.IsAdministrator())
        {
            return TowerResponse.Error(
                403,
                "permission_denied",
                "Only a boss may register a user.");
        }

        if (request.Method != "POST")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The registration is a POST request.");
        }

        var fields = request.FormBody() ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var outcome = _users!.Register(UserOperator.OfUser(user), MembersOf(fields));

        if (outcome.Succeeded())
        {
            return TowerResponse.Redirect(
                "/" + route.RepositoryFullName() + "/" + AdminSegment,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Content-Type"] = HtmlContentType
                });
        }

        // The form is answered again with the error of the registration. The list of the users is
        // read once more so that the page holds the accounts of the moment.
        var list = _users.List(UserOperator.OfUser(user));
        var users = list.Succeeded() ? list.Users : Array.Empty<UserSummary>();

        var actors = ActorsOf(route, UserIdsOf(users));

        return RenderAdminPage(route, request, users, actors,
            outcome.Detail.Length > 0 ? outcome.Detail : outcome.Reason);
    }

    /// <summary>
    /// The answer when the screen of the administration is not wired into the controller.
    ///
    /// The screen is an optional dependency of the controller: a wiring that holds no screen
    /// answers the page with the same absence as an unknown path.
    /// </summary>
    private TowerResponse? AdminScreenMissing()
    {
        if (_users is null || _adminPage is null)
        {
            return TowerResponse.Error(404, "not_found", "The tower holds no page of the administration.");
        }
        return null;
    }

    /// <summary>
    /// The answer when the screens of the users are not wired into the controller.
    ///
    /// The screens are optional dependencies of the controller: a wiring that holds no screen
    /// answers the page with the same absence as an unknown path.
    /// </summary>
    private TowerResponse? UserScreensMissing()
    {
        if (_users is null || _userPages is null)
        {
            return TowerResponse.Error(404, "not_found", "The tower holds no page of a user.");
        }
        return null;
    }

    /// <summary>
    /// The actors of the accounts a page lists (TOWER-M2-4D).
    ///
    /// The actors are read through the same application entry as the machine plane (design 5.5):
    /// the list of each account is taken from the ledger of the repository the page belongs to.
    /// The repository is looked up with Find(), and not with Open(): a page never creates a
    /// repository. The list is empty when the actors are not wired or the account holds none.
    ///
    /// The actor profiles are not wired yet (TOWER-M2-6D): the list is empty until then.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="userIds">The identities of the accounts the page is about.</param>
    private IReadOnlyList<UserActor> ActorsOf(FrontRoute route, IReadOnlyList<string> userIds)
    {
        if (_repositories.Find(route.Repository) is null) return Array.Empty<UserActor>();
        return Array.Empty<UserActor>();
    }

    /// <summary>
    /// The identities of the users a list holds.
    /// </summary>
    /// <param name="users">The summaries of the users.</param>
    private static IReadOnlyList<string> UserIdsOf(IReadOnlyList<UserSummary> users) =>
        users.Select(user => user.UserId).ToArray();

    /// <summary>
    /// Renders the page of the administration and answers it.
    ///
    /// The page carries the display options of the visitor in the same way as the other screens of
    /// the front (TOWER-M2-3B).
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    /// <param name="users">The users of the tower the list shows.</param>
    /// <param name="actors">The actors of the users the section shows.</param>
    /// <param name="error">The error of a failed registration, when the form is answered again.</param>
    private TowerResponse RenderAdminPage(FrontRoute route, FrontRequest request,
        IReadOnlyList<UserSummary> users, IReadOnlyList<UserActor> actors, string? error)
    {
        var resolution = ResolveOptions(request);
        var context = new FrontRenderContext(
            resolution.Options,
            resolution.Consent,
            request.Path,
            false);

        var html = _adminPage!.Render(route.Repository, users, actors, error, context);

        return WithCookies(new TowerResponse(200,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["html"] = html
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType,
                ["X-Tower-Front-Renderer"] = AdminPageRenderer.Name,
                ["X-Tower-Front-Theme"] = resolution.Options.Theme,
                ["X-Tower-Front-Font-Step"] = resolution.Options.FontStep.ToString(),
                ["X-Tower-Front-Refresh"] = resolution.Options.Refresh
            }),
            resolution.Cookies);
    }

    /// <summary>
    /// Renders the page of a user and answers it.
    ///
    /// The page carries the display options of the visitor in the same way as the other screens
    /// of the front (TOWER-M2-3A).
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    /// <param name="user">The summary of the account the page shows.</param>
    /// <param name="actors">The actors of the account the section shows.</param>
    private TowerResponse RenderUserPage(FrontRoute route, FrontRequest request, UserSummary user,
        IReadOnlyList<UserActor> actors)
    {
        var resolution = ResolveOptions(request);
        var context = new FrontRenderContext(
            resolution.Options,
            resolution.Consent,
            request.Path,
            false);

        var html = _userPages!.Render(route.Repository, user, actors, context);

        return WithCookies(new TowerResponse(200,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["html"] = html
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType,
                ["X-Tower-Front-Renderer"] = UserPageRenderer.Name,
                ["X-Tower-Front-Theme"] = resolution.Options.Theme,
                ["X-Tower-Front-Font-Step"] = resolution.Options.FontStep.ToString(),
                ["X-Tower-Front-Refresh"] = resolution.Options.Refresh
            }),
            resolution.Cookies);
    }

    /// <summary>
    /// Answers the request of the logo of the tower.
    ///
    /// The logo is a static asset of the tower. It is answered with its own media type and with a
    /// long cache lifetime, because the artwork hardly ever changes.
    /// </summary>
    /// <param name="request">The request.</param>
    private TowerResponse HandleLogo(FrontRequest request)
    {
        if (request.Method != "GET")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The logo is a GET request.");
        }

        var bytes = LogoBytes();
        if (bytes is null)
        {
            return TowerResponse.Error(404, "not_found", "The tower holds no logo.");
        }

        return TowerResponse.Binary(200, bytes, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Type"] = FrontLogo.ContentType,
            ["Content-Length"] = bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Cache-Control"] = "public, max-age=" + FrontLogo.MaxAge + ", immutable"
        });
    }

    /// <summary>
    /// The bytes of the logo of the tower.
    ///
    /// The artwork is an asset of the tower, and it is read out of the assets directory next to
    /// the source of the tower.
    /// </summary>
    private static byte[]? LogoBytes()
    {
        foreach (var candidate in LogoPaths())
        {
            if (File.Exists(candidate)) return File.ReadAllBytes(candidate);
        }
        return null;
    }

    /// <summary>
    /// The places the artwork of the logo may live in.
    ///
    /// The artwork is next to the source of the tower, and it travels with the host when the
    /// tower is built.
    /// </summary>
    private static IEnumerable<string> LogoPaths()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "assets", "meowverse-logo.png");
        yield return Path.Combine(AppContext.BaseDirectory, "meowverse-logo.png");
        var root = Directory.GetCurrentDirectory();
        var directory = new DirectoryInfo(root);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Tower", "assets",
                "meowverse-logo.png");
            if (File.Exists(candidate)) yield return candidate;
            directory = directory.Parent;
        }
    }

    /// <summary>
    /// Answers the upload of the icon of the own account (TOWER-M2 design 5.7).
    ///
    /// The upload of the front plane calls the same application entrance as the upload of the API
    /// plane, so that the rules of the icon live in one place (design 5.7).
    ///
    /// The upload itself is not wired yet (TOWER-M2-6D): the answer is the one the tower gives
    /// for an operation it does not know.
    /// </summary>
    /// <param name="request">The request.</param>
    private TowerResponse HandleOwnIconUpload(FrontRequest request)
    {
        return TowerResponse.Error(404, "not_found", "The operation is not known.");
    }

    /// <summary>
    /// Answers the request of an icon of the front (TOWER-M2 design 5.4).
    ///
    /// The icon is answered without an authentication: an icon is a face, and not a secret. The
    /// identification of the icon is checked before the file is opened, so that a path is never
    /// guessed from an arbitrary text, and an icon the tower does not hold is a 404.
    ///
    /// The icons themselves are not stored yet (TOWER-M2-6D): the answer is the one the tower
    /// gives for an icon it does not hold.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="iconId">The identification of the icon.</param>
    private TowerResponse HandleIcon(FrontRequest request, string iconId)
    {
        if (request.Method != "GET")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The icon is a GET request.");
        }
        return TowerResponse.Error(404, "not_found", "The tower holds no such icon.");
    }

    /// <summary>
    /// The sign in of a human front user (spec 5.5).
    ///
    /// The answer is the token of the session. The front keeps it and presents it in the
    /// authorization header afterwards.
    ///
    /// The sign in belongs to the provider, so the controller asks the provider. A provider that
    /// delegates to an identity provider of a company answers with a redirect instead, and the
    /// front follows it.
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="body">The raw body of the request.</param>
    private TowerResponse HandleSignIn(string method, string body)
    {
        if (method != "POST")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The sign in is a POST request.");
        }

        var decoded = JsonBody(body);
        var userName = Text(decoded, "user_name") ?? string.Empty;
        var password = Text(decoded, "password") ?? string.Empty;

        var outcome = _authentication.SignIn(userName, password);
        if (outcome is null)
        {
            return TowerResponse.Error(401, "unauthorized", "The user name or the password is wrong.");
        }
        if (outcome.HasRedirect())
        {
            return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["redirect_to"] = outcome.RedirectTo,
                ["provider"] = _authentication.ProviderName()
            });
        }
        if (!outcome.HasSession())
        {
            return TowerResponse.Error(501, "not_implemented",
                "The authentication provider in charge does not open a session here.");
        }
        return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["token"] = outcome.Token,
            ["provider"] = _authentication.ProviderName()
        });
    }

    /// <summary>
    /// The page of the sign in of a human front user, and the sign in itself.
    ///
    /// A GET answers the page with the form. A POST answers the sign in: the credential check
    /// belongs to the authentication service of the front, so the controller only asks it.
    ///
    /// On success the answer is a redirect to the top of the repository, and the token of the
    /// session travels in the cookie of the session. On failure the page is answered again, with
    /// a generic error and without a cookie.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    private TowerResponse HandleLogin(FrontRoute route, FrontRequest request)
    {
        if (request.Method == "GET")
        {
            return LoginPageResponse(route.Repository, 200, false, request);
        }
        if (request.Method != "POST")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The sign in is a POST request.");
        }

        var fields = request.FormBody() ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var userName = fields.TryGetValue("user_name", out var declaredName) ? declaredName : string.Empty;
        var password = fields.TryGetValue("password", out var declaredPassword) ? declaredPassword : string.Empty;

        var outcome = _authentication.SignIn(userName, password);
        if (outcome is null || !outcome.HasSession() || outcome.Token is null)
        {
            // The message is the same for a missing user name and for a wrong password, so that
            // the page does not tell which of the two was wrong.
            return LoginPageResponse(route.Repository, 401, true, request);
        }
        if (outcome.HasRedirect())
        {
            // A provider that delegates to an identity provider of a company sends the browser
            // there, and the session comes back as a cookie of that provider.
            return TowerResponse.Redirect(outcome.RedirectTo ?? string.Empty,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Content-Type"] = HtmlContentType
                });
        }

        return TowerResponse.Redirect("/" + route.RepositoryFullName(),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType
            },
            new[] { FrontSessionCookie.Open(outcome.Token, request.Secure) });
    }

    /// <summary>
    /// The closing of the session of a human front user.
    ///
    /// The cookie of the session is expired, and the browser is sent back to the top of the
    /// repository. The token of the session itself belongs to the authentication provider, and
    /// the provider of this tower cannot revoke it: the store of the local accounts holds the
    /// sessions until they expire.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="request">The request.</param>
    private TowerResponse HandleLogout(FrontRoute route, FrontRequest request)
    {
        if (request.Method != "GET")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The sign out is a GET request.");
        }
        return TowerResponse.Redirect("/" + route.RepositoryFullName(),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType
            },
            new[] { FrontSessionCookie.Clear(request.Secure) });
    }

    /// <summary>
    /// The answer of the page of the sign in.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="status">The status of the answer.</param>
    /// <param name="failed">Whether the last attempt failed.</param>
    /// <param name="request">The request, when the answer carries the options.</param>
    private TowerResponse LoginPageResponse(string repository, int status, bool failed,
        FrontRequest? request = null)
    {
        var resolution = request is null
            ? new FrontResolution(FrontOptions.Defaults(), FrontOptionsCookie.ConsentUnknown,
                Array.Empty<string>())
            : ResolveOptions(request);

        // The page of the sign in is the page of an anonymous visitor, but a visitor who is
        // already signed in may reach it anyway. The header of the page is drawn from the
        // credential of the request, so that the header never shows a stale state.
        var user = request is null ? null : _authentication.Authenticate(CredentialOf(request));

        var context = new FrontRenderContext(
            resolution.Options,
            resolution.Consent,
            request is null ? "/" + repository + FrontRoute.RepositorySuffix + "/" + LoginSegment : request.Path,
            false,
            user is null ? null : FrontViewer.Of(user));

        return WithCookies(new TowerResponse(status,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["html"] = _loginPage?.Render(repository, failed, context) ?? string.Empty
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType,
                ["X-Tower-Front-Renderer"] = LoginPageRenderer.Name,
                ["X-Tower-Front-Theme"] = resolution.Options.Theme,
                ["X-Tower-Front-Font-Step"] = resolution.Options.FontStep.ToString(),
                ["X-Tower-Front-Refresh"] = resolution.Options.Refresh
            }),
            resolution.Cookies);
    }

    /// <summary>
    /// Resolves the display options of a request.
    /// </summary>
    /// <param name="request">The request.</param>
    private FrontResolution ResolveOptions(FrontRequest request)
    {
        if (_options is null)
        {
            return new FrontResolution(
                FrontOptions.Defaults(),
                FrontOptionsCookie.ConsentUnknown,
                Array.Empty<string>());
        }
        return _options.Resolve(request);
    }

    /// <summary>
    /// The credential of the request.
    ///
    /// The credential travels in the query of the request, because the front of this ticket is a
    /// read only view and the answer is a document: a browser cannot send a header of its own.
    /// The form the credential takes belongs to the authentication provider, not to the tower.
    ///
    /// The browser of a human presents its credential in the cookie of the session. The cookie is
    /// read only when no authorization header is present, so that the header keeps its precedence:
    /// an API client that presents a header is never overruled by a cookie of the browser.
    /// </summary>
    /// <param name="request">The request.</param>
    private static string? CredentialOf(FrontRequest request)
    {
        if (request.Query.TryGetValue(CredentialParameter, out var declared)
            && !string.IsNullOrEmpty(declared))
        {
            return declared;
        }
        var bearer = request.Bearer;
        if (!string.IsNullOrEmpty(bearer)) return bearer;
        var cookie = request.Cookie(FrontSessionCookie.Name);
        if (!string.IsNullOrEmpty(cookie)) return cookie;
        return null;
    }

    /// <summary>
    /// Whether the request asks for the JSON answer.
    /// </summary>
    /// <param name="query">The query parameters of the request.</param>
    private static bool WantsJson(IReadOnlyDictionary<string, string> query)
    {
        if (!query.TryGetValue(FormatParameter, out var format)) return false;
        return string.Equals(format, "json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The title of the document.
    /// </summary>
    /// <param name="projection">The wire form of the projection.</param>
    private static string TitleOf(IReadOnlyDictionary<string, object?> projection)
    {
        var repository = projection.TryGetValue("repository", out var declared) ? declared as string ?? "" : "";
        var path = projection.TryGetValue("target", out var target)
            && target is IReadOnlyDictionary<string, object?> map
            && map.TryGetValue("path", out var declaredPath)
                ? declaredPath as string ?? ""
                : "";
        if (path.Length == 0) return repository + ".mewmew";
        return repository + ".mewmew / " + path;
    }

    /// <summary>
    /// Adds the cookies of the answer to the response.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <param name="cookies">The values of the Set-Cookie headers of the answer.</param>
    private static TowerResponse WithCookies(TowerResponse response, IReadOnlyList<string> cookies) =>
        cookies.Count == 0 ? response : response.WithCookies(cookies);

    /// <summary>
    /// The members of a form body, in the shape the service of the users expects.
    ///
    /// The service reads the members as texts, and a form carries texts. A member that is not
    /// there is absent, and the service decides what an absent member means.
    /// </summary>
    /// <param name="fields">The fields of the form.</param>
    private static Dictionary<string, JsonElement> MembersOf(IReadOnlyDictionary<string, string> fields)
    {
        var members = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(field.Value));
            members[field.Key] = document.RootElement.Clone();
        }
        return members;
    }

    /// <summary>
    /// The decoded JSON body. A body that is empty or is not a JSON object decodes into the
    /// undefined value, which carries no member.
    /// </summary>
    /// <param name="body">The raw body of the request.</param>
    private static JsonElement JsonBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return default;
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return default;
        }
    }

    /// <summary>
    /// Reads a text member of the request body.
    /// </summary>
    /// <param name="body">The decoded body.</param>
    /// <param name="name">The name of the member.</param>
    private static string? Text(JsonElement body, string name)
    {
        if (body.ValueKind != JsonValueKind.Object) return null;
        if (!body.TryGetProperty(name, out var declared)) return null;
        return declared.ValueKind == JsonValueKind.String ? declared.GetString() : null;
    }
}
