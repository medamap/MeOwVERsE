using MeOwVERsE.Tower.Presentation;
using MeOwVERsE.Tower.Presentation.Front;

namespace MeOwVERsE.Tower.Bootstrap;

/// <summary>
/// The entry point of the tower.
/// The kernel answers the two kinds of paths the tower has (spec 9.2):
/// - the paths under /{name}.mewmew/api belong to the protocol and go to the tower controller,
/// - every other path under /{name}.mewmew belongs to the front and goes to the front controller.
/// The answer of the front may be a document of HTML or a JSON document, so the content type of
/// the answer is not fixed here: the controller that answered says which it is.
/// The kernel holds no rule of the tower: it only decides which controller answers.
/// </summary>
public sealed class TowerKernel
{
    /// <summary>
    /// Creates the kernel.
    /// </summary>
    /// <param name="api">The controller of the protocol.</param>
    /// <param name="front">The controller of the front.</param>
    public TowerKernel(TowerController api, FrontController front)
    {
        Api = api;
        Front = front;
    }

    /// <summary>The controller of the protocol.</summary>
    public TowerController Api { get; }

    /// <summary>The controller of the front.</summary>
    public FrontController Front { get; }

    /// <summary>
    /// Answers a request.
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="path">The path of the request.</param>
    /// <param name="query">The query parameters of the request.</param>
    /// <param name="bearer">The value of the authorization header, without the scheme.</param>
    /// <param name="body">The raw body of the request.</param>
    public TowerResponse Handle(string method, string path, IReadOnlyDictionary<string, string> query,
        string? bearer, string body)
    {
        // The API entry of a repository belongs to the protocol. Every other path of the same
        // repository belongs to the front.
        if (AddressesApi(path)) return Api.Handle(method, path, query, bearer, body);

        var frontRoute = FrontRoute.Parse(path);
        if (frontRoute is null) return Api.Handle(method, path, query, bearer, body);
        return Front.Handle(frontRoute, method, query, bearer, body);
    }

    /// <summary>
    /// Whether the path addresses the API of a repository.
    /// </summary>
    /// <param name="path">The path of the request.</param>
    public static bool AddressesApi(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return false;
        if (!segments[0].EndsWith(FrontRoute.RepositorySuffix, StringComparison.Ordinal)) return false;
        return segments.Length > 1 && segments[1] == "api";
    }
}
