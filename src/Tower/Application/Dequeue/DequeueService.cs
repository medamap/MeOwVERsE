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

        var lease = repository.FindActiveLease(caller.ActorId, now);
        if (lease is not null)
        {
            // A repeated dequeue by the actor that holds the lease returns the same item and the
            // same lease. The lease is not extended and the claim epoch does not advance.
            var item = repository.FindById(lease.QueueItemId);
            if (item is not null)
            {
                var claim = repository.ClaimOf(lease.QueueItemId);
                return new DequeueResult(item, lease, claim, repository.HeadWatermark());
            }
        }

        var candidate = SelectCandidate(repository, tree, scope, targetRole, targetActorPool);
        if (candidate is null)
        {
            // An empty queue is not an error.
            return new DequeueResult(null, null, null, repository.HeadWatermark());
        }

        var epoch = repository.NextClaimEpoch();
        var payload = Entry.ParseObject(JsonSerializer.Serialize(new
        {
            claim_epoch = epoch,
            queue_item_id = candidate.Id
        }));
        var claimEntry = new Entry(Timestamps.NewUuid(), EntryKind.Claim, candidate.TicketId,
            caller.ActorId, Timestamps.Format(now), payload, CanonicalJson.Sha256(payload));
        var accepted = repository.Append(claimEntry);

        // The claim epoch of the ticket moves with the claim, so that a report that carries an
        // older epoch is fenced out (spec 3.5).
        if (candidate.TicketId is not null)
        {
            repository.RecordClaimEpochOfTicket(candidate.TicketId, epoch);
        }

        var granted = new Lease(candidate.Id, caller.ActorId, epoch,
            now.AddSeconds(Lease.DurationSeconds));
        repository.GrantLease(granted);
        repository.AttachClaim(candidate.Id, accepted.Id);

        return new DequeueResult(candidate, granted, accepted, repository.HeadWatermark());
    }

    /// <summary>
    /// Selects the oldest unclaimed queue item that matches the request.
    /// </summary>
    private Entry? SelectCandidate(ILedgerRepository repository, DomainTree tree, Scope scope,
        string? targetRole, string? targetActorPool)
    {
        foreach (var item in repository.QueueItems())
        {
            if (repository.HasActiveLease(item.Id, _clock.Now())) continue;
            var domainId = repository.DomainOfEntry(item);
            if (domainId is not null)
            {
                if (!scope.Covers(tree, domainId)) continue;
                var node = tree.Find(domainId);
                if (node is not null && node.IsFrozen())
                {
                    // A queue item of a frozen domain is not a candidate (domain design 4.3).
                    continue;
                }
            }
            if (targetRole is not null && PayloadText(item, "target_role") != targetRole) continue;
            if (targetActorPool is not null && PayloadText(item, "target_actor_pool") != targetActorPool) continue;
            return item;
        }
        return null;
    }

    /// <summary>Reads a text member of the payload of an entry.</summary>
    private static string? PayloadText(Entry entry, string name)
    {
        if (entry.Payload.ValueKind != JsonValueKind.Object) return null;
        if (!entry.Payload.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
