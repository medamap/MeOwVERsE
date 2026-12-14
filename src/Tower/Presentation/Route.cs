using System.Text.RegularExpressions;

namespace MeOwVERsE.Tower.Presentation;

/// <summary>
/// The route of a request (spec 3.1).
/// The path is built as {repository name} → api → version code → the operation. The version code
/// is in the path and in the response header. The header name is x-tower-protocol-version.
/// </summary>
public sealed partial class Route
{
    /// <summary>The header that carries the protocol version code.</summary>
    public const string VersionHeader = "x-tower-protocol-version";

    /// <summary>The suffix of the name of a repository.</summary>
    public const string RepositorySuffix = ".mewmew";

    /// <summary>
    /// Creates the route.
    /// </summary>
    /// <param name="repository">The name of the repository without the .mewmew suffix.</param>
    /// <param name="version">The version code of the protocol.</param>
    /// <param name="operation">The operation of the request: pull, push, queue, dequeue,
    /// lease-extend, visibility or expire-leases.</param>
    public Route(string repository, string version, string operation)
    {
        Repository = repository;
        Version = version;
        Operation = operation;
    }

    /// <summary>The name of the repository without the .mewmew suffix.</summary>
    public string Repository { get; }

    /// <summary>The version code of the protocol.</summary>
    public string Version { get; }

    /// <summary>The operation of the request.</summary>
    public string Operation { get; }

    [GeneratedRegex("^v[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionGrammar();

    /// <summary>
    /// Reads the route out of a path.
    /// </summary>
    /// <param name="path">The path of the request.</param>
    /// <returns>The route, or null when the path does not address the API.</returns>
    public static Route? Parse(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 4) return null;
        var repository = segments[0];
        if (!repository.EndsWith(RepositorySuffix, StringComparison.Ordinal)) return null;
        repository = repository[..^RepositorySuffix.Length];
        if (segments[1] != "api") return null;
        var version = segments[2];
        if (!VersionGrammar().IsMatch(version)) return null;
        var operation = string.Join('/', segments.Skip(3));
        return new Route(repository, version, operation);
    }

    /// <summary>The full name of the repository, with the .mewmew suffix.</summary>
    public string RepositoryFullName() => Repository + RepositorySuffix;
}
