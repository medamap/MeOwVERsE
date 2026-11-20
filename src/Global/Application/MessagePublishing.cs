using System.Collections.Concurrent;
using MessagePack;
using MeOwVERsE.Global.Domain;

namespace MeOwVERsE.Global.Application;

public static class MvMessageFactory
{
    public static MvMessage Create(MessageType type, MessageAddress source, MessageAddress destination,
        byte[] payload, CorrelationId correlationId = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return new(new MessageEnvelope(type, source, destination,
            source == destination ? MessageDirection.Inner : MessageDirection.Out, correlationId), payload.ToArray());
    }
    public static MvMessage TicketRegistered(MessageAddress source, MessageAddress destination,
        TicketRegisteredPayload payload, CorrelationId correlationId = default) =>
        Create(MessageType.TicketRegistered, source, destination, MessagePackSerializer.Serialize(payload), correlationId);
    public static MvMessage TicketTransitioned(MessageAddress source, MessageAddress destination,
        TicketTransitionedPayload payload, CorrelationId correlationId = default) =>
        Create(MessageType.TicketTransitioned, source, destination, MessagePackSerializer.Serialize(payload), correlationId);
    public static MvMessage ManualOperationPerformed(MessageAddress source, MessageAddress destination,
        ManualOperationPerformedPayload payload, CorrelationId correlationId = default) =>
        Create(MessageType.ManualOperationPerformed, source, destination, MessagePackSerializer.Serialize(payload), correlationId);
}

// Share one stamper across all publishers in an application instance.
public sealed class EnvelopeStamper(Func<long>? unixTimeSeconds = null)
{
    private sealed class Counter { public ulong Value; }
    private readonly ConcurrentDictionary<MessageAddress, Counter> counters = new();
    private readonly Func<long> now = unixTimeSeconds ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    public MvMessage Stamp(MvMessage message)
    {
        var e = message.Envelope;
        if (e.Serial != 0 || e.History.Count != 0) throw new InvalidOperationException("Only unpublished messages may be stamped");
        var counter = counters.GetOrAdd(e.Source, _ => new Counter());
        lock (counter)
        {
            var serial = checked(counter.Value + 1);
            var time = now();
            counter.Value = serial;
            return new(new MessageEnvelope(e.MessageType, e.Source, e.Destination, e.Direction,
                serial, time, e.CorrelationId, e.History), message.Payload);
        }
    }
}
