using System.Security.Cryptography;
using MeOwVERsE.Global.Domain;
using Microsoft.Extensions.Logging;

namespace MeOwVERsE.Global.Application;

public sealed class BoundaryDebugOptions
{
    public const int DefaultMaxRecords = 4096;
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromHours(1);
    public int MaxRecords { get; set; } = DefaultMaxRecords;
    public TimeSpan Retention { get; set; } = DefaultRetention;
    internal void Validate()
    {
        if (MaxRecords < 1) throw new ArgumentOutOfRangeException(nameof(MaxRecords));
        if (Retention <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(Retention));
    }
}

// Singleton, synchronous and thread-free. Reads also expire idle stores.
public sealed class BoundaryDebugService
{
    private readonly object gate = new();
    private readonly List<BoundaryTrace> records = [];
    private readonly ILogger<BoundaryDebugService> logger;
    private readonly TimeProvider time;
    private readonly int maxRecords;
    private readonly TimeSpan retention;
    private long sequence, countEvictions, ageEvictions, droppedRecords;

    public BoundaryDebugService(ILogger<BoundaryDebugService> logger, BoundaryDebugOptions options,
        TimeProvider? timeProvider = null)
    {
        options.Validate();
        this.logger = logger;
        maxRecords = options.MaxRecords;
        retention = options.Retention;
        time = timeProvider ?? TimeProvider.System;
    }

    public void Record(MessageAddress relay, MessageAddress nextHop, MvMessage message)
    {
        // Group-local facts belong to event history, never this boundary store.
        if (message.Envelope.SourceGroup == message.Envelope.DestinationGroup) return;
        lock (gate)
        {
            try
            {
                var timestamp = time.GetUtcNow();
                Expire(timestamp);
                var e = message.Envelope;
                var record = new BoundaryTrace(++sequence, timestamp, relay, nextHop, e.Direction,
                    e.Source, e.Destination, e.MessageType, e.Serial, e.UnixTimeSeconds, e.CorrelationId,
                    e.History.Count, message.Payload.Length, Convert.ToHexString(SHA256.HashData(message.Payload.Span)));
                if (records.Count == maxRecords) { records.RemoveAt(0); countEvictions++; }
                records.Add(record);
                logger.LogInformation("Boundary message {@BoundaryTrace}", record);
            }
            catch (Exception)
            {
                // Includes logger failures; do not recursively log a failed record.
                droppedRecords++;
            }
        }
    }

    public IReadOnlyList<BoundaryTrace> Read(DateTimeOffset? since = null)
    {
        lock (gate)
        {
            Expire(time.GetUtcNow());
            return records.Where(r => since is null || r.Timestamp >= since.Value)
                .OrderBy(r => r.Timestamp).ThenBy(r => r.Sequence).ToArray();
        }
    }

    public BoundaryTraceState GetState()
    {
        lock (gate)
        {
            Expire(time.GetUtcNow());
            return new(countEvictions, ageEvictions, droppedRecords);
        }
    }

    private void Expire(DateTimeOffset now)
    {
        ageEvictions += records.RemoveAll(r => now - r.Timestamp >= retention);
    }
}

// In-process Global relay only. Transport placement remains a future design decision.
public sealed class GlobalMessageRelay(BoundaryDebugService debug)
{
    public void Forward(MessageAddress relay, MessageAddress nextHop, MvMessage message,
        Action<MessageAddress, MvMessage> forward)
    {
        debug.Record(relay, nextHop, message);
        forward(nextHop, message);
    }
}
