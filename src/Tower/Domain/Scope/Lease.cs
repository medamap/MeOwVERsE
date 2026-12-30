namespace MeOwVERsE.Tower.Domain.Scope;

/// <summary>
/// A lease of a queue item (spec 3.5).
/// The lease lasts 15 minutes. The tower clock is authoritative for the expiry, so the clock skew
/// between the nodes has no effect. The claim epoch fences the reports of the older claims.
/// </summary>
public sealed class Lease
{
    /// <summary>The duration of a lease in seconds. 15 minutes.</summary>
    public const int DurationSeconds = 900;

    /// <summary>
    /// Creates a lease.
    /// </summary>
    /// <param name="queueItemId">The queue item the lease holds.</param>
    /// <param name="claimedBy">The actor that holds the lease.</param>
    /// <param name="claimEpoch">The fencing epoch of the claim.</param>
    /// <param name="expiresAt">The instant the lease expires at.</param>
    public Lease(string queueItemId, string claimedBy, int claimEpoch, DateTimeOffset expiresAt)
    {
        QueueItemId = queueItemId;
        ClaimedBy = claimedBy;
        ClaimEpoch = claimEpoch;
        ExpiresAt = expiresAt;
    }

    /// <summary>The queue item the lease holds.</summary>
    public string QueueItemId { get; }

    /// <summary>The actor that holds the lease.</summary>
    public string ClaimedBy { get; }

    /// <summary>The fencing epoch of the claim.</summary>
    public int ClaimEpoch { get; }

    /// <summary>The instant the lease expires at.</summary>
    public DateTimeOffset ExpiresAt { get; }

    /// <summary>Whether the lease has expired at the given instant.</summary>
    public bool IsExpiredAt(DateTimeOffset now) => now >= ExpiresAt;
}
