using System.Text.Json;
using System.Text.Json.Nodes;
using MeOwVERsE.Tower.Application.Push;
using MeOwVERsE.Tower.Domain.Auth;
using MeOwVERsE.Tower.Domain.Entries;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Scope;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Application.Queue;

/// <summary>
/// The queue of the work items (spec 3.4).
/// The queue has no storage of its own. Queueing a work item is the push of a queue-item entry,
/// and the endpoint is a convenience form of the same operation: it produces the same entry, the
/// same watermark and the same per entry result (the fixture queue.golden.json, semantics).
/// </summary>
public sealed class QueueService
{
    private readonly IClock _clock;

    /// <summary>Creates the service.</summary>
    public QueueService(IClock clock)
    {
        _clock = clock;
    }

    /// <summary>
    /// Queues a work item.
    /// </summary>
    /// <param name="repository">The ledger of the repository.</param>
    /// <param name="caller">The authenticated caller.</param>
    /// <param name="entryId">The client supplied id of the queue item. Supplying it makes the
    /// request idempotent.</param>
    /// <param name="ticketId">The ticket the work item belongs to.</param>
    /// <param name="targetRole">The destination role.</param>
    /// <param name="targetActorPool">The destination actor pool.</param>
    /// <param name="body">The work description.</param>
    /// <exception cref="InvalidQueueRequestException">When the destination is missing or ambiguous.</exception>
    public QueueResult Queue(ILedgerRepository repository, AuthenticatedCaller caller, string? entryId,
        string? ticketId, string? targetRole, string? targetActorPool, string? body)
    {
        if ((targetRole is null) == (targetActorPool is null))
        {
            throw new InvalidQueueRequestException(
                "Exactly one of target_role or target_actor_pool is required.");
        }

        var id = entryId ?? NewEntryId();
        var payload = new JsonObject();
        if (targetRole is not null) payload["target_role"] = targetRole;
        else payload["target_actor_pool"] = targetActorPool;
        if (!string.IsNullOrEmpty(body)) payload["body"] = body;

        var payloadElement = Entry.ParseObject(payload.ToJsonString());
        var entry = new Entry(id, EntryKind.QueueItem, ticketId, caller.ActorId,
            Timestamps.Format(_clock.Now()), payloadElement,
            CanonicalJson.Sha256(payloadElement));

        var existing = repository.FindById(entry.Id);
        if (existing is not null)
        {
            if (existing.Sha256 != entry.Sha256)
            {
                return new QueueResult(new[]
                {
                    PushResult.Rejected(entry, RejectionReason.IdConflict,
                        "An entry with the same id already exists with a different sha256.")
                }, repository.HeadWatermark());
            }
            return new QueueResult(new[]
            {
                PushResult.Duplicate(entry, existing.Watermark ?? 0)
            }, repository.HeadWatermark());
        }

        var tree = repository.DomainTree();
        var scope = caller.ScopeDomainIds.Count == 0
            ? Scope.FullScope()
            : new Scope(Scope.Full, caller.ScopeDomainIds);

        var domainId = repository.DomainOfEntry(entry);
        if (domainId is not null && !scope.Covers(tree, domainId))
        {
            return new QueueResult(new[]
            {
                PushResult.Rejected(entry, RejectionReason.OutOfScope,
                    "The domain of the entry is outside the writing scope of the issuing node.")
            }, repository.HeadWatermark());
        }
        if (domainId is not null)
        {
            var node = tree.Find(domainId);
            if (node is not null && node.IsFrozen())
            {
                return new QueueResult(new[]
                {
                    PushResult.Rejected(entry, RejectionReason.DomainFrozen,
                        "The domain is frozen for a transfer.")
                }, repository.HeadWatermark());
            }
        }

        var accepted = repository.Append(entry);
        return new QueueResult(new[]
        {
            PushResult.Accepted(entry, accepted.Watermark ?? 0)
        }, repository.HeadWatermark());
    }

    /// <summary>The id of a queue item the client did not name.</summary>
    private static string NewEntryId() => Timestamps.NewUuid();
}
