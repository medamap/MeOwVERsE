using MeOwVERsE.Tower.Domain.Entries;
using MeOwVERsE.Tower.Domain.Front;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Scope;
using MeOwVERsE.Tower.Domain.Visibility;

namespace MeOwVERsE.Tower.Application.Front;

/// <summary>
/// The building of the projection of a target (spec 9.1, spec 9.3, domain design 5).
/// The projection is a read only view cut out of the ledger. It is built on the same reading face
/// of the tower as the full view, so that there is no path from the raw entries to the
/// unauthenticated front (spec 9.1).
/// The unauthenticated projection is cut by the visibility rules:
/// - the default is private, so nothing is published until a rule says so,
/// - the rules are evaluated by specificity: an individual ticket beats a label, a label beats a
///   milestone, a milestone beats a domain, and the default of the repository beats nothing,
/// - on a conflict for the same target, private wins.
/// The authenticated projection holds everything. The difference between the two projections is
/// the visibility cut and nothing else: they are built by the same code, so a private item cannot
/// leak into the unauthenticated view by a mistake in one of the two paths.
/// </summary>
public sealed class ProjectionService
{
    /// <summary>
    /// Builds the projection of a target.
    /// </summary>
    /// <param name="repository">The repository the target is in.</param>
    /// <param name="target">The target the projection is built for.</param>
    /// <param name="complete">Whether the projection is the full view. It is false for the
    /// unauthenticated projection, which is cut by the visibility rules.</param>
    public Projection Project(ILedgerRepository repository, FrontTarget target, bool complete)
    {
        var tree = repository.DomainTree();
        var rules = repository.VisibilityRules();

        var nodes = Nodes(repository, tree, target, rules, complete);
        var milestones = Milestones(repository, tree, target, rules, complete);
        var items = Items(repository, tree, target, rules, complete);

        return new Projection(target, nodes, milestones, items, complete);
    }

    /// <summary>
    /// The nodes of the domain tree below the target.
    /// A node that was delegated to another repository keeps a mount reference. The front shows the
    /// reference and nothing else: following the mount into an integrated view is the work of
    /// TOWER-M2 (the scope item 4 of the instruction).
    /// </summary>
    private static IReadOnlyList<ProjectionNode> Nodes(ILedgerRepository repository, DomainTree tree,
        FrontTarget target, IReadOnlyList<VisibilityRule> rules, bool complete)
    {
        var nodes = new List<ProjectionNode>();
        foreach (var node in tree.All())
        {
            if (!IsBelowTarget(tree, node, target)) continue;
            var visible = complete || IsPublished(rules, tree, node.DomainId, null, null);
            if (!complete && !visible)
            {
                // A node that the rules do not publish is not part of the unauthenticated view.
                continue;
            }
            nodes.Add(new ProjectionNode(
                node.DomainId,
                node.Slug,
                node.DisplayName,
                node.ParentDomainId,
                PathOf(tree, node),
                node.State,
                MountRepositoryOf(node),
                visible));
        }
        return nodes;
    }

    /// <summary>
    /// The milestones below the target.
    /// </summary>
    private static IReadOnlyList<ProjectionMilestone> Milestones(ILedgerRepository repository,
        DomainTree tree, FrontTarget target, IReadOnlyList<VisibilityRule> rules, bool complete)
    {
        var milestones = new List<ProjectionMilestone>();
        foreach (var entry in repository.Milestones())
        {
            var domainId = entry.DeclaredDomainId();
            if (domainId is null) continue;
            var node = tree.Find(domainId);
            if (node is null || !IsBelowTarget(tree, node, target)) continue;
            var slug = entry.DeclaredSlug() ?? string.Empty;
            if (slug.Length == 0) continue;
            // The target may be a milestone: only that milestone itself is part of the view.
            if (target.IsMilestone()
                && (slug != target.MilestoneSlug || domainId != target.DomainId))
            {
                continue;
            }
            var visible = complete || IsPublished(rules, tree, domainId, null, slug);
            if (!complete && !visible) continue;
            milestones.Add(new ProjectionMilestone(
                slug,
                DisplayNameOf(entry, slug),
                domainId,
                PathOf(tree, node) + "/" + slug,
                TitleOf(entry),
                visible));
        }
        return milestones;
    }

    /// <summary>
    /// The items of the work below the target.
    /// Only the kinds the front shows are cut into items. The kinds that carry the process of the
    /// work are not shown, because they are the raw material of the audit trail and the front
    /// shows the state of the work, not the trail.
    /// </summary>
    private static IReadOnlyList<ProjectionItem> Items(ILedgerRepository repository, DomainTree tree,
        FrontTarget target, IReadOnlyList<VisibilityRule> rules, bool complete)
    {
        var items = new List<ProjectionItem>();
        foreach (var entry in repository.Tickets())
        {
            var domainId = entry.DeclaredDomainId()
                ?? (entry.TicketId is null ? null : repository.DomainOfTicket(entry.TicketId));
            var node = domainId is null ? null : tree.Find(domainId);
            if (node is not null && !IsBelowTarget(tree, node, target)) continue;

            var ticketId = entry.TicketId;
            var milestoneSlug = ticketId is null ? null : repository.MilestoneOfTicket(ticketId);
            var labels = ticketId is null ? Array.Empty<string>() : repository.LabelsOfTicket(ticketId);
            var state = ticketId is null ? string.Empty : repository.StateOfTicket(ticketId);

            if (!complete && !IsPublished(rules, tree, domainId, labels, milestoneSlug, ticketId))
            {
                continue;
            }
            // The target may be a milestone: only the tickets of that milestone are part of it.
            if (target.IsMilestone() && milestoneSlug != target.MilestoneSlug) continue;

            items.Add(new ProjectionItem(
                entry.Id,
                entry.Kind,
                TitleOf(entry),
                ticketId,
                domainId,
                node is null ? null : PathOf(tree, node),
                milestoneSlug,
                entry.CreatedAt,
                entry.Watermark ?? 0,
                state,
                labels));
        }
        return items;
    }

    /// <summary>
    /// Whether the node is at or below the target.
    /// The repository top holds every node. A domain holds itself and its subtree. A milestone
    /// holds the node of its domain, and the items of the milestone are cut by the item loop.
    /// </summary>
    private static bool IsBelowTarget(DomainTree tree, DomainNode node, FrontTarget target)
    {
        if (target.IsRepository()) return true;
        if (target.DomainId is null) return false;
        if (node.DomainId == target.DomainId) return true;
        return tree.IsAncestorOf(target.DomainId, node.DomainId);
    }

    /// <summary>
    /// Whether the subject is published by the rules.
    /// The evaluation order is by specificity, and the first level that matches wins. On a
    /// conflict inside the winning level, private wins (spec 9.3).
    /// </summary>
    /// <param name="rules">The visibility rules.</param>
    /// <param name="tree">The domain tree.</param>
    /// <param name="domainId">The domain of the subject.</param>
    /// <param name="labels">The labels of the subject.</param>
    /// <param name="milestone">The milestone of the subject.</param>
    /// <param name="ticketId">The ticket of the subject.</param>
    private static bool IsPublished(IReadOnlyList<VisibilityRule> rules, DomainTree tree,
        string? domainId, IReadOnlyList<string>? labels = null, string? milestone = null,
        string? ticketId = null)
    {
        // The subject of the evaluation is the ticket when the item belongs to one, and the
        // domain otherwise. The context carries the domain, the label and the milestone of the
        // item, so that the evaluator can walk the specificity ladder (spec 9.3).
        var evaluator = new VisibilityEvaluator(
            ticketId is null ? VisibilitySubject.TypeDomain : VisibilitySubject.TypeTicket,
            ticketId ?? domainId ?? string.Empty,
            domainId,
            labels is null || labels.Count == 0 ? null : labels[0],
            milestone);
        var outcome = evaluator.Evaluate(rules, tree);
        return outcome.Visible;
    }

    /// <summary>
    /// The slug path of a node, from the root down.
    /// </summary>
    private static string PathOf(DomainTree tree, DomainNode node)
    {
        var segments = new List<string>();
        var current = node;
        while (current is not null && current.Slug.Length > 0)
        {
            segments.Insert(0, current.Slug);
            current = current.ParentDomainId is null ? null : tree.Find(current.ParentDomainId);
        }
        return string.Join('/', segments);
    }

    /// <summary>
    /// The repository a domain was delegated to, or null when it was not delegated.
    /// </summary>
    private static string? MountRepositoryOf(DomainNode node)
    {
        if (!node.IsMounted()) return null;
        // The authority of a delegated domain is the repository that holds it now. The reference
        // to the destination of the transfer is the authority, because the authority moves
        // together with the delegation (domain design 5 and 7.1).
        return node.AuthorityRepository;
    }

    /// <summary>
    /// The name the front shows for an entry.
    /// </summary>
    private static string DisplayNameOf(Entry entry, string fallback)
    {
        var value = TextOf(entry, "display_name");
        return value is not null && value.Length > 0 ? value : fallback;
    }

    /// <summary>
    /// The title of an entry, or an empty string when it carries none.
    /// </summary>
    private static string TitleOf(Entry entry) => TextOf(entry, "title") ?? string.Empty;

    /// <summary>Reads a text member of the payload of an entry.</summary>
    private static string? TextOf(Entry entry, string name)
    {
        if (entry.Payload.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
        if (!entry.Payload.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : null;
    }
}
