namespace MeOwVERsE.Tower.Domain.Scope;

/// <summary>
/// The scope of a requester and the rules that decide whether an entry belongs to it.
/// The scope is the range of the domain responsibility tree that the repository and the node
/// connected to it may hold and read. Scope is not visibility: scope cuts the synchronization
/// (the confidentiality boundary), visibility cuts the public projection (spec 9.3).
/// The rules are the ones of the domain design 2.3 and 4.1:
/// - an entry that belongs to a domain inside the scope is delivered,
/// - the domain entries of the ancestors of a scoped domain are delivered so that the node can
///   rebuild the tree skeleton, but the content of an ancestor domain is not delivered,
/// - the child domains of a domain outside the scope are not delivered,
/// - an entry that belongs to no domain (the node registry and the other common elements) is
///   delivered to every scope of the repository.
/// </summary>
public sealed class Scope
{
    /// <summary>The scope of a requester that covers every domain of the repository.</summary>
    public const string Full = "full";

    /// <summary>
    /// Creates a scope.
    /// </summary>
    /// <param name="name">The name of the scope. It selects the actor token of the probe.</param>
    /// <param name="domainIds">The elements of the scope.</param>
    public Scope(string name, IReadOnlyList<string> domainIds)
    {
        Name = name;
        DomainIds = domainIds;
    }

    /// <summary>The name of the scope.</summary>
    public string Name { get; }

    /// <summary>The elements of the scope.</summary>
    public IReadOnlyList<string> DomainIds { get; }

    /// <summary>The scope that covers the whole repository.</summary>
    public static Scope FullScope() => new(Full, Array.Empty<string>());

    /// <summary>
    /// Whether the domain is inside the scope.
    /// The scope of a node is the set of the domains the node holds. A node holds the domain it
    /// is responsible for and no other (domain design 1.2), so the domain is inside the scope
    /// when the scope names it. The subtree expansion belongs to the repository descriptor's
    /// scope_domain_ids, not to the node scope.
    /// </summary>
    public bool Covers(DomainTree tree, string domainId)
    {
        if (DomainIds.Count == 0) return true;
        return DomainIds.Contains(domainId, StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether the domain entry is delivered to the requester.
    /// A domain entry is delivered when the domain is inside the scope, and also when the domain
    /// is an ancestor of a scoped domain: the node needs the skeleton of the tree to know where
    /// it stands (domain design 2.3, domain for the domain kind).
    /// </summary>
    public bool DeliversDomainEntry(DomainTree tree, string domainId)
    {
        if (Covers(tree, domainId)) return true;
        foreach (var scopeDomainId in DomainIds)
        {
            if (tree.IsAncestorOf(domainId, scopeDomainId)) return true;
        }
        return false;
    }
}
