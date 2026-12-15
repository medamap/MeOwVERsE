namespace MeOwVERsE.Tower.Presentation;

/// <summary>
/// The route of a request that addresses the front (spec 9.2, domain design 3.1).
/// The front of the tower and the API of the tower live under the same repository name:
/// - /{name}.mewmew is the top of the repository,
/// - /{name}.mewmew/api is the API entry,
/// - /{name}.mewmew/{domain} is a domain,
/// - /{name}.mewmew/{domain}/{milestone} is a milestone.
/// The route only reads the shape of the path. Which domain or milestone a segment names is
/// decided by the resolver, which walks the registered tree (domain design 3.2).
/// </summary>
public sealed class FrontRoute
{
    /// <summary>The suffix of the name of a repository.</summary>
    public const string RepositorySuffix = ".mewmew";

    /// <summary>
    /// Creates the route.
    /// </summary>
    /// <param name="repository">The name of the repository without the .mewmew suffix.</param>
    /// <param name="segments">The segments below the repository.</param>
    public FrontRoute(string repository, IReadOnlyList<string> segments)
    {
        Repository = repository;
        Segments = segments;
    }

    /// <summary>The name of the repository without the .mewmew suffix.</summary>
    public string Repository { get; }

    /// <summary>The segments below the repository.</summary>
    public IReadOnlyList<string> Segments { get; }

    /// <summary>
    /// Reads the route out of a path.
    /// </summary>
    /// <param name="path">The path of the request.</param>
    /// <returns>The route, or null when the path does not address a repository.</returns>
    public static FrontRoute? Parse(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;
        var repository = segments[0];
        if (!repository.EndsWith(RepositorySuffix, StringComparison.Ordinal)) return null;
        repository = repository[..^RepositorySuffix.Length];
        if (repository.Length == 0) return null;
        return new FrontRoute(repository, segments.Skip(1).ToArray());
    }

    /// <summary>The full name of the repository, with the .mewmew suffix.</summary>
    public string RepositoryFullName() => Repository + RepositorySuffix;
}
