namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// One node of the domain tree as the front shows it (spec 9.2, domain design 3.4).
/// A node that was delegated to another repository keeps a mount reference in the tree of the
/// repository it was delegated from. The front shows that reference and nothing else: following
/// the mount into an integrated view is the work of TOWER-M2, which is out of the scope of this
/// ticket (the scope item 4 of the instruction).
/// </summary>
public sealed class ProjectionNode
{
    /// <summary>
    /// Creates the display form of a node.
    /// </summary>
    /// <param name="domainId">The identity of the domain.</param>
    /// <param name="slug">The slug of the domain.</param>
    /// <param name="displayName">The name the front shows for the domain.</param>
    /// <param name="parentDomainId">The identity of the parent domain.</param>
    /// <param name="path">The slug path of the domain, from the root down.</param>
    /// <param name="state">The state of the domain: active, frozen or mounted.</param>
    /// <param name="mountRepository">The repository the domain was delegated to, when it was
    /// delegated.</param>
    /// <param name="visible">Whether the front may show the domain in the unauthenticated view.</param>
    public ProjectionNode(string domainId, string slug, string displayName, string? parentDomainId,
        string path, string state, string? mountRepository = null, bool visible = false)
    {
        DomainId = domainId;
        Slug = slug;
        DisplayName = displayName;
        ParentDomainId = parentDomainId;
        Path = path;
        State = state;
        MountRepository = mountRepository;
        Visible = visible;
    }

    /// <summary>The identity of the domain.</summary>
    public string DomainId { get; }

    /// <summary>The slug of the domain.</summary>
    public string Slug { get; }

    /// <summary>The name the front shows for the domain.</summary>
    public string DisplayName { get; }

    /// <summary>The identity of the parent domain.</summary>
    public string? ParentDomainId { get; }

    /// <summary>The slug path of the domain, from the root down.</summary>
    public string Path { get; }

    /// <summary>The state of the domain: active, frozen or mounted.</summary>
    public string State { get; }

    /// <summary>The repository the domain was delegated to, when it was delegated.</summary>
    public string? MountRepository { get; }

    /// <summary>Whether the front may show the domain in the unauthenticated view.</summary>
    public bool Visible { get; }

    /// <summary>Whether the domain was delegated to another repository.</summary>
    public bool IsMounted() => MountRepository is not null;

    /// <summary>
    /// The wire form of the node.
    /// </summary>
    public Dictionary<string, object?> ToWire()
    {
        var wire = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["domain_id"] = DomainId,
            ["slug"] = Slug,
            ["display_name"] = DisplayName,
            ["path"] = Path,
            ["state"] = State
        };
        if (ParentDomainId is not null) wire["parent_domain_id"] = ParentDomainId;
        if (MountRepository is not null)
        {
            // The reference to the destination of the transfer, and nothing more: the front does
            // not follow the mount (the scope item 4 of the instruction).
            wire["mount_repository"] = MountRepository;
        }
        return wire;
    }
}
