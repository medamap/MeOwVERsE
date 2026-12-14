using MeOwVERsE.Tower.Domain.Auth;
using MeOwVERsE.Tower.Domain.Entries;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Scope;

namespace MeOwVERsE.Tower.Application.Pull;

/// <summary>The result of a pull: the delivered entries and the head watermark of the repository.</summary>
public sealed class PullResult
{
    /// <summary>
    /// Creates the result.
    /// </summary>
    /// <param name="entries">The entries the caller may see, ordered by watermark.</param>
    /// <param name="headWatermark">The current head watermark of the repository.</param>
    public PullResult(IReadOnlyList<Entry> entries, int headWatermark)
    {
        Entries = entries;
        HeadWatermark = headWatermark;
    }

    /// <summary>The entries the caller may see, ordered by watermark.</summary>
    public IReadOnlyList<Entry> Entries { get; }

    /// <summary>The current head watermark of the repository.</summary>
    public int HeadWatermark { get; }
}

/// <summary>
/// The pull of the ledger of a repository (spec 3.2, domain design 4.1).
/// The response carries the entries after the since watermark and the current head watermark of
/// the repository. The entries are restricted to the scope of the requester.
/// The scope filter is applied to the whole ledger, not to the answer of the tower only: a
/// scoped node never receives the entries of a domain outside its scope. The watermark of the
/// response is the head watermark of the repository, so the watermarks of the delivered entries
/// have gaps. The gap is expected and is not an error (domain design 4.1).
/// </summary>
public sealed class PullService
{
    /// <summary>
    /// Pulls the entries of the repository the caller may see.
    /// </summary>
    /// <param name="repository">The ledger of the repository.</param>
    /// <param name="caller">The authenticated caller.</param>
    /// <param name="since">The watermark the caller already holds.</param>
    public PullResult Pull(ILedgerRepository repository, AuthenticatedCaller caller, int since)
    {
        var tree = repository.DomainTree();
        var scope = ScopeOf(caller);

        var delivered = new List<Entry>();
        foreach (var entry in repository.EntriesAfter(since))
        {
            if (!Delivers(scope, tree, repository, entry)) continue;
            delivered.Add(entry);
        }

        return new PullResult(delivered, repository.HeadWatermark());
    }

    /// <summary>
    /// The scope of the requester.
    /// The scope of the node wins over the scope of the repository: a node may hold less than the
    /// repository covers (domain design 1.2). A node that has no scope of its own holds
    /// everything the repository covers.
    /// </summary>
    private static Scope ScopeOf(AuthenticatedCaller caller) =>
        caller.ScopeDomainIds.Count == 0
            ? Scope.FullScope()
            : new Scope(Scope.Full, caller.ScopeDomainIds);

    /// <summary>
    /// Whether the entry is delivered to the requester.
    /// The domain attribution of an entry follows the table of the domain design 2.3. The ledger
    /// knows it, because the tower records the attribution at the moment of the acceptance.
    /// </summary>
    private static bool Delivers(Scope scope, DomainTree tree, ILedgerRepository repository, Entry entry)
    {
        var domainId = repository.DomainOfEntry(entry);
        if (domainId is null)
        {
            // The entries that belong to no domain are the common elements of the repository.
            // They are delivered to every scope (domain design 2.3).
            return true;
        }

        if (entry.Kind == EntryKind.Domain)
        {
            // The domain entries of the ancestors are delivered so that the node can rebuild
            // the skeleton of the tree. The child domains of a domain outside the scope are
            // not delivered.
            return scope.DeliversDomainEntry(tree, domainId);
        }

        return scope.Covers(tree, domainId);
    }
}
