using MessagePack;
using MessagePipe;
using Microsoft.Extensions.DependencyInjection;
using MeOwVERsE.Global.Application;
using MeOwVERsE.Global.Domain;
using MeOwVERsE.Global.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class MessagingTests
{
    private static readonly MessageAddress Source = new(DomainGroup.KittenKitten, DomainRole.Registry);
    private static readonly MessageAddress Peer = new(DomainGroup.KittenKitten, DomainRole.Doctor);
    private static readonly MessageAddress Remote = new(DomainGroup.Nyajesty, DomainRole.Board);
    private static MvMessage Message(MessageAddress? destination = null, MessageDirection direction = MessageDirection.Out,
        MessageType type = MessageType.TicketRegistered) => new(
            new MessageEnvelope(type, Source, destination ?? Peer, direction, CorrelationId.New()), new byte[] { 0xc1, 0, 255 });

    public static IEnumerable<object[]> Directions() =>
        from fromDirection in Enum.GetValues<MessageDirection>()
        from toDirection in Enum.GetValues<MessageDirection>()
        select new object[] { fromDirection, toDirection };

    [Theory]
    [MemberData(nameof(Directions))]
    public void AllDirectionPairsMatchSpecification(MessageDirection from, MessageDirection to)
    {
        var expected = (from, to) is
            (MessageDirection.Out, MessageDirection.InnerGroup) or
            (MessageDirection.Out, MessageDirection.OutGroup) or
            (MessageDirection.InnerGroup, MessageDirection.In) or
            (MessageDirection.OutGroup, MessageDirection.OtherGroup) or
            (MessageDirection.OtherGroup, MessageDirection.InGroup) or
            (MessageDirection.InGroup, MessageDirection.In);
        Assert.Equal(expected, DirectionRules.CanTransition(from, to));
    }

    [Fact]
    public void TransitionPreservesEverythingExceptDirectionAndHistoryAndRejectsLoops()
    {
        var original = new EnvelopeStamper(() => 1234).Stamp(Message(Remote));
        var first = GatewayOperations.Transition(original, Source, MessageDirection.OutGroup, 1235);
        Assert.True(first.Success);
        Assert.Equal(MessageDirection.Out, original.Envelope.Direction);
        Assert.Empty(original.Envelope.History);
        var e = first.Message.Envelope;
        Assert.Equal(MessageDirection.OutGroup, e.Direction);
        Assert.Equal(original.Envelope.MessageType, e.MessageType);
        Assert.Equal(original.Envelope.Source, e.Source);
        Assert.Equal(original.Envelope.Destination, e.Destination);
        Assert.Equal(original.Envelope.Serial, e.Serial);
        Assert.Equal(original.Envelope.UnixTimeSeconds, e.UnixTimeSeconds);
        Assert.Equal(original.Envelope.CorrelationId, e.CorrelationId);
        Assert.Equal(original.Payload, first.Message.Payload);
        Assert.Equal(original.Payload.ToArray(), first.Message.Payload.ToArray());
        Assert.Equal(new GatewayHistoryEntry(Source.Group, Source.Role, MessageDirection.OutGroup, 1235), Assert.Single(e.History));
        Assert.Throws<NotSupportedException>(() => ((IList<GatewayHistoryEntry>)e.History).Clear());
        Assert.False(GatewayOperations.Transition(first.Message, Source, MessageDirection.OtherGroup, 1236).Success);
        Assert.False(GatewayOperations.Transition(original, Source, MessageDirection.In, 1236).Success);
    }

    [Fact]
    public void RoutingFollowsEveryLegAndKeepsNyajestyLogical()
    {
        Assert.Equal(RouteKind.DeliverLocal, RoutingTable.Resolve(Message(Source).Envelope).Kind);
        Assert.Equal(RouteKind.ForwardInGroup, RoutingTable.Resolve(Message().Envelope).Kind);
        var message = Message(Remote);
        var gateways = new[] { Source, RoutingTable.GroupCore(Source.Group), RoutingTable.GroupCore(Remote.Group), Remote };
        var kinds = new[] { RouteKind.ForwardToGroupCore, RouteKind.ForwardOtherGroup, RouteKind.ForwardInGroup, RouteKind.DeliverLocal };
        var directions = new[] { MessageDirection.OutGroup, MessageDirection.OtherGroup, MessageDirection.InGroup, MessageDirection.In };
        for (var i = 0; i < gateways.Length; i++)
        {
            var route = RoutingTable.Resolve(message.Envelope);
            Assert.Equal(kinds[i], route.Kind);
            Assert.Equal(directions[i], route.NextDirection);
            var result = GatewayOperations.Transition(message, gateways[i], route.NextDirection!.Value, i);
            Assert.True(result.Success);
            message = result.Message;
        }
        Assert.Equal(RouteKind.DeliverLocal, RoutingTable.Resolve(message.Envelope).Kind);
        Assert.Equal(19, Enum.GetValues<MessageType>().Length);
        Assert.DoesNotContain(RoutingTable.Addresses, a => a.Group == DomainGroup.Nyajesty && a.Role == DomainRole.Core);
    }

    [Fact]
    public void UnknownContractsAreDeadLetters()
    {
        var bad = new[]
        {
            Message(type: (MessageType)999).Envelope,
            Message(new((DomainGroup)999, DomainRole.Board)).Envelope,
            Message(new(DomainGroup.Nyajesty, (DomainRole)999)).Envelope,
            Message(new(DomainGroup.Nyajesty, DomainRole.Registry)).Envelope,
            new MessageEnvelope(MessageType.TicketRegistered, new((DomainGroup)999, DomainRole.Core), Peer),
            Message(direction: (MessageDirection)999).Envelope
        };
        foreach (var envelope in bad)
        {
            var route = RoutingTable.Resolve(envelope);
            Assert.Equal(RouteKind.DeadLetter, route.Kind);
            Assert.False(string.IsNullOrEmpty(route.Reason));
        }
    }

    [Fact]
    public void ThreePayloadsRoundTripAndFactoriesSetMetadata()
    {
        var registered = new TicketRegisteredPayload(Guid.NewGuid(), "implement", "題名", "登録者");
        var transitioned = new TicketTransitionedPayload(registered.TicketId, "New", "Ready", "実行者", "理由");
        var manual = new ManualOperationPerformedPayload("target", "操作", "actor");
        var correlation = CorrelationId.New();
        var a = MvMessageFactory.TicketRegistered(Source, Remote, registered, correlation);
        var b = MvMessageFactory.TicketTransitioned(Source, Remote, transitioned);
        var c = MvMessageFactory.ManualOperationPerformed(Source, Remote, manual);
        Assert.Equal(registered, MessagePackSerializer.Deserialize<TicketRegisteredPayload>(a.Payload));
        Assert.Equal(transitioned, MessagePackSerializer.Deserialize<TicketTransitionedPayload>(b.Payload));
        Assert.Equal(manual, MessagePackSerializer.Deserialize<ManualOperationPerformedPayload>(c.Payload));
        var optional = transitioned with { Reason = null };
        Assert.Equal(optional, MessagePackSerializer.Deserialize<TicketTransitionedPayload>(
            MvMessageFactory.TicketTransitioned(Source, Peer, optional).Payload));
        Assert.Equal(new[] { MessageType.TicketRegistered, MessageType.TicketTransitioned, MessageType.ManualOperationPerformed },
            new[] { a.Envelope.MessageType, b.Envelope.MessageType, c.Envelope.MessageType });
        Assert.Equal(correlation, a.Envelope.CorrelationId);
        Assert.NotEqual(CorrelationId.Empty, correlation);
        Assert.Equal(0UL, a.Envelope.Serial);
        Assert.Equal(0, a.Envelope.UnixTimeSeconds);
        Assert.Equal(MessageDirection.Out, a.Envelope.Direction);
        var bytes = new byte[] { 1, 2 };
        var copy = MvMessageFactory.Create(MessageType.SessionStarted, Source, Source, bytes);
        bytes[0] = 99;
        Assert.Equal(1, copy.Payload.Span[0]);
        Assert.Equal(MessageDirection.Inner, copy.Envelope.Direction);
    }

    [Fact]
    public void StampingIsSequentialPerSourceAndThreadSafe()
    {
        var stamper = new EnvelopeStamper(() => 5678);
        var messages = new MvMessage[1000];
        Parallel.For(0, messages.Length, i => messages[i] = stamper.Stamp(Message()));
        Assert.Equal(Enumerable.Range(1, 1000).Select(i => (ulong)i), messages.Select(m => m.Envelope.Serial).Order());
        Assert.All(messages, m => Assert.Equal(5678, m.Envelope.UnixTimeSeconds));
        Assert.Equal(1001UL, stamper.Stamp(Message()).Envelope.Serial);
        Assert.Equal(1UL, stamper.Stamp(MvMessageFactory.Create(MessageType.SessionEnded, Peer, Source, [])).Envelope.Serial);
        Assert.Throws<InvalidOperationException>(() => stamper.Stamp(messages[0]));
        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.InRange(new EnvelopeStamper().Stamp(Message()).Envelope.UnixTimeSeconds, before, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    [Fact]
    public void MessagePipeFiltersWithoutDecodingAndStampsBeforePublishing()
    {
        var services = new ServiceCollection();
        services.AddMessagePipe();
        using var provider = services.BuildServiceProvider();
        var received = new List<MvMessage>();
        var publisher = provider.GetRequiredService<IPublisher<MvMessage>>();
        var subscriber = provider.GetRequiredService<ISubscriber<MvMessage>>();
        using (subscriber.SubscribeEnvelope(MessageType.TicketRegistered, Peer, received.Add))
        {
            publisher.PublishStamped(new EnvelopeStamper(() => 42), Message()); // Invalid MessagePack payload.
            publisher.Publish(Message(Remote));
            publisher.Publish(Message(type: MessageType.SessionStarted));
            publisher.Publish(new(new MessageEnvelope(MessageType.TicketRegistered, Source,
                new(DomainGroup.Nyajesty, Peer.Role)), new byte[] { 0xc1 }));
        }
        publisher.Publish(Message());
        var message = Assert.Single(received);
        Assert.Equal(1UL, message.Envelope.Serial);
        Assert.Equal(42, message.Envelope.UnixTimeSeconds);
    }

    [Fact]
    public void EnvelopeHasNoPublicSettersAndGlobalRegistrationSharesTheStamper()
    {
        Assert.All(typeof(MessageEnvelope).GetProperties(), p => Assert.Null(p.SetMethod));
        var services = new ServiceCollection();
        services.AddGlobal().AddGlobal();
        using var provider = services.BuildServiceProvider();
        Assert.Single(provider.GetServices<EnvelopeStamper>());
        using var scope = provider.CreateScope();
        Assert.Same(provider.GetRequiredService<EnvelopeStamper>(), scope.ServiceProvider.GetRequiredService<EnvelopeStamper>());
    }

    [Fact]
    public void GatewayTraversesLogicalRemoteCoresAndSupportsLocalInnerMessages()
    {
        var sink = new InMemoryDeadLetterSink();
        var doctor = new Doctor();
        var delivered = new List<MvMessage>();
        var gateways = new Dictionary<MessageAddress, Gateway>();
        var hops = new[] { Source, RoutingTable.GroupCore(Source.Group), RoutingTable.GroupCore(Remote.Group), Remote };
        foreach (var address in hops)
            gateways.Add(address, new Gateway(address, sink, doctor, _ => true,
                (next, message) => gateways[next].Receive(message), delivered.Add));
        var original = new EnvelopeStamper(() => 1).Stamp(Message(Remote));
        gateways[Source].Receive(original);
        var final = Assert.Single(delivered);
        Assert.Equal(MessageDirection.In, final.Envelope.Direction);
        Assert.Equal(hops, final.Envelope.History.Select(h => new MessageAddress(h.Group, h.Role)));
        Assert.Equal(original.Payload, final.Payload);
        Assert.Empty(sink.ReadAll());
        var local = new EnvelopeStamper().Stamp(MvMessageFactory.Create(MessageType.SessionEnded, Source, Source, []));
        gateways[Source].Receive(local);
        Assert.Equal(MessageDirection.Inner, delivered[1].Envelope.Direction);
        Assert.Empty(delivered[1].Envelope.History);
    }

    [Fact]
    public void GatewayBuffersInSerialOrderNotifiesOverflowAndDeduplicatesLocalDelivery()
    {
        var sink = new InMemoryDeadLetterSink();
        var doctor = new Doctor();
        var ready = false;
        var forwarded = new List<MvMessage>();
        var gateway = new Gateway(Source, sink, doctor, _ => ready, (_, m) => forwarded.Add(m), _ => { }, 2);
        var stamper = new EnvelopeStamper(() => 1);
        var first = stamper.Stamp(Message());
        var second = stamper.Stamp(Message());
        gateway.Receive(second);
        gateway.Receive(first);
        gateway.Receive(stamper.Stamp(Message()));
        Assert.Equal(2, gateway.BufferedCount);
        Assert.Equal(1, doctor.Overflows);
        gateway.Flush();
        Assert.Empty(forwarded);
        ready = true;
        gateway.Flush();
        Assert.Equal(new ulong[] { 1, 2 }, forwarded.Select(m => m.Envelope.Serial));
        Assert.All(forwarded, m => Assert.Equal(MessageDirection.InnerGroup, m.Envelope.Direction));
        Assert.Equal(0, gateway.BufferedCount);
        var delivered = new List<MvMessage>();
        var receiver = new Gateway(Peer, sink, doctor, _ => true, (_, _) => { }, delivered.Add);
        receiver.Receive(forwarded[0]);
        receiver.Receive(forwarded[0]);
        Assert.Equal(MessageDirection.In, Assert.Single(delivered).Envelope.Direction);
        gateway.Receive(Message(type: (MessageType)999));
        gateway.Receive(forwarded[0]); // Wrong gateway.
        Assert.Equal(2, sink.ReadAll().Count);
        var snapshot = sink.ReadAll();
        sink.Write(new(first, "later"));
        Assert.Equal(2, snapshot.Count);
        Assert.Equal("later", sink.ReadAll()[2].Reason);
    }

    private sealed class Doctor : IDoctorHook
    {
        public int Overflows { get; private set; }
        public void BufferOverflow(MessageAddress destination, MvMessage message) => Overflows++;
    }
    private sealed class Gateway(MessageAddress address, IDeadLetterSink sink, IDoctorHook doctor,
        Func<MessageAddress, bool> available, Action<MessageAddress, MvMessage> forward,
        Action<MvMessage> deliver, int capacity = 1024)
        : ResponsibilityGateway(address, sink, doctor, available, forward, deliver, capacity, () => 100);
}
