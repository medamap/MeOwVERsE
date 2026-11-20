using MessagePipe;
using MeOwVERsE.Global.Application;
using MeOwVERsE.Global.Domain;

namespace MeOwVERsE.KittenKitten.Core.Application;

// Local observation port, never a direct call to the Doctor responsibility.
public interface IDoctorHook
{
    void BufferOverflow(MessageAddress destination, MvMessage message);
    void BufferExpired(MessageAddress destination, MvMessage message) => BufferOverflow(destination, message);
}

public sealed class GatewayBufferOptions
{
    public const int DefaultCapacity = 1024;
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromMinutes(5);
    public int Capacity { get; set; } = DefaultCapacity;
    public TimeSpan Retention { get; set; } = DefaultRetention;
}

public abstract class ResponsibilityGateway
{
    private sealed record Pending(MvMessage Message, RouteResult Route, long Order, long BufferedAt);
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
    private readonly TimeSpan retention;
    private readonly BoundaryDebugService? debug;
    private readonly GlobalMessageRelay? globalRelay;
    private long order, capacityDrops, retentionDrops;
    public GatewayDropState DropState { get { lock (gate) { Expire(); return new(capacityDrops, retentionDrops); } } }
    public MessageAddress Address { get; }
    public int BufferedCount { get { lock (gate) { Expire(); return pending.Count; } } }

    protected ResponsibilityGateway(MessageAddress address, IDeadLetterSink deadLetters, IDoctorHook doctor,
        Func<MessageAddress, bool> available, Action<MessageAddress, MvMessage> forward,
        Action<MvMessage> deliverLocal, int capacity = GatewayBufferOptions.DefaultCapacity, Func<long>? unixTimeSeconds = null,
        TimeSpan? retention = null, BoundaryDebugService? debug = null, GlobalMessageRelay? globalRelay = null)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        this.retention = retention ?? GatewayBufferOptions.DefaultRetention;
        if (this.retention <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(retention));
        this.debug = debug;
        this.globalRelay = globalRelay;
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
            Expire();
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
                if (pending.Count == capacity) { capacityDrops++; doctor.BufferOverflow(route.NextHop, message); return; }
                pending.Add(new(message, route, order++, now()));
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
            Expire();
            foreach (var item in pending.OrderBy(p => p.Message.Envelope.Serial).ThenBy(p => p.Order).ToArray())
            {
                if (!available(item.Route.NextHop)) continue;
                Dispatch(item.Message, item.Route);
                pending.Remove(item);
            }
        }
    }
    private void Expire()
    {
        var timestamp = now();
        foreach (var item in pending.Where(p => timestamp - p.BufferedAt >= retention.TotalSeconds).ToArray())
        {
            pending.Remove(item);
            retentionDrops++;
            doctor.BufferExpired(item.Route.NextHop, item.Message);
        }
    }
    private void Dispatch(MvMessage message, RouteResult route)
    {
        if (route.Kind != RouteKind.DeliverLocal)
        {
            if (route.Kind == RouteKind.ForwardOtherGroup && globalRelay is not null)
                globalRelay.Forward(Address, route.NextHop, message, forward);
            else
            {
                debug?.Record(Address, route.NextHop, message);
                forward(route.NextHop, message);
            }
            return;
        }
        var e = message.Envelope;
        var key = (e.Source, e.Serial);
        if (e.Serial != 0 && delivered.Contains(key)) return;
        debug?.Record(Address, route.NextHop, message);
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
