using System.Text.Json;
using MeOwVERsE.Tower.Domain.Auth;
using MeOwVERsE.Tower.Domain.Entries;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Scope;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Application.Dequeue;

/// <summary>
/// The dequeue of a work item (spec 3.5, domain design 4.3).
/// The tower selects the oldest unclaimed queue item that matches the scope of the requester and
/// the requested destination, attaches a lease to it and returns it. The selection and the claim
/// are atomic: two nodes that dequeue at the same time never receive the same item.
/// The lease lasts 15 minutes and the tower clock decides the expiry, so the clock skew between
/// the nodes has no effect. An expired lease returns to the queue automatically. The claim epoch
/// increases with every claim and fences the reports of the older claims.
/// </summary>
public sealed class DequeueService
{
    private readonly IClock _clock;

    /// <summary>Creates the service.</summary>
    public DequeueService(IClock clock)
    {
        _clock = clock;
    }

    /// <summary>
    /// Claims a work item for the caller.
    /// </summary>
    /// <param name="repository">The ledger of the repository.</param>
    /// <param name="caller">The authenticated caller.</param>
    /// <param name="targetRole">Restrict the candidates to the items of this role.</param>
    /// <param name="targetActorPool">Restrict the candidates to the items of this pool.</param>
    public DequeueResult Dequeue(ILedgerRepository repository, AuthenticatedCaller caller,
        string? targetRole, string? targetActorPool)
    {
        var now = _clock.Now();
        var tree = repository.DomainTree();
        var scope = caller.ScopeDomainIds.Count == 0
            ? Scope.FullScope()
            : new Scope(Scope.Full, caller.ScopeDomainIds);

        // The lease the actor holds is only a candidate for the answer when it is a lease the
        // request asks for. A dequeue that asks for a different destination must not hand back
        // the item of another destination: the destination is part of the request, so the answer
        // has to answer the request. The same holds for the scope: a lease of an item that lies
        // outside the scope of the requester is not an answer either.
        //
        // The actor may hold several leases, one per work item it works on. The answer is the
        // lease of the work item that carries the requested destination.
        foreach (var held in repository.ActiveLeasesOf(caller.ActorId, now))
        {
            var item = repository.FindById(held.QueueItemId);
            if (item is null) continue;
            if (!MatchesDestination(item, targetRole, targetActorPool)) continue;
            if (!IsInScope(repository, tree, scope, item)) continue;
            // A repeated dequeue by the actor that holds the lease returns the same item and the
            // same lease. The lease is not extended and the claim epoch does not advance.
            var claim = repository.ClaimOf(held.QueueItemId);
            return new DequeueResult(item, held, claim, repository.HeadWatermark());
        }

        // The selection and the claim happen in one transaction of the repository, so that there
        // is no window in which two towers read the same candidate and both claim it.
        var claimed = repository.ClaimOldestCandidate(
            (candidate, epoch) =>
            {
                var payload = Entry.ParseObject(JsonSerializer.Serialize(new
                {
                    claim_epoch = epoch,
                    queue_item_id = candidate.Id
                }));
                return new Entry(Timestamps.NewUuid(), EntryKind.Claim, candidate.TicketId,
                    caller.ActorId, Timestamps.Format(now), payload, CanonicalJson.Sha256(payload));
            },
            candidate => IsCandidate(repository, tree, scope, candidate, targetRole, targetActorPool));

        if (claimed is null)
        {
            // An empty queue is not an error.
            return new DequeueResult(null, null, null, repository.HeadWatermark());
        }

        return new DequeueResult(claimed.Candidate, claimed.Lease, claimed.Claim,
            repository.HeadWatermark());
    }

    /// <summary>
    /// Whether the queue item is a candidate for the request.
    /// A candidate is an unclaimed queue item whose domain is inside the scope of the requester,
    /// whose domain is not frozen, and whose destination matches the requested one.
    /// </summary>
    /// <param name="repository">The ledger of the repository.</param>
    /// <param name="tree">The domain tree.</param>
    /// <param name="scope">The scope of the requester.</param>
    /// <param name="item">The queue item.</param>
    /// <param name="targetRole">The requested destination role.</param>
    /// <param name="targetActorPool">The requested destination actor pool.</param>
    private static bool IsCandidate(ILedgerRepository repository, DomainTree tree, Scope scope,
        Entry item, string? targetRole, string? targetActorPool)
    {
        // The domain membership filters the candidates: an item whose domain is outside the
        // scope of the requester is never a candidate (domain design 4.3).
        if (!IsInScope(repository, tree, scope, item)) return false;

        // The destination filters the candidates as well: an item that is addressed to another
        // role or to another actor pool is not a candidate of this request (spec 3.4 and 3.5).
        return MatchesDestination(item, targetRole, targetActorPool);
    }

    /// <summary>
    /// Whether the domain of the queue item is inside the scope of the requester and the domain
    /// is not frozen.
    /// A queue item of a frozen domain is not a candidate (domain design 4.3).
    /// </summary>
    /// <param name="repository">The ledger of the repository.</param>
    /// <param name="tree">The domain tree.</param>
    /// <param name="scope">The scope of the requester.</param>
    /// <param name="item">The queue item.</param>
    private static bool IsInScope(ILedgerRepository repository, DomainTree tree, Scope scope, Entry item)
    {
        var domainId = repository.DomainOfEntry(item);
        if (domainId is null) return true;
        if (!scope.Covers(tree, domainId)) return false;
        var node = tree.Find(domainId);
        return node is null || !node.IsFrozen();
    }

    /// <summary>
    /// Whether the queue item carries the requested destination.
    /// The destination of a queue item is its address: a role or an actor pool (spec 3.4). The
    /// request may name one of them, and the item must carry the same one.
    /// </summary>
    /// <param name="item">The queue item.</param>
    /// <param name="targetRole">The requested destination role.</param>
    /// <param name="targetActorPool">The requested destination actor pool.</param>
    private static bool MatchesDestination(Entry item, string? targetRole, string? targetActorPool)
    {
        if (targetRole is not null) return PayloadText(item, "target_role") == targetRole;
        if (targetActorPool is not null) return PayloadText(item, "target_actor_pool") == targetActorPool;
        return true;
    }

    /// <summary>Reads a text member of the payload of an entry.</summary>
    private static string? PayloadText(Entry entry, string name)
    {
        if (entry.Payload.ValueKind != JsonValueKind.Object) return null;
        if (!entry.Payload.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
