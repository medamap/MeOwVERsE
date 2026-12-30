using System.Text.RegularExpressions;

namespace MeOwVERsE.Tower.Domain.Scope;

/// <summary>
/// The name rules of the domain tree (domain design 3.3).
/// The slug grammar is ^[a-z0-9][a-z0-9-]*$. The word api is reserved. Under one node a child
/// domain slug and a milestone slug may not be the same string. The display name is free and is
/// never an identity.
/// </summary>
public static partial class NameRules
{
    /// <summary>The slug that may not be used because it is the API entry of the URL structure.</summary>
    public const string ReservedSlug = "api";

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugGrammar();

    /// <summary>Whether the slug matches the grammar.</summary>
    public static bool IsValidSlug(string slug) => SlugGrammar().IsMatch(slug);

    /// <summary>Whether the slug is reserved and therefore may not be registered.</summary>
    public static bool IsReserved(string slug) => slug == ReservedSlug;

    /// <summary>
    /// Whether a slug collides with a name that is already used under the same node.
    /// The caller supplies the names that are already registered under the parent node. The caller
    /// decides what "under the same node" means for the kind, because a milestone belongs to a
    /// domain and a child domain belongs to its parent.
    /// </summary>
    public static bool Conflicts(IReadOnlySet<string> usedSlugs, string slug) => usedSlugs.Contains(slug);
}
