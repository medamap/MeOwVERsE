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

    private readonly IRepositoryRegistry _repositories;
    private readonly ProjectionService _projection;
    private readonly FrontAuthenticationService _authentication;
    private readonly IFrontRenderer _renderer;
    private readonly BootstrapPageRenderer? _bootstrapPage;
    private readonly IBootstrapConfigProvider? _bootstrapConfig;
    private readonly BootstrapService? _bootstrap;

    /// <summary>
    /// Creates the controller.
    /// </summary>
    /// <param name="repositories">The registry of the repositories.</param>
    /// <param name="projection">The service that builds the projection.</param>
    /// <param name="authentication">The service that resolves the human user.</param>
    /// <param name="renderer">The renderer of the front.</param>
    /// <param name="bootstrapPage">The renderer of the screens of the initialization.</param>
    /// <param name="bootstrapConfig">The finder of the configuration file of the bootstrap.</param>
    /// <param name="bootstrap">The service of the bootstrap.</param>
    public FrontController(IRepositoryRegistry repositories, ProjectionService projection,
        FrontAuthenticationService authentication, IFrontRenderer renderer,
        BootstrapPageRenderer? bootstrapPage = null, IBootstrapConfigProvider? bootstrapConfig = null,
        BootstrapService? bootstrap = null)
    {
        _repositories = repositories;
        _projection = projection;
        _authentication = authentication;
        _renderer = renderer;
        _bootstrapPage = bootstrapPage;
        _bootstrapConfig = bootstrapConfig;
        _bootstrap = bootstrap;
    }

    /// <summary>
    /// Answers a request that addresses the front.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="query">The query parameters of the request.</param>
    /// <param name="bearer">The value of the authorization header, without the scheme.</param>
    /// <param name="body">The raw body of the request.</param>
    public TowerResponse Handle(FrontRoute route, string method, IReadOnlyDictionary<string, string> query,
        string? bearer, string body)
    {
        // The sign in is the one operation of the front. It opens a session of the human front
        // user, and it is the only place the password of a user is handled.
        if (route.Segments.Count == 1 && route.Segments[0] == SignInSegment)
        {
            return HandleSignIn(method, body);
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
            return HandleBootstrapScreen(route, method, query, bootstrapScreen);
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
        var user = _authentication.Authenticate(CredentialOf(query, bearer));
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

        return new TowerResponse(200,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["html"] = _renderer.Render(wire, TitleOf(wire))
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType,
                ["X-Tower-Front-View"] = headers["X-Tower-Front-View"],
                ["X-Tower-Front-Provider"] = headers["X-Tower-Front-Provider"],
                ["X-Tower-Front-Renderer"] = headers["X-Tower-Front-Renderer"]
            });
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
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="query">The query parameters of the request.</param>
    /// <param name="config">The configuration of the bootstrap.</param>
    private TowerResponse HandleBootstrapScreen(FrontRoute route, string method,
        IReadOnlyDictionary<string, string> query, BootstrapConfig config)
    {
        if (method != "GET")
        {
            return TowerResponse.Error(405, "method_not_allowed", "The front is a GET request.");
        }

        if (WantsJson(query))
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
            ? _bootstrapPage!.RenderGuidance(route.Repository)
            : _bootstrapPage!.RenderUninitialized(route.Repository, config);

        return new TowerResponse(200,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["html"] = html
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = HtmlContentType,
                ["X-Tower-Front-Renderer"] = BootstrapPageRenderer.Name
            });
    }

    /// <summary>
    /// The sign in of a human front user (spec 5.5).
    /// The answer is the token of the session. The front keeps it and presents it in the
    /// authorization header afterwards.
    /// The sign in belongs to the provider, so the controller asks the provider. A provider that
    /// delegates to an identity provider of a company answers with a redirect instead, and the
    /// front follows it.
    /// </summary>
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
    /// The credential of the request.
    /// The credential travels in the query of the request, because the front of this ticket is a
    /// read only view and the answer is a document: a browser cannot send a header of its own.
    /// The form the credential takes belongs to the authentication provider, not to the tower.
    /// </summary>
    private static string? CredentialOf(IReadOnlyDictionary<string, string> query, string? bearer)
    {
        if (query.TryGetValue(CredentialParameter, out var declared)
            && !string.IsNullOrEmpty(declared))
        {
            return declared;
        }
        return bearer;
    }

    /// <summary>
    /// Whether the request asks for the JSON answer.
    /// </summary>
    private static bool WantsJson(IReadOnlyDictionary<string, string> query)
    {
        if (!query.TryGetValue(FormatParameter, out var format)) return false;
        return string.Equals(format, "json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The title of the document.
    /// </summary>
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
    /// The decoded JSON body. A body that is empty or is not a JSON object decodes into the
    /// undefined value, which carries no member.
    /// </summary>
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
    private static string? Text(JsonElement body, string name)
    {
        if (body.ValueKind != JsonValueKind.Object) return null;
        if (!body.TryGetProperty(name, out var declared)) return null;
        return declared.ValueKind == JsonValueKind.String ? declared.GetString() : null;
    }
}
