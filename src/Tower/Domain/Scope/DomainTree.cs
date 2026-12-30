namespace MeOwVERsE.Tower.Domain.Scope;

/// <summary>
/// The domain tree of one repository, as the tower knows it.
/// The tree is the materialized form of the domain entries of the ledger. It answers the three
/// questions the protocol asks about a domain:
/// - which domain does an entry belong to (domain design 2.3),
/// - is the domain inside the scope of the requester (domain design 4.1),
/// - is this repository the authority for the domain (domain design 1.3).
/// The tree is immutable. A change of the tree is a new tree, built from the ledger again.
/// </summary>
public sealed class DomainTree
{
    private readonly Dictionary<string, DomainNode> _nodes = new(StringComparer.Ordinal);

    /// <summary>Creates a tree out of its nodes.</summary>
    public DomainTree(IEnumerable<DomainNode> nodes)
    {
        foreach (var node in nodes) _nodes[node.DomainId] = node;
    }

    /// <summary>The node with the given identity, or null when the tree does not hold it.</summary>
    public DomainNode? Find(string domainId) =>
        _nodes.TryGetValue(domainId, out var node) ? node : null;

    /// <summary>Whether the tree holds the given domain.</summary>
    public bool Holds(string domainId) => _nodes.ContainsKey(domainId);

    /// <summary>All the nodes of the tree.</summary>
    public IReadOnlyCollection<DomainNode> All() => _nodes.Values;

    /// <summary>The root node of the tree, or null when the tree is empty.</summary>
    public DomainNode? Root()
    {
        foreach (var node in _nodes.Values)
        {
            if (node.ParentDomainId is null) return node;
        }
        return null;
    }

    /// <summary>
    /// The ancestors of a domain, from the closest parent to the root.
    /// </summary>
    public IReadOnlyList<string> AncestorsOf(string domainId)
    {
        var ancestors = new List<string>();
        var current = Find(domainId);
        while (current is not null && current.ParentDomainId is not null)
        {
            ancestors.Add(current.ParentDomainId);
            current = Find(current.ParentDomainId);
        }
        return ancestors;
    }

    /// <summary>Whether the first domain is an ancestor of the second one.</summary>
    public bool IsAncestorOf(string candidate, string domainId) =>
        AncestorsOf(domainId).Contains(candidate, StringComparer.Ordinal);

    /// <summary>Whether the domain is inside the subtree rooted at the given node.</summary>
    public bool IsWithinSubtree(string domainId, string rootDomainId) =>
        domainId == rootDomainId || IsAncestorOf(rootDomainId, domainId);

    /// <summary>
    /// The domains a scope covers.
    /// A scope is a list of domain ids and each element covers the whole subtree below it
    /// (domain design 1.1). The root domain covers every domain of the tree.
    /// </summary>
    public IReadOnlySet<string> ExpandScope(IReadOnlyList<string> scopeDomainIds)
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scopeDomainId in scopeDomainIds)
        {
            foreach (var domainId in _nodes.Keys)
            {
                if (IsWithinSubtree(domainId, scopeDomainId)) covered.Add(domainId);
            }
            // A scope element that the tree does not hold covers nothing, but it still names a
            // domain, so the tower keeps it as a known member of the scope.
            if (!_nodes.ContainsKey(scopeDomainId)) covered.Add(scopeDomainId);
        }
        return covered;
    }
}
