namespace MeOwVERsE.Tower.Domain.Scope;

/// <summary>
/// A node of the domain tree.
/// The identity of a node is its domain id. The slug is a display form for humans and URLs and is
/// not an identity (domain design 1.1 and 2.1).
/// </summary>
public sealed class DomainNode
{
    public const string StateActive = "active";
    public const string StateFrozen = "frozen";
    public const string StateMounted = "mounted";

    /// <summary>
    /// Creates a node of the tree.
    /// </summary>
    /// <param name="domainId">The identity of the node.</param>
    /// <param name="parentDomainId">The identity of the parent node, null for the root.</param>
    /// <param name="slug">The slug of the node. The root node has an empty slug.</param>
    /// <param name="displayName">The display name of the node.</param>
    /// <param name="state">The state of the node.</param>
    /// <param name="authorityRepository">The repository that holds the authority of the node.</param>
    public DomainNode(string domainId, string? parentDomainId, string slug, string displayName,
        string state, string authorityRepository)
    {
        DomainId = domainId;
        ParentDomainId = parentDomainId;
        Slug = slug;
        DisplayName = displayName;
        State = state;
        AuthorityRepository = authorityRepository;
    }

    /// <summary>The identity of the node.</summary>
    public string DomainId { get; }

    /// <summary>The identity of the parent node, null for the root.</summary>
    public string? ParentDomainId { get; }

    /// <summary>The slug of the node.</summary>
    public string Slug { get; }

    /// <summary>The display name of the node.</summary>
    public string DisplayName { get; }

    /// <summary>The state of the node.</summary>
    public string State { get; }

    /// <summary>The repository that holds the authority of the node.</summary>
    public string AuthorityRepository { get; }

    /// <summary>Whether the node is frozen for a transfer.</summary>
    public bool IsFrozen() => State == StateFrozen;

    /// <summary>Whether the node was delegated to another repository.</summary>
    public bool IsMounted() => State == StateMounted;
}
