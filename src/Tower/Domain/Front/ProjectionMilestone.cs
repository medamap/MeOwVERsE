namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// One milestone of the domain tree as the front shows it (spec 9.2).
/// A milestone is the last segment of a path, so the front shows it as a node of its own below the
/// domain it belongs to.
/// </summary>
public sealed class ProjectionMilestone
{
    /// <summary>
    /// Creates the display form of a milestone.
    /// </summary>
    /// <param name="slug">The slug of the milestone.</param>
    /// <param name="displayName">The name the front shows for the milestone.</param>
    /// <param name="domainId">The identity of the domain the milestone belongs to.</param>
    /// <param name="path">The slug path of the milestone, from the root down.</param>
    /// <param name="title">The title of the milestone.</param>
    /// <param name="visible">Whether the front may show the milestone in the unauthenticated view.</param>
    public ProjectionMilestone(string slug, string displayName, string domainId, string path,
        string? title = null, bool visible = false)
    {
        Slug = slug;
        DisplayName = displayName;
        DomainId = domainId;
        Path = path;
        Title = title;
        Visible = visible;
    }

    /// <summary>The slug of the milestone.</summary>
    public string Slug { get; }

    /// <summary>The name the front shows for the milestone.</summary>
    public string DisplayName { get; }

    /// <summary>The identity of the domain the milestone belongs to.</summary>
    public string DomainId { get; }

    /// <summary>The slug path of the milestone, from the root down.</summary>
    public string Path { get; }

    /// <summary>The title of the milestone.</summary>
    public string? Title { get; }

    /// <summary>Whether the front may show the milestone in the unauthenticated view.</summary>
    public bool Visible { get; }

    /// <summary>
    /// The wire form of the milestone.
    /// </summary>
    public Dictionary<string, object?> ToWire()
    {
        var wire = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["slug"] = Slug,
            ["display_name"] = DisplayName,
            ["domain_id"] = DomainId,
            ["path"] = Path
        };
        if (Title is not null) wire["title"] = Title;
        return wire;
    }
}
