using MessagePack;
using MessagePipe;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Global.Application;
using MeOwVERsE.Global.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class TicketingMessagingTests() : TicketingMessagingTestsBase(false);
public sealed class SqliteTicketingMessagingTests() : TicketingMessagingTestsBase(true);

public abstract class TicketingMessagingTestsBase(bool sqlite)
{
    private static readonly ActorId Actor = new("ticket-operator");
    private static readonly MessageAddress Source = new(DomainGroup.KittenKitten, DomainRole.Ticketing);
    private static readonly MessageAddress Board = new(DomainGroup.Nyajesty, DomainRole.Board);
    private static readonly MessageAddress Consultation = new(DomainGroup.Nyajesty, DomainRole.Consultation);
    private static readonly MessageAddress Archive = new(DomainGroup.KittenKitten, DomainRole.Archive);
    private static readonly MessageAddress Doctor = new(DomainGroup.KittenKitten, DomainRole.Doctor);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-11T03:00:00Z");

    [Fact]
    public void RegistrationReachesOnlyBoardAndConsultationWithTextIdAndStampedEnvelope()
    {
        using var f = new Fixture(sqlite);
        var result = f.Service.RegisterTicket("調査チケット", Actor, TicketKind.Survey);
        Assert.True(result.Success, result.Error);
        f.AssertDelivery(MessageType.TicketRegistered, Board, Consultation);
        Assert.All(f.Published, message =>
        {
            var payload = MessagePackSerializer.Deserialize<TicketRegisteredPayload>(message.Payload);
            Assert.Equal(result.Value!.Id.Value, payload.TicketId);
            Assert.Equal("KKT-0001", payload.TicketId);
            Assert.Equal("survey", payload.Kind);
            Assert.Equal("調査チケット", payload.Title);
            Assert.Equal(Actor.Value, payload.RegisteredBy);
            Assert.Equal(TicketStatus.New, f.Repository.Get(result.Value.Id)!.Status);
        });
        f.AssertStamped(1);
        Assert.Single(f.Events.GetAll());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalAndForceTransitionsReachOnlyBoardArchiveAndDoctor(bool force)
    {
        using var f = new Fixture(sqlite);
        var ticket = f.Service.RegisterTicket("transition", Actor).Value!;
        f.Clear();
        var result = force
            ? f.Service.ForceTransition(ticket.Id, TicketStatus.Accepted, Actor, "authorization", new ActorId("approver"), "approved reason", true)
            : f.Service.Transition(ticket.Id, TicketStatus.Ready, Actor, "ready reason", true);
        Assert.True(result.Success, result.Error);
        f.AssertDelivery(MessageType.TicketTransitioned, Board, Archive, Doctor);
        Assert.All(f.Published, message =>
        {
            var payload = MessagePackSerializer.Deserialize<TicketTransitionedPayload>(message.Payload);
            Assert.Equal(ticket.Id.Value, payload.TicketId);
            Assert.Equal("new", payload.OldStatus);
            Assert.Equal(force ? "accepted" : "ready", payload.NewStatus);
            Assert.Equal(Actor.Value, payload.PerformedBy);
            Assert.Equal(force ? "approved reason" : "ready reason", payload.Reason);
        });
        f.AssertStamped(3);
        var ev = f.Events.GetAll()[^1];
        Assert.True(ev.IsManual);
        Assert.Equal(force, ev.IsForce);
        Assert.Equal(Actor, ev.ActorId);
        Assert.Equal(Now, ev.OccurredAt);
    }

    [Fact]
    public void TransitionPayloadUsesCatalogStatusNamesForCompoundStates()
    {
        using var f = new Fixture(sqlite);
        var id = f.Service.RegisterTicket("states", Actor).Value!.Id;
        foreach (var status in new[] { TicketStatus.Ready, TicketStatus.InProgress, TicketStatus.OnHold, TicketStatus.InProgress,
            TicketStatus.Processed, TicketStatus.InReview })
        {
            var from = f.Repository.Get(id)!.Status;
            f.Clear();
            var result = f.Service.Transition(id, status, Actor, "state reason");
            Assert.True(result.Success, result.Error);
            f.AssertDelivery(MessageType.TicketTransitioned, Board, Archive, Doctor);
            Assert.All(f.Published, m =>
            {
                var payload = MessagePackSerializer.Deserialize<TicketTransitionedPayload>(m.Payload);
                var names = new Dictionary<TicketStatus, string>
                {
                    [TicketStatus.New] = "new", [TicketStatus.Ready] = "ready", [TicketStatus.InProgress] = "in_progress",
                    [TicketStatus.OnHold] = "on_hold", [TicketStatus.Processed] = "processed", [TicketStatus.InReview] = "in_review"
                };
                Assert.Equal(names[from], payload.OldStatus);
                Assert.Equal(names[status], payload.NewStatus);
            });
        }
    }

    [Fact]
    public void SuccessfulBatchPublishesEachTicketAfterRelationsAndEventsAreSaved()
    {
        using var f = new Fixture(sqlite);
        using var observer = f.Provider.GetRequiredService<ISubscriber<MvMessage>>().Subscribe(message =>
        {
            Assert.Equal(2, f.Repository.GetAll().Count);
            Assert.Equal(3, f.Events.GetAll().Count);
            Assert.Single(f.Repository.GetAll().Single(t => t.Title == "second").Relations);
        });
        var result = f.Service.RegisterTickets([new("a", "first"), new("b", "second")],
            [new("b", "a", RelationKind.Blocks)], Actor);
        Assert.True(result.Success, result.Error);
        Assert.Equal(4, f.Published.Count);
        foreach (var ticket in result.Value!)
        {
            var copies = f.Published.Where(m => MessagePackSerializer.Deserialize<TicketRegisteredPayload>(m.Payload).TicketId == ticket.Id.Value).ToArray();
            Assert.Equal(new[] { Board, Consultation }, copies.Select(m => m.Envelope.Destination));
            Assert.Single(copies.Select(m => m.Envelope.CorrelationId).Distinct());
        }
        Assert.Equal(2, f.Published.Select(m => m.Envelope.CorrelationId).Distinct().Count());
        Assert.Equal(new ulong[] { 1, 2, 3, 4 }, f.Published.Select(m => m.Envelope.Serial));
    }

    [Fact]
    public void FailedRegistrationCycleAndTransitionsPublishNothing()
    {
        using var f = new Fixture(sqlite);
        Assert.False(f.Service.RegisterTicket(" ", Actor).Success);
        Assert.False(f.Service.RegisterTickets([new("a", "a"), new("b", "b")],
            [new("a", "b", RelationKind.Blocks), new("b", "a", RelationKind.Blocks)], Actor).Success);
        Assert.Empty(f.Published);
        Assert.Empty(f.Repository.GetAll());
        Assert.Empty(f.Events.GetAll());
        var id = f.Service.RegisterTicket("valid", Actor).Value!.Id;
        f.Clear();
        Assert.False(f.Service.Transition(id, TicketStatus.Accepted, Actor).Success);
        Assert.False(f.Service.Transition(id, TicketStatus.Cancelled, Actor).Success);
        Assert.False(f.Service.ForceTransition(id, TicketStatus.Accepted, Actor, null, new ActorId("approver"), "reason").Success);
        Assert.Empty(f.Published);
        Assert.All(f.Received.Values, messages => Assert.Empty(messages));
        Assert.Single(f.Events.GetAll());
    }

    private sealed class Fixture : IDisposable
    {
        public ServiceProvider Provider { get; }
        public TicketingService Service { get; }
        public ITicketRepository Repository { get; }
        public ITicketEventStore Events { get; }
        public List<MvMessage> Published { get; } = [];
        public Dictionary<(MessageType Type, MessageAddress Address), List<MvMessage>> Received { get; } = [];
        private readonly List<IDisposable> subscriptions = [];

        private readonly string? directory;
        public Fixture(bool sqlite)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IClock>(new FixedClock());
            if (sqlite)
            {
                directory = Path.Combine(Path.GetTempPath(), "kkt0105-messaging-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                services.AddTicketingSqlite($"Data Source={Path.Combine(directory, "tickets.db")};Pooling=False");
            }
            else services.AddTicketing();
            Provider = services.BuildServiceProvider();
            Service = Provider.GetRequiredService<TicketingService>();
            Repository = Provider.GetRequiredService<ITicketRepository>();
            Events = Provider.GetRequiredService<ITicketEventStore>();
            var subscriber = Provider.GetRequiredService<ISubscriber<MvMessage>>();
            subscriptions.Add(subscriber.Subscribe(Published.Add));
            // Every valid address plus wrong-group versions exercises both Group and Role filtering.
            var addresses = RoutingTable.Addresses.Concat(new[]
            {
                new MessageAddress(DomainGroup.KittenKitten, DomainRole.Board),
                new MessageAddress(DomainGroup.Nyajesty, DomainRole.Archive),
                new MessageAddress(DomainGroup.Nyajesty, DomainRole.Doctor)
            });
            foreach (var type in new[] { MessageType.TicketRegistered, MessageType.TicketTransitioned })
            foreach (var address in addresses)
            {
                List<MvMessage> messages = [];
                Received.Add((type, address), messages);
                subscriptions.Add(subscriber.SubscribeEnvelope(type, address, messages.Add));
            }
        }

        public void AssertDelivery(MessageType type, params MessageAddress[] expected)
        {
            Assert.Equal(expected, Published.Select(m => m.Envelope.Destination));
            Assert.All(Published, message => Assert.Equal(type, message.Envelope.MessageType));
            foreach (var ((receivedType, address), messages) in Received)
            {
                if (receivedType == type && expected.Contains(address)) Assert.Single(messages);
                else Assert.Empty(messages);
            }
        }

        public void AssertStamped(ulong firstSerial)
        {
            Assert.Equal(Enumerable.Range(0, Published.Count).Select(i => firstSerial + (ulong)i), Published.Select(m => m.Envelope.Serial));
            Assert.All(Published, message =>
            {
                Assert.Equal(Source, message.Envelope.Source);
                Assert.Equal(MessageDirection.Out, message.Envelope.Direction);
                Assert.Equal(Now.ToUnixTimeSeconds(), message.Envelope.UnixTimeSeconds);
                Assert.Empty(message.Envelope.History);
                Assert.NotEqual(CorrelationId.Empty, message.Envelope.CorrelationId);
                Assert.NotEqual(RouteKind.DeadLetter, RoutingTable.Resolve(message.Envelope).Kind);
            });
            Assert.Single(Published.Select(m => m.Envelope.CorrelationId).Distinct());
        }

        public void Clear()
        {
            Published.Clear();
            foreach (var messages in Received.Values) messages.Clear();
        }

        public void Dispose()
        {
            foreach (var subscription in subscriptions) subscription.Dispose();
            Provider.Dispose();
            if (directory is not null) Directory.Delete(directory, true);
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
        public long UnixTimeSeconds => Now.ToUnixTimeSeconds();
    }
}
