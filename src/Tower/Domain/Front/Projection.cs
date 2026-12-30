namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The projection of one target of the front (spec 9.1).
/// The projection is the read model the front reads. It is built from the same reading face of
/// the tower as the full view, so that there is no path from the raw ledger to the unauthenticated
/// front (spec 9.1: the tower never opens a path from the raw entries to the unauthenticated side).
/// The projection holds three things: the nodes of the domain tree below the target, the
/// milestones below the target, and the items of the work. Which of them appear is decided by the
/// visibility rules: the unauthenticated projection holds only what the rules publish, and the
/// authenticated projection holds everything.
/// </summary>
public sealed class Projection
{
    /// <summary>
    /// Creates a projection.
    /// </summary>
    /// <param name="target">The target the projection was built for.</param>
    /// <param name="nodes">The nodes of the domain tree below the target.</param>
    /// <param name="milestones">The milestones below the target.</param>
    /// <param name="items">The items of the work below the target.</param>
    /// <param name="complete">Whether the projection is the full view. It is false for the
    /// unauthenticated projection, which is cut by the visibility rules.</param>
    public Projection(FrontTarget target, IReadOnlyList<ProjectionNode> nodes,
        IReadOnlyList<ProjectionMilestone> milestones, IReadOnlyList<ProjectionItem> items,
        bool complete = false)
    {
        Target = target;
        Nodes = nodes;
        Milestones = milestones;
        Items = items;
        Complete = complete;
    }

    /// <summary>The target the projection was built for.</summary>
    public FrontTarget Target { get; }

    /// <summary>The nodes of the domain tree below the target.</summary>
    public IReadOnlyList<ProjectionNode> Nodes { get; }

    /// <summary>The milestones below the target.</summary>
    public IReadOnlyList<ProjectionMilestone> Milestones { get; }

    /// <summary>The items of the work below the target.</summary>
    public IReadOnlyList<ProjectionItem> Items { get; }

    /// <summary>
    /// Whether the projection is the full view. It is false for the unauthenticated projection,
    /// which is cut by the visibility rules.
    /// </summary>
    public bool Complete { get; }

    /// <summary>
    /// The wire form of the projection.
    /// </summary>
    public Dictionary<string, object?> ToWire() => new(StringComparer.Ordinal)
    {
        ["repository"] = Target.Repository,
        ["target"] = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["kind"] = Target.Kind,
            ["path"] = Target.RelativePath(),
            ["domain_id"] = Target.DomainId,
            ["domain_path"] = Target.DomainPath,
            ["milestone"] = Target.MilestoneSlug
        },
        ["complete"] = Complete,
        ["domains"] = Nodes.Select(node => (object?)node.ToWire()).ToArray(),
        ["milestones"] = Milestones.Select(milestone => (object?)milestone.ToWire()).ToArray(),
        ["items"] = Items.Select(item => (object?)item.ToWire()).ToArray()
    };
}
