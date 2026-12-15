namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The target of a front request (spec 9.2, domain design 3).
/// The URL structure is the domain responsibility tree itself:
/// - /{name}.mewmew is the top of the repository,
/// - /{name}.mewmew/api is the API entry,
/// - /{name}.mewmew/{domain} is a domain,
/// - /{name}.mewmew/{domain}/{milestone} is a milestone of a domain.
/// The server walks the registered domain tree greedily and resolves the remaining last segment
/// as a milestone when it matches the milestone slug of the node it stands on. A milestone is only
/// ever the last segment: nothing hangs below a milestone (domain design 3.2).
/// The target is the answer of the resolution. It is a value: the resolution holds no rule of its
/// own, and the front of the tower reads the target to build its view.
/// </summary>
public sealed class FrontTarget
{
    /// <summary>The kind of a target that is the top of the repository.</summary>
    public const string KindRepository = "repository";

    /// <summary>The kind of a target that is a domain of the tree.</summary>
    public const string KindDomain = "domain";

    /// <summary>The kind of a target that is a milestone of a domain.</summary>
    public const string KindMilestone = "milestone";

    /// <summary>
    /// Creates a target.
    /// </summary>
    /// <param name="kind">The kind of the target: repository, domain or milestone.</param>
    /// <param name="repository">The name of the repository without the .mewmew suffix.</param>
    /// <param name="domainId">The identity of the domain the target is in, null for the repository
    /// itself.</param>
    /// <param name="domainSlug">The slug of the domain the target is in.</param>
    /// <param name="domainPath">The slug path of the domain, from the root down.</param>
    /// <param name="milestoneSlug">The slug of the milestone, null when the target is not a
    /// milestone.</param>
    /// <param name="segments">The segments the target was resolved from.</param>
    public FrontTarget(string kind, string repository, string? domainId = null, string? domainSlug = null,
        string? domainPath = null, string? milestoneSlug = null, IReadOnlyList<string>? segments = null)
    {
        Kind = kind;
        Repository = repository;
        DomainId = domainId;
        DomainSlug = domainSlug;
        DomainPath = domainPath;
        MilestoneSlug = milestoneSlug;
        Segments = segments ?? Array.Empty<string>();
    }

    /// <summary>The kind of the target: repository, domain or milestone.</summary>
    public string Kind { get; }

    /// <summary>The name of the repository without the .mewmew suffix.</summary>
    public string Repository { get; }

    /// <summary>The identity of the domain the target is in, null for the repository itself.</summary>
    public string? DomainId { get; }

    /// <summary>The slug of the domain the target is in.</summary>
    public string? DomainSlug { get; }

    /// <summary>The slug path of the domain, from the root down.</summary>
    public string? DomainPath { get; }

    /// <summary>The slug of the milestone, null when the target is not a milestone.</summary>
    public string? MilestoneSlug { get; }

    /// <summary>The segments the target was resolved from.</summary>
    public IReadOnlyList<string> Segments { get; }

    /// <summary>Whether the target is the top of the repository.</summary>
    public bool IsRepository() => Kind == KindRepository;

    /// <summary>Whether the target is a domain.</summary>
    public bool IsDomain() => Kind == KindDomain;

    /// <summary>Whether the target is a milestone.</summary>
    public bool IsMilestone() => Kind == KindMilestone;

    /// <summary>
    /// The path of the target, relative to the repository.
    /// The path is the slug path of the domain and, for a milestone, the slug of the milestone
    /// after it. The repository top has an empty path.
    /// </summary>
    public string RelativePath()
    {
        if (IsRepository()) return string.Empty;
        var path = DomainPath ?? string.Empty;
        if (IsMilestone() && MilestoneSlug is not null)
        {
            path = path.Length == 0 ? MilestoneSlug : path + "/" + MilestoneSlug;
        }
        return path;
    }
}
