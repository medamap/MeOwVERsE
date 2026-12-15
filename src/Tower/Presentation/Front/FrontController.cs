using System.Text.Json;
using MeOwVERsE.Tower.Application.Front;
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

    /// <summary>
    /// Creates the controller.
    /// </summary>
    /// <param name="repositories">The registry of the repositories.</param>
    /// <param name="projection">The service that builds the projection.</param>
    /// <param name="authentication">The service that resolves the human user.</param>
    /// <param name="renderer">The renderer of the front.</param>
    public FrontController(IRepositoryRegistry repositories, ProjectionService projection,
        FrontAuthenticationService authentication, IFrontRenderer renderer)
    {
        _repositories = repositories;
        _projection = projection;
        _authentication = authentication;
        _renderer = renderer;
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
