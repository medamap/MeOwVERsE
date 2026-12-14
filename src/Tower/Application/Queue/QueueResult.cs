using MeOwVERsE.Tower.Application.Push;

namespace MeOwVERsE.Tower.Application.Queue;

/// <summary>The result of a queue request: the results of the queue items and the head watermark.</summary>
public sealed class QueueResult
{
    /// <summary>
    /// Creates the result.
    /// </summary>
    /// <param name="results">The results, in the order of the request items.</param>
    /// <param name="headWatermark">The current head watermark of the repository.</param>
    public QueueResult(IReadOnlyList<PushResult> results, int headWatermark)
    {
        Results = results;
        HeadWatermark = headWatermark;
    }

    /// <summary>The results, in the order of the request items.</summary>
    public IReadOnlyList<PushResult> Results { get; }

    /// <summary>The current head watermark of the repository.</summary>
    public int HeadWatermark { get; }
}

/// <summary>The queue request itself is not usable.</summary>
public sealed class InvalidQueueRequestException : Exception
{
    /// <summary>Creates the exception.</summary>
    public InvalidQueueRequestException(string message) : base(message)
    {
    }
}
