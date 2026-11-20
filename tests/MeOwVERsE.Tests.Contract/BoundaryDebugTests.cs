using System.Security.Cryptography;
using MeOwVERsE.Common.Infrastructure;
using MeOwVERsE.Global.Application;
using MeOwVERsE.Global.Domain;
using MeOwVERsE.Global.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Doctor.Application;
using MeOwVERsE.KittenKitten.Doctor.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class BoundaryDebugTests
{
    private static readonly MessageAddress Source = new(DomainGroup.KittenKitten, DomainRole.Registry);
    private static readonly MessageAddress Remote = new(DomainGroup.Nyajesty, DomainRole.Board);
    private static MvMessage Message(MessageAddress? destination = null) => MvMessageFactory.Create(
        MessageType.SessionStarted, Source, destination ?? Remote, [0x81, 0xa5, 0x74, 0x6f, 0x6b, 0x65, 0x6e]);

    [Fact]
    public void ComposedGatewaysRecordEveryBoundaryRelayInOrderAndIgnoreInGroupTraffic()
    {
        var logger = new CaptureLogger();
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<BoundaryDebugService>>(logger);
        services.AddCore().AddCore();
        using var provider = services.BuildServiceProvider();
        var debug = provider.GetRequiredService<BoundaryDebugService>();
        Assert.Single(provider.GetServices<BoundaryDebugService>());
        var factory = provider.GetRequiredService<ResponsibilityGatewayFactory>();
        var gateways = new Dictionary<MessageAddress, ResponsibilityGateway>();
        var delivered = new List<MvMessage>();
        var hops = new[] { Source, RoutingTable.GroupCore(Source.Group), RoutingTable.GroupCore(Remote.Group), Remote };
        foreach (var hop in hops)
            gateways.Add(hop, factory.Create(hop, _ => true, (next, message) => gateways[next].Receive(message), delivered.Add));
        var original = new EnvelopeStamper(() => 42).Stamp(Message());
        gateways[Source].Receive(original);
        var records = debug.Read();
        Assert.Single(delivered);
        Assert.Equal(hops, records.Select(r => r.Relay));
        Assert.Equal(new[] { MessageDirection.OutGroup, MessageDirection.OtherGroup, MessageDirection.InGroup, MessageDirection.In }, records.Select(r => r.Direction));
        Assert.Equal(new long[] { 1, 2, 3, 4 }, records.Select(r => r.Sequence));
        Assert.Equal(new[] { hops[1], hops[2], hops[3], hops[3] }, records.Select(r => r.NextHop));
        Assert.All(records, r =>
        {
            Assert.Equal(Source, r.Source);
            Assert.Equal(Remote, r.Destination);
            Assert.Equal(MessageType.SessionStarted, r.MessageKind);
            Assert.Equal(original.Envelope.CorrelationId, r.CorrelationId);
            Assert.Equal(1UL, r.Serial);
            Assert.Equal(42, r.EnvelopeUnixTimeSeconds);
            Assert.Equal(original.Payload.Length, r.PayloadSize);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(original.Payload.Span)), r.PayloadSha256);
            Assert.True(r.Timestamp > DateTimeOffset.MinValue);
        });
        Assert.Equal(new[] { 1, 2, 3, 4 }, records.Select(r => r.HistoryCount));
        Assert.Equal(4, logger.Messages.Count);
        Assert.All(logger.Messages, line => Assert.DoesNotContain("token", line));
        gateways[Source].Receive(new EnvelopeStamper().Stamp(Message(Source)));
        var peer = new MessageAddress(Source.Group, DomainRole.Doctor);
        gateways.Add(peer, factory.Create(peer, _ => true, (_, _) => { }, delivered.Add));
        gateways[Source].Receive(new EnvelopeStamper().Stamp(Message(peer)));
        Assert.Equal(4, debug.Read().Count);
        Assert.Equal(3, delivered.Count);
    }

    [Fact]
    public void StoreEvictsByCountAndAgeOnWritesAndReadsAndKeepsLifetimeCounters()
    {
        var time = new TestTime();
        var debug = new BoundaryDebugService(new CaptureLogger(), new() { MaxRecords = 2, Retention = TimeSpan.FromSeconds(10) }, time);
        debug.Record(Source, Remote, Message());
        time.Advance(1);
        debug.Record(Source, Remote, Message());
        debug.Record(Source, Remote, Message());
        var snapshot = debug.Read();
        Assert.Equal(new long[] { 2, 3 }, snapshot.Select(r => r.Sequence));
        Assert.Equal(new BoundaryTraceState(1, 0, 0), debug.GetState());
        Assert.Empty(debug.Read(time.GetUtcNow().AddSeconds(1)));
        time.Advance(10);
        Assert.Empty(debug.Read());
        Assert.Equal(2, snapshot.Count);
        Assert.Equal(new BoundaryTraceState(1, 2, 0), debug.GetState());
        debug.Record(Source, Remote, Message());
        time.Advance(10);
        debug.Record(Source, Remote, Message());
        Assert.Single(debug.Read());
        Assert.Equal(new BoundaryTraceState(1, 3, 0), debug.GetState());
    }

    [Fact]
    public void PendingExpiryUsesEnqueueTimeAndNeverDeliversExpiredEntries()
    {
        long now = 100;
        var debug = new BoundaryDebugService(new CaptureLogger(), new());
        var hook = new MessageWatchDoctorHook(debug);
        var ready = false;
        var sent = new List<MvMessage>();
        var gateway = new Gateway(hook, _ => ready, (_, m) => sent.Add(m), () => now, 2, debug);
        var stamper = new EnvelopeStamper(() => 1);
        var first = stamper.Stamp(Message());
        var second = stamper.Stamp(Message());
        gateway.Receive(second);
        gateway.Receive(first);
        gateway.Receive(stamper.Stamp(Message()));
        Assert.Equal(new GatewayDropState(1, 0), gateway.DropState);
        now = 109;
        gateway.Flush();
        Assert.Empty(sent);
        ready = true;
        gateway.Flush();
        Assert.Equal(new ulong[] { 1, 2 }, sent.Select(m => m.Envelope.Serial));
        ready = false;
        gateway.Receive(stamper.Stamp(Message()));
        now = 119;
        ready = true;
        gateway.Flush();
        Assert.Equal(2, sent.Count);
        Assert.Equal(0, gateway.BufferedCount);
        Assert.Equal(new GatewayDropState(1, 1), gateway.DropState);
        Assert.Equal(gateway.DropState, hook.GetBufferState());
        Assert.Equal(2, debug.Read().Count);
    }

    [Fact]
    public void ReceiveAndStateReadsExpirePendingAndReleaseCapacityWithoutFlush()
    {
        long now = 0;
        var debug = new BoundaryDebugService(new CaptureLogger(), new());
        var hook = new MessageWatchDoctorHook(debug);
        var gateway = new Gateway(hook, _ => false, (_, _) => { }, () => now, 1, debug);
        gateway.Receive(Message());
        now = 10;
        gateway.Receive(Message());
        Assert.Equal(new GatewayDropState(0, 1), hook.GetBufferState());
        Assert.Equal(1, gateway.BufferedCount);
        now = 20;
        Assert.Equal(0, gateway.BufferedCount);
        Assert.Equal(new GatewayDropState(0, 2), hook.GetBufferState());
    }

    [Fact]
    public void ThrowingLoggerCannotBreakGatewayOrGlobalDeliveryAndIsCounted()
    {
        var debug = new BoundaryDebugService(new CaptureLogger { Throws = true }, new());
        var hook = new MessageWatchDoctorHook(debug);
        var sent = 0;
        var gateway = new Gateway(hook, _ => true, (_, _) => sent++, () => 0, 2, debug);
        gateway.Receive(Message());
        new GlobalMessageRelay(debug).Forward(Source, Remote, Message(), (_, _) => sent++);
        Assert.Equal(2, sent);
        Assert.Equal(2, debug.GetState().DroppedRecords);
    }

    [Fact]
    public void DoctorReturnsExistingDiagnosticShapeWithCountsAndIsCleanBeforeDrops()
    {
        var time = new TestTime();
        var debug = new BoundaryDebugService(new CaptureLogger(), new() { MaxRecords = 1, Retention = TimeSpan.FromSeconds(10) }, time);
        var hook = new MessageWatchDoctorHook(debug);
        var doctor = new DoctorService(new EmptyDoctorSource(), new EmptyManualStore(),
            new InMemoryTicketEventStore(), new SystemClock(), hook);
        Assert.Empty(doctor.Diagnose());
        var gateway = new Gateway(hook, _ => false, (_, _) => { }, () => time.GetUtcNow().ToUnixTimeSeconds(), 1, debug);
        gateway.Receive(Message());
        gateway.Receive(Message());
        time.Advance(10);
        Assert.Equal(0, gateway.BufferedCount);
        debug.Record(Source, Remote, Message());
        debug.Record(Source, Remote, Message());
        time.Advance(10);
        var findings = doctor.Diagnose();
        var buffer = Assert.Single(findings, d => d.Code == "gateway-buffer-drops");
        Assert.Equal("message-watch", buffer.Subject);
        Assert.Equal(DiagnosticSeverity.Warning, buffer.Severity);
        Assert.Equal("capacity_drops=1; retention_drops=1", buffer.Evidence);
        var trace = Assert.Single(findings, d => d.Code == "boundary-trace-drops");
        Assert.Equal("count_evictions=1; age_evictions=1; dropped_records=0", trace.Evidence);
        Assert.Equal(findings, doctor.Diagnose());
        Assert.Empty(hook.Read());
    }

    [Fact]
    public void DoctorAndFactoryResolveTheSameHookWithConfiguredCapacity()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new GatewayBufferOptions { Capacity = 1, Retention = TimeSpan.FromSeconds(30) });
        services.AddSingleton<IDoctorSource, EmptyDoctorSource>();
        services.AddSingleton<IManualOperationStore, EmptyManualStore>();
        services.AddSingleton<DoctorService>();
        services.AddTicketing();
        using var provider = services.BuildServiceProvider();
        var doctor = provider.GetRequiredService<DoctorService>();
        Assert.Empty(doctor.Diagnose());
        Assert.Same(provider.GetRequiredService<MessageWatchDoctorHook>(), provider.GetRequiredService<IDoctorHook>());
        var gateway = provider.GetRequiredService<ResponsibilityGatewayFactory>()
            .Create(Source, _ => false, (_, _) => { }, _ => { });
        gateway.Receive(Message());
        gateway.Receive(Message());
        var finding = Assert.Single(doctor.Diagnose());
        Assert.Equal("gateway-buffer-drops", finding.Code);
        Assert.Equal("capacity_drops=1; retention_drops=0", finding.Evidence);
    }

    [Fact]
    public void LargePayloadIsRepresentedOnlyByFixedSizeDigest()
    {
        var logger = new CaptureLogger();
        var debug = new BoundaryDebugService(logger, new());
        var bytes = new byte[1024 * 1024];
        System.Text.Encoding.UTF8.GetBytes("password=credential-must-never-appear").CopyTo(bytes, 0);
        var message = MvMessageFactory.Create(MessageType.SessionStarted, Source, Remote, bytes);
        debug.Record(Source, Remote, message);
        var record = Assert.Single(debug.Read());
        Assert.Equal(bytes.Length, record.PayloadSize);
        Assert.Equal(64, record.PayloadSha256.Length);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), record.PayloadSha256);
        Assert.DoesNotContain("credential", Assert.Single(logger.Messages));
        Assert.DoesNotContain("password", logger.Messages[0]);
        Assert.True(logger.Messages[0].Length < 2048);
    }

    [Fact]
    public void ConcurrentRecordsHaveUniqueOrderedSequencesAndBoundedStorage()
    {
        var logger = new CaptureLogger();
        var debug = new BoundaryDebugService(logger, new() { MaxRecords = 20 });
        Parallel.For(0, 100, _ => debug.Record(Source, Remote, Message()));
        Assert.Equal(20, debug.Read().Count);
        Assert.Equal(Enumerable.Range(81, 20).Select(i => (long)i), debug.Read().Select(r => r.Sequence));
        Assert.Equal(80, debug.GetState().CountEvictions);
        Assert.Equal(100, logger.Messages.Count);
    }

    [Fact]
    public void InvalidRetentionAndLimitsFailAtComposition()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundaryDebugService(new CaptureLogger(), new() { MaxRecords = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundaryDebugService(new CaptureLogger(), new() { Retention = TimeSpan.Zero }));
        var debug = new BoundaryDebugService(new CaptureLogger(), new());
        Assert.Throws<ArgumentOutOfRangeException>(() => new Gateway(new MessageWatchDoctorHook(debug), _ => false, (_, _) => { }, () => 0, 0, debug));
    }

    private sealed class Gateway(IDoctorHook hook, Func<MessageAddress, bool> available,
        Action<MessageAddress, MvMessage> forward, Func<long> now, int capacity, BoundaryDebugService debug)
        : ResponsibilityGateway(Source, new InMemoryDeadLetterSink(), hook, available, forward, _ => { }, capacity,
            now, TimeSpan.FromSeconds(10), debug, new GlobalMessageRelay(debug));
    private sealed class TestTime : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(100);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(int seconds) => now = now.AddSeconds(seconds);
    }
    private sealed class CaptureLogger : ILogger<BoundaryDebugService>
    {
        public List<string> Messages { get; } = [];
        public bool Throws { get; init; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (Throws) throw new InvalidOperationException("logger unavailable");
            Messages.Add(formatter(state, exception));
        }
    }
    private sealed class EmptyManualStore : IManualOperationStore
    {
        public IReadOnlySet<Guid> ListUnacknowledged() => new HashSet<Guid>();
        public IReadOnlySet<Guid> ListManualAfter(long eventSequence) => new HashSet<Guid>();
        public void Acknowledge(Guid eventId, ActorId actor, DateTimeOffset at) { }
    }
    private sealed class EmptyDoctorSource : IDoctorSource
    {
        public IReadOnlyList<Diagnostic> Diagnose(DateTimeOffset now) => [];
        public IReadOnlyList<StalledTicket> ListStalled(DateTimeOffset before) => [];
    }
}
