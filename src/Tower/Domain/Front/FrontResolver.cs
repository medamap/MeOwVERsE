using MeOwVERsE.Tower.Domain.Scope;

namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The resolution of a front path into a target (spec 9.2, domain design 3.2).
/// The algorithm is the one the domain design 3.2 spells out:
/// 1. the first segment names the repository. The rest is empty, so the target is the top of the
///    repository,
/// 2. the next segment is api, so the request addresses the API. The resolver does not answer the
///    API: it reports that the path leaves the front,
/// 3. otherwise the tree is walked. The current node starts at the root and the segments are read
///    one by one:
///    - a segment that matches the slug of a child domain of the current node descends into it,
///    - a segment that does not match, and that is the last one, and that matches the slug of a
///      milestone of the current node, resolves to that milestone,
///    - anything else is a path that addresses nothing.
/// A milestone is only ever the last segment. A path that continues below a milestone addresses
/// nothing, because nothing hangs below a milestone.
/// The resolution is unambiguous: the registration forbids a child domain slug and a milestone
/// slug of the same node from being the same string (domain design 3.3), so the greedy descent
/// has exactly one answer.
/// </summary>
public static class FrontResolver
{
    /// <summary>The segment that addresses the API instead of the front.</summary>
    public const string ApiSegment = "api";

    /// <summary>
    /// Resolves a path into a target.
    /// </summary>
    /// <param name="repository">The name of the repository without the .mewmew suffix.</param>
    /// <param name="segments">The segments below the repository.</param>
    /// <param name="tree">The domain tree of the repository.</param>
    /// <param name="milestoneSlugsOf">The milestone slugs of a domain, keyed by its identity.</param>
    /// <returns>The target, or null when the path addresses nothing.</returns>
    public static FrontTarget? Resolve(string repository, IReadOnlyList<string> segments, DomainTree tree,
        Func<string, IReadOnlySet<string>> milestoneSlugsOf)
    {
        if (segments.Count == 0) return new FrontTarget(FrontTarget.KindRepository, repository);

        if (segments[0] == ApiSegment)
        {
            // The API entry is not part of the front. The caller routes it to the protocol.
            return null;
        }

        var root = tree.Root();
        if (root is null) return null;

        var node = root;
        var path = new List<string>();

        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];

            var child = ChildWithSlug(tree, node.DomainId, segment);
            if (child is not null)
            {
                node = child;
                path.Add(segment);
                continue;
            }

            // A milestone resolves only as the last segment (domain design 3.2).
            var isLast = index == segments.Count - 1;
            if (isLast && milestoneSlugsOf(node.DomainId).Contains(segment))
            {
                return new FrontTarget(FrontTarget.KindMilestone, repository, node.DomainId, node.Slug,
                    string.Join('/', path), segment, segments);
            }

            return null;
        }

        return new FrontTarget(FrontTarget.KindDomain, repository, node.DomainId, node.Slug,
            string.Join('/', path), null, segments);
    }

    /// <summary>
    /// The child of the node that carries the given slug, or null when there is none.
    /// </summary>
    private static DomainNode? ChildWithSlug(DomainTree tree, string parentDomainId, string slug)
    {
        foreach (var node in tree.All())
        {
            if (node.ParentDomainId != parentDomainId) continue;
            if (node.Slug == slug) return node;
        }
        return null;
    }
}
