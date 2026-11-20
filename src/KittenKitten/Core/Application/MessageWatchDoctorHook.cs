using MeOwVERsE.Global.Application;
using MeOwVERsE.Global.Domain;

namespace MeOwVERsE.KittenKitten.Core.Application;

// Lifetime counters survive store evictions; no message/payload references are retained.
public sealed class MessageWatchDoctorHook(BoundaryDebugService debug) : IDoctorHook
{
    private long capacityDrops, retentionDrops;
    public void BufferOverflow(MessageAddress destination, MvMessage message) => Interlocked.Increment(ref capacityDrops);
    public void BufferExpired(MessageAddress destination, MvMessage message) => Interlocked.Increment(ref retentionDrops);
    public GatewayDropState GetBufferState() => new(Interlocked.Read(ref capacityDrops), Interlocked.Read(ref retentionDrops));
    public BoundaryTraceState GetTraceState() => debug.GetState();
    public IReadOnlyList<BoundaryTrace> Read(DateTimeOffset? since = null) => debug.Read(since);
}

// Every locally composed gateway shares the resident watcher and doctor counters.
public sealed class ResponsibilityGatewayFactory(MeOwVERsE.Global.Domain.IDeadLetterSink deadLetters,
    IDoctorHook doctor, BoundaryDebugService debug, GlobalMessageRelay globalRelay, GatewayBufferOptions options)
{
    public ResponsibilityGateway Create(MessageAddress address, Func<MessageAddress, bool> available,
        Action<MessageAddress, MvMessage> forward, Action<MvMessage> deliverLocal) =>
        new LocalGateway(address, deadLetters, doctor, available, forward, deliverLocal, options, debug, globalRelay);

    private sealed class LocalGateway(MessageAddress address, IDeadLetterSink deadLetters, IDoctorHook doctor,
        Func<MessageAddress, bool> available, Action<MessageAddress, MvMessage> forward,
        Action<MvMessage> deliverLocal, GatewayBufferOptions options, BoundaryDebugService debug, GlobalMessageRelay globalRelay)
        : ResponsibilityGateway(address, deadLetters, doctor, available, forward, deliverLocal,
            options.Capacity, retention: options.Retention, debug: debug, globalRelay: globalRelay);
}
