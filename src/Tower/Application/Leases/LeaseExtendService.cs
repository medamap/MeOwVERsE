using MeOwVERsE.Tower.Domain.Auth;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Scope;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Application.Leases;

/// <summary>
/// The extension of a lease (spec 3.5).
/// The extension is a dedicated operation: it is not a heartbeat style re-dequeue. It moves the
/// deadline of the lease forward and nothing else. In particular it does not create a new claim
/// and it does not move the claim epoch: the holder of the lease stays the holder, and the epoch
/// that fences its reports stays the epoch it was claimed with.
/// The extension is fenced by the claim epoch as well. A request that carries an epoch older than
/// the epoch of the lease is refused, so a holder that lost the item to a later claim cannot extend
/// the lease it no longer holds. The request that carries no epoch at all is refused too, for the
/// same reason: the client cannot prove that it is the holder of the current claim.
/// </summary>
public sealed class LeaseExtendService
{
    private readonly IClock _clock;

    /// <summary>Creates the service.</summary>
    public LeaseExtendService(IClock clock)
    {
        _clock = clock;
    }

    /// <summary>
    /// Extends the lease of a queue item.
    /// </summary>
    /// <param name="repository">The ledger of the repository.</param>
    /// <param name="caller">The authenticated caller.</param>
    /// <param name="queueItemId">The queue item whose lease is extended.</param>
    /// <param name="claimEpoch">The claim epoch the client believes to be current.</param>
    /// <exception cref="LeaseExtensionRefusedException">When the lease cannot be extended.</exception>
    public LeaseExtensionResult Extend(ILedgerRepository repository, AuthenticatedCaller caller,
        string queueItemId, int? claimEpoch)
    {
        var now = _clock.Now();

        if (claimEpoch is null)
        {
            throw new LeaseExtensionRefusedException("lease_epoch_required",
                "A lease extension carries the claim epoch the client believes to be current.");
        }

        // The lease of the item itself, judged by the tower clock (spec 4.3).
        var lease = repository.ActiveLeaseOf(queueItemId, now);
        if (lease is null)
        {
            throw new LeaseExtensionRefusedException("lease_not_found",
                "The queue item holds no lease that is still valid.");
        }

        if (lease.ClaimedBy != caller.ActorId)
        {
            throw new LeaseExtensionRefusedException("lease_not_held",
                "The lease of the queue item is held by another actor.");
        }

        // The fencing. A holder that lost the item to a later claim carries an older epoch, and
        // it may not extend the lease it no longer holds.
        if (claimEpoch.Value != lease.ClaimEpoch)
        {
            throw new LeaseExtensionRefusedException("stale_claim_epoch",
                $"The claim epoch {claimEpoch.Value} is not the epoch {lease.ClaimEpoch} of the lease of the queue item.");
        }

        // The extension moves the deadline forward. The new deadline is the later of the deadline
        // the lease has and the deadline that the tower clock would give a fresh claim, plus the
        // duration of a lease. The deadline therefore moves forward by at least the duration of a
        // lease, and it never moves backward: an extension cannot shorten a lease.
        var from = lease.ExpiresAt > now ? lease.ExpiresAt : now;
        var extended = new Lease(lease.QueueItemId, lease.ClaimedBy, lease.ClaimEpoch,
            from.AddSeconds(Lease.DurationSeconds));
        repository.ExtendLease(extended);

        return new LeaseExtensionResult(
            new LeaseExtension(extended.QueueItemId, extended.ClaimedBy, extended.ClaimEpoch,
                extended.ExpiresAt, lease.ExpiresAt),
            repository.HeadWatermark());
    }
}
