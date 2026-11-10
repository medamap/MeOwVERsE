using MessagePipe;
using MeOwVERsE.Global.Application;
using MeOwVERsE.Global.Domain;

namespace MeOwVERsE.KittenKitten.Core.Application;

// Temporary local observation port; signatures must use Domain types only.
// Do not use this port as a direct call path to Doctor. Reconsider boundary
// notifications when the Doctor responsibility is implemented.
public interface IDoctorHook
{
    void BufferOverflow(MessageAddress destination, MvMessage message);
}

// Transport delegates are intentionally supplied by the host in a later wiring ticket.
public abstract class ResponsibilityGateway
{
    private sealed record Pending(MvMessage Message, RouteResult Route, long Order);
    private readonly object gate = new();
    private readonly List<Pending> pending = [];
    private readonly HashSet<(MessageAddress Source, ulong Serial)> delivered = [];
    private readonly IDeadLetterSink deadLetters;
    private readonly IDoctorHook doctor;
    private readonly Func<MessageAddress, bool> available;
    private readonly Action<MessageAddress, MvMessage> forward;
    private readonly Action<MvMessage> deliverLocal;
    private readonly Func<long> now;
    private readonly int capacity;
    private long order;
    public MessageAddress Address { get; }
    public int BufferedCount { get { lock (gate) return pending.Count; } }

    protected ResponsibilityGateway(MessageAddress address, IDeadLetterSink deadLetters, IDoctorHook doctor,
        Func<MessageAddress, bool> available, Action<MessageAddress, MvMessage> forward,
        Action<MvMessage> deliverLocal, int capacity = 1024, Func<long>? unixTimeSeconds = null)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        Address = address;
        this.deadLetters = deadLetters;
        this.doctor = doctor;
        this.available = available;
        this.forward = forward;
        this.deliverLocal = deliverLocal;
        this.capacity = capacity;
        now = unixTimeSeconds ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    public void Receive(MvMessage message)
    {
        lock (gate)
        {
            var route = RoutingTable.Resolve(message.Envelope);
            if (route.Kind == RouteKind.DeadLetter) { Reject(message, route.Reason!); return; }
            var e = message.Envelope;
            var expected = e.Direction switch
            {
                MessageDirection.Out => e.Source,
                MessageDirection.OutGroup => RoutingTable.GroupCore(e.SourceGroup),
                MessageDirection.OtherGroup => RoutingTable.GroupCore(e.DestinationGroup),
                _ => e.Destination
            };
            if (Address != expected) { Reject(message, "Message arrived at wrong gateway"); return; }
            if (route.NextDirection is { } next)
            {
                var result = GatewayOperations.Transition(message, Address, next, now());
                if (!result.Success) { Reject(message, result.Reason!); return; }
                message = result.Message;
            }
            // Same-responsibility messages are created as Inner and need no boundary hop.
            if (message.Envelope.Direction == MessageDirection.InnerGroup && route.Kind == RouteKind.DeliverLocal)
            {
                Reject(message, "Local messages must be published with Inner direction");
                return;
            }
            if (pending.Any(p => p.Route.NextHop == route.NextHop) || !available(route.NextHop))
            {
                if (pending.Count == capacity) { doctor.BufferOverflow(route.NextHop, message); return; }
                pending.Add(new(message, route, order++));
                return;
            }
            Dispatch(message, route);
        }
    }

    // Call when a transport or a local destination becomes available.
    public void Flush()
    {
        lock (gate)
        {
            foreach (var item in pending.OrderBy(p => p.Message.Envelope.Serial).ThenBy(p => p.Order).ToArray())
            {
                if (!available(item.Route.NextHop)) continue;
                Dispatch(item.Message, item.Route);
                pending.Remove(item);
            }
        }
    }
    private void Dispatch(MvMessage message, RouteResult route)
    {
        if (route.Kind != RouteKind.DeliverLocal) { forward(route.NextHop, message); return; }
        var e = message.Envelope;
        var key = (e.Source, e.Serial);
        if (e.Serial != 0 && delivered.Contains(key)) return;
        deliverLocal(message);
        if (e.Serial != 0) delivered.Add(key);
    }
    private void Reject(MvMessage message, string reason) => deadLetters.Write(new(message, reason));
}

public static class MessagePipeWiring
{
    public static void PublishStamped(this IPublisher<MvMessage> publisher, EnvelopeStamper stamper,
        MvMessage message) => publisher.Publish(stamper.Stamp(message));

    public static IDisposable SubscribeEnvelope(this ISubscriber<MvMessage> subscriber,
        MessageType type, MessageAddress destination, Action<MvMessage> handler) =>
        subscriber.Subscribe(message =>
        {
            if (EnvelopeFilter.Matches(message.Envelope, type, destination)) handler(message);
        });
}
