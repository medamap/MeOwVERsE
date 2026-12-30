using MeOwVERsE.Tower.Domain.Entries;
using MeOwVERsE.Tower.Domain.Scope;

namespace MeOwVERsE.Tower.Application.Dequeue;

/// <summary>
/// The result of a dequeue.
/// When there is no candidate the item, the lease and the claim are null. An empty queue is not
/// an error, so the response is still a success.
/// </summary>
public sealed class DequeueResult
{
    /// <summary>
    /// Creates the result.
    /// </summary>
    /// <param name="item">The claimed queue item.</param>
    /// <param name="lease">The lease of the claim.</param>
    /// <param name="claim">The claim entry the tower created.</param>
    /// <param name="headWatermark">The current head watermark of the repository.</param>
    public DequeueResult(Entry? item, Lease? lease, Entry? claim, int headWatermark)
    {
        Item = item;
        Lease = lease;
        Claim = claim;
        HeadWatermark = headWatermark;
    }

    /// <summary>The claimed queue item.</summary>
    public Entry? Item { get; }

    /// <summary>The lease of the claim.</summary>
    public Lease? Lease { get; }

    /// <summary>The claim entry the tower created.</summary>
    public Entry? Claim { get; }

    /// <summary>The current head watermark of the repository.</summary>
    public int HeadWatermark { get; }
}
