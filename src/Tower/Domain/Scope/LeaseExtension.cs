namespace MeOwVERsE.Tower.Domain.Scope;

/// <summary>
/// The extension of a lease (spec 3.5).
/// The extension moves the deadline of a lease forward. It does not create a new claim and it does
/// not move the claim epoch: the holder of the lease stays the holder, and the reports it files
/// keep the epoch they carried before the extension. The epoch fences the claims, not the moments
/// a holder refreshes its deadline, so an extension is not a new claim.
/// The extension is refused when the lease has expired. An expired lease returns to the queue
/// automatically, so there is nothing left to extend; the item has to be claimed again, and that
/// claim carries a new and higher epoch.
/// </summary>
public sealed class LeaseExtension
{
    /// <summary>
    /// Creates the extension.
    /// </summary>
    /// <param name="queueItemId">The queue item the lease holds.</param>
    /// <param name="claimedBy">The actor that holds the lease.</param>
    /// <param name="claimEpoch">The fencing epoch of the claim. It does not move.</param>
    /// <param name="expiresAt">The instant the lease expires at, after the extension.</param>
    /// <param name="previousExpiresAt">The instant the lease expired at, before the extension.</param>
    public LeaseExtension(string queueItemId, string claimedBy, int claimEpoch, DateTimeOffset expiresAt,
        DateTimeOffset previousExpiresAt)
    {
        QueueItemId = queueItemId;
        ClaimedBy = claimedBy;
        ClaimEpoch = claimEpoch;
        ExpiresAt = expiresAt;
        PreviousExpiresAt = previousExpiresAt;
    }

    /// <summary>The queue item the lease holds.</summary>
    public string QueueItemId { get; }

    /// <summary>The actor that holds the lease.</summary>
    public string ClaimedBy { get; }

    /// <summary>The fencing epoch of the claim. It does not move.</summary>
    public int ClaimEpoch { get; }

    /// <summary>The instant the lease expires at, after the extension.</summary>
    public DateTimeOffset ExpiresAt { get; }

    /// <summary>The instant the lease expired at, before the extension.</summary>
    public DateTimeOffset PreviousExpiresAt { get; }

    /// <summary>The number of seconds the extension moved the deadline by.</summary>
    public int ExtendedSeconds() => (int)(ExpiresAt - PreviousExpiresAt).TotalSeconds;
}
