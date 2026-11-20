using MeOwVERsE.Common.Domain;
using MeOwVERsE.Global.Application;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class TicketingTests() : TicketingTestsBase(false);
public sealed class SqliteTicketingTests() : TicketingTestsBase(true);

public abstract class TicketingTestsBase(bool sqlite)
{
    private static readonly ActorId Actor = new("worker");
    private static readonly ActorId Boss = new("boss-id");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-11T00:00:00Z");

    public static IEnumerable<object[]> StatusPairs() =>
        from fromStatus in Enum.GetValues<TicketStatus>()
        from toStatus in Enum.GetValues<TicketStatus>()
        select new object[] { fromStatus, toStatus };

    [Theory]
    [MemberData(nameof(StatusPairs))]
    public void T_DOM01_All121TransitionsMatchTable(TicketStatus from, TicketStatus to)
    {
        var unconditional = (from, to) is
            (TicketStatus.New, TicketStatus.Ready or TicketStatus.Cancelled) or
            (TicketStatus.Ready, TicketStatus.InProgress or TicketStatus.OnHold or TicketStatus.Cancelled) or
            (TicketStatus.InProgress, TicketStatus.Processed or TicketStatus.Interrupted or TicketStatus.Failed or TicketStatus.OnHold) or
            (TicketStatus.Processed, TicketStatus.InReview) or
            (TicketStatus.InReview, TicketStatus.Accepted or TicketStatus.Rejected or TicketStatus.Failed) or
            (TicketStatus.Rejected, TicketStatus.Ready or TicketStatus.Cancelled) or
            (TicketStatus.Interrupted, TicketStatus.Failed or TicketStatus.Cancelled) or
            (TicketStatus.OnHold, TicketStatus.Cancelled);
        Assert.Equal(unconditional, TicketTransitions.IsAllowed(from, to));
        var ticket = At(from);
        var contextual = from == TicketStatus.OnHold && to == TicketStatus.Ready;
        if (unconditional || contextual)
        {
            ticket.Transition(to, Now.AddMinutes(1), "test reason");
            Assert.Equal(to, ticket.Status);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => ticket.Transition(to, Now.AddMinutes(1), "test reason"));
            Assert.Equal(from, ticket.Status);
        }
        // Exercise the same table through each persistence adapter and application boundary.
        using var fixture = new Fixture(sqlite);
        fixture.Repository.Save(At(from));
        var result = fixture.Service.Transition(new("KKT-9999"), to, Actor, "test reason");
        Assert.Equal(unconditional || contextual, result.Success);
        Assert.Equal(result.Success ? to : from, fixture.Repository.Get(new("KKT-9999"))!.Status);
        Assert.Equal(result.Success ? 1 : 0, fixture.Events.GetAll().Count);
    }

    [Theory]
    [InlineData(TicketStatus.Ready)]
    [InlineData(TicketStatus.InProgress)]
    public void T_DOM02_OnHoldResumesOnlyPreviousState(TicketStatus previous)
    {
        foreach (var target in Enum.GetValues<TicketStatus>())
        {
            var ticket = At(previous);
            ticket.Transition(TicketStatus.OnHold, Now.AddMinutes(1), "waiting");
            Assert.Equal(previous, ticket.PreviousStatus);
            if (target == previous || target == TicketStatus.Cancelled)
            {
                ticket.Transition(target, Now.AddMinutes(2), "resume or cancel");
                Assert.Null(ticket.PreviousStatus);
                Assert.Equal(Now.AddMinutes(2), ticket.UpdatedAt);
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => ticket.Transition(target, Now, "invalid return"));
                Assert.Equal(previous, ticket.PreviousStatus);
                Assert.Equal(TicketStatus.OnHold, ticket.Status);
            }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("session-123")]
    public void InterruptedRequiresSessionReference(string? session)
    {
        using var fixture = new Fixture(sqlite);
        var id = fixture.Register("resume");
        fixture.Move(id, TicketStatus.Ready, TicketStatus.InProgress, TicketStatus.Interrupted);
        var before = fixture.Events.GetAll().Count;
        var result = fixture.Service.Transition(id, TicketStatus.InProgress, Actor, sessionRef: session);
        Assert.Equal(!string.IsNullOrWhiteSpace(session), result.Success);
        Assert.Equal(before + (result.Success ? 1 : 0), fixture.Events.GetAll().Count);
        if (result.Success) Assert.Equal(session, fixture.Events.GetAll()[^1].SessionRef);
    }

    [Fact]
    public void T_DOM03_AllBlockingPredecessorsMustBeAccepted()
    {
        using var f = new Fixture(sqlite);
        var result = f.Service.RegisterTickets([new("later", "later"), new("first", "first"), new("second", "second")],
            [new("later", "first", RelationKind.Blocks), new("later", "second", RelationKind.Blocks)], Actor);
        Assert.True(result.Success, result.Error);
        var ids = result.Value!.Select(t => t.Id).ToArray();
        Assert.False(f.Service.Transition(ids[0], TicketStatus.Ready, Actor).Success);
        f.Accept(ids[1]);
        Assert.False(f.Service.Transition(ids[0], TicketStatus.Ready, Actor).Success);
        f.Accept(ids[2]);
        Assert.True(f.Service.Transition(ids[0], TicketStatus.Ready, Actor).Success);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void T_DOM04_CyclicBatchesHaveNoPersistedEffects(int length)
    {
        using var f = new Fixture(sqlite);
        var existing = f.Register("existing");
        var events = f.Events.GetAll().Count;
        var requests = Enumerable.Range(0, length).Select(i => new TicketRegistration($"n{i}", $"node {i}")).ToArray();
        var relations = Enumerable.Range(0, length).Select(i => new TicketRelationRequest($"n{i}", $"n{(i + 1) % length}", RelationKind.Blocks)).ToList();
        // A valid change to an existing ticket must also roll back.
        relations.Insert(0, new(existing.Value, "n0", RelationKind.Relates));
        var result = f.Service.RegisterTickets(requests, relations, Actor);
        Assert.False(result.Success);
        Assert.Single(f.Repository.GetAll());
        Assert.Empty(f.Repository.Get(existing)!.Relations);
        Assert.Equal(events, f.Events.GetAll().Count);
    }

    [Fact]
    public void CyclesAcrossExistingAndNewTicketsAreRejected()
    {
        using var f = new Fixture(sqlite);
        var a = f.Register("a");
        var result = f.Service.RegisterTickets([new("b", "b")],
            [new(a.Value, "b", RelationKind.Blocks), new("b", a.Value, RelationKind.Blocks)], Actor);
        Assert.False(result.Success);
        Assert.Single(f.Repository.GetAll());
        Assert.Single(f.Events.GetAll());
    }

    [Fact]
    public async Task T_DOM05_ConcurrentIssuanceAndRegistrationAreUnique()
    {
        var issuer = new InMemoryTicketNumberIssuer();
        var issued = await Task.WhenAll(Enumerable.Range(0, 500).Select(_ => Task.Run(() => issuer.Next("KKT-"))));
        Assert.Equal(500, issued.Distinct().Count());
        using var f = new Fixture(sqlite);
        var results = await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(() => f.Service.RegisterTicket($"ticket {i}", Actor))));
        Assert.All(results, r => Assert.True(r.Success, r.Error));
        Assert.Equal(200, results.Select(r => r.Value!.Id).Distinct().Count());
        Assert.Equal(200, f.Repository.GetAll().Count);
        Assert.Equal(200, f.Events.GetAll().Count);
    }

    [Theory]
    [InlineData(TicketStatus.InProgress, TicketStatus.Failed)]
    [InlineData(TicketStatus.New, TicketStatus.Cancelled)]
    [InlineData(TicketStatus.InReview, TicketStatus.Rejected)]
    [InlineData(TicketStatus.Ready, TicketStatus.OnHold)]
    public void ReasonIsRequired(TicketStatus from, TicketStatus to)
    {
        foreach (var reason in new string?[] { null, "", " \t" })
            Assert.ThrowsAny<ArgumentException>(() => At(from).Transition(to, Now, reason));
        using var f = new Fixture(sqlite);
        var ticket = At(from);
        f.Repository.Save(ticket);
        Assert.False(f.Service.Transition(ticket.Id, to, Actor).Success);
        Assert.Empty(f.Events.GetAll());
        Assert.Equal(from, f.Repository.Get(ticket.Id)!.Status);
        Assert.True(f.Service.Transition(ticket.Id, to, Actor, "because", isManual: true).Success);
        var ev = Assert.Single(f.Events.GetAll());
        Assert.Equal(Actor, ev.ActorId);
        Assert.Equal(Now, ev.OccurredAt);
        Assert.Equal("because", ev.Reason);
        Assert.True(ev.IsManual);
        Assert.False(ev.IsForce);
    }

    [Theory]
    [InlineData(null, "boss-id", "reason")]
    [InlineData(" ", "boss-id", "reason")]
    [InlineData("auth", null, "reason")]
    [InlineData("auth", "boss-id", null)]
    [InlineData("auth", "boss-id", " ")]
    public void ForceRequiresAllThreeApprovalFields(string? authorization, string? approver, string? reason)
    {
        using var f = new Fixture(sqlite);
        var id = f.Register("force");
        var result = f.Service.ForceTransition(id, TicketStatus.Accepted, Actor, authorization,
            approver is null ? null : new ActorId(approver), reason);
        Assert.False(result.Success);
        Assert.Equal(TicketStatus.New, f.Repository.Get(id)!.Status);
        Assert.Single(f.Events.GetAll());
        Assert.Empty(f.Forces.GetAll());
    }

    [Fact]
    public void ForceRecordsApprovalExecutorReasonAndManualFlag()
    {
        using var f = new Fixture(sqlite);
        var id = f.Register("force");
        Assert.False(f.Service.Transition(id, TicketStatus.Accepted, Actor).Success);
        Assert.True(f.Service.ForceTransition(id, TicketStatus.Accepted, Actor, "approval-ref", Boss, "approved", true).Success);
        var ev = f.Events.GetAll()[^1];
        Assert.Equal(TicketEventKind.ForceApplied, ev.EventKind);
        Assert.True(ev.IsForce);
        Assert.True(ev.IsManual);
        Assert.Equal("approval-ref", ev.AuthorizationRef);
        Assert.Equal(Boss, ev.ApprovedBy);
        Assert.Equal(Actor, ev.ActorId);
        Assert.Equal(Now, ev.OccurredAt);
        Assert.Equal(TicketStatus.New, ev.From);
        Assert.Equal(TicketStatus.Accepted, ev.To);
        var operation = Assert.Single(f.Forces.GetAll());
        Assert.Equal(Boss, operation.ApprovedBy);
        Assert.Equal(Actor, operation.ExecutedBy);
        Assert.Equal("approved", operation.Reason);
        Assert.Equal(ev.OccurredAt, operation.ExecutedAt);
    }

    [Fact]
    public void AddRelationRejectsCyclesAndUnknownEndpointsWithoutEvents()
    {
        using var f = new Fixture(sqlite);
        var a = f.Register("a");
        var b = f.Register("b");
        var c = f.Register("c");
        Assert.True(f.Service.AddRelation(a, b, RelationKind.Blocks, Actor).Success);
        Assert.True(f.Service.AddRelation(b, c, RelationKind.Blocks, Actor).Success);
        var before = f.Events.GetAll().Count;
        Assert.False(f.Service.AddRelation(c, a, RelationKind.Blocks, Actor).Success);
        Assert.False(f.Service.AddRelation(a, a, RelationKind.Blocks, Actor).Success);
        Assert.False(f.Service.AddRelation(a, new("KKT-9999"), RelationKind.Relates, Actor).Success);
        Assert.Equal(before, f.Events.GetAll().Count);
        Assert.Empty(f.Repository.Get(c)!.Relations);
        Assert.True(f.Service.AddRelation(c, a, RelationKind.RequiresInfo, Actor).Success);
        Assert.True(f.Service.AddRelation(c, a, RelationKind.Relates, Actor).Success);
        Assert.False(f.Service.AddRelation(c, a, RelationKind.Relates, Actor).Success);
    }

    [Fact]
    public void RelationRemovalRoundTripsAndInvalidEditsPreserveState()
    {
        using var f = new Fixture(sqlite);
        var a = f.Register("dependent");
        var b = f.Register("blocker");
        var initial = f.Repository.Get(a)!;
        Assert.True(f.Service.AddRelation(a, b, RelationKind.Blocks, Actor).Success);
        Assert.False(f.Service.Ready(a, Actor).Success);
        var before = f.Events.GetAll().Count;
        var cycle = f.Service.AddRelation(b, a, RelationKind.Blocks, Actor);
        Assert.False(cycle.Success);
        Assert.Contains(a.Value, cycle.Error);
        Assert.Contains(b.Value, cycle.Error);
        Assert.False(f.Service.RemoveRelation(b, a, RelationKind.Blocks, Actor).Success);
        Assert.False(f.Service.RemoveRelation(a, new("KKT-9999"), RelationKind.Blocks, Actor).Success);
        Assert.False(f.Service.AddRelation(a, b, RelationKind.Blocks, Actor).Success);
        Assert.Equal(before, f.Events.GetAll().Count);
        Assert.Single(f.Repository.Get(a)!.Relations);
        Assert.Empty(f.Repository.Get(b)!.Relations);
        Assert.True(f.Service.RemoveRelation(a, b, RelationKind.Blocks, Actor).Success);
        Assert.Empty(f.Repository.Get(a)!.Relations);
        Assert.Equal(initial.Status, f.Repository.Get(a)!.Status);
        Assert.Equal(2, f.Events.GetAll().Count(e => e.EventKind == TicketEventKind.RelationAdded));
        Assert.Equal(2, f.Events.GetAll().Count(e => e.EventKind == TicketEventKind.RelationRemoved));
        Assert.True(f.Service.Ready(a, Actor).Success);
    }

    [Fact]
    public void InvalidBatchDoesNotSaveEarlierValidTickets()
    {
        using var f = new Fixture(sqlite);
        Assert.False(f.Service.RegisterTickets([new("valid", "title"), new("invalid", " ")], [], Actor).Success);
        Assert.False(f.Service.RegisterTickets([new("same", "one"), new("same", "two")], [], Actor).Success);
        Assert.False(f.Service.RegisterTickets([new("valid", "title")], [new("valid", "missing", RelationKind.Blocks)], Actor).Success);
        Assert.False(f.Service.RegisterTicket("", Actor).Success);
        Assert.False(f.Service.RegisterTicket("title", default).Success);
        Assert.Empty(f.Repository.GetAll());
        Assert.Empty(f.Events.GetAll());
    }

    [Fact]
    public void RepositoryAndStoreReadsAreIndependentSnapshots()
    {
        using var f = new Fixture(sqlite);
        var id = f.Register("snapshot");
        var first = f.Repository.Get(id)!;
        first.Transition(TicketStatus.Ready, Now);
        Assert.Equal(TicketStatus.New, f.Repository.Get(id)!.Status);
        var snapshot = f.Events.GetAll();
        f.Move(id, TicketStatus.Ready);
        Assert.Single(snapshot);
        Assert.Equal(2, f.Events.GetAll().Count);
        Assert.Throws<NotSupportedException>(() => ((IList<TicketEvent>)snapshot).Clear());
    }

    [Theory]
    [InlineData("")]
    [InlineData("KKT-")]
    [InlineData("KKT-0000")]
    [InlineData("KKT-abc")]
    [InlineData("-0001")]
    [InlineData("KKT-0001\n")]
    public void TicketIdsRejectInvalidFormats(string value) => Assert.Throws<ArgumentException>(() => new TicketId(value));

    [Theory]
    [InlineData("KKT-0")]
    [InlineData("")]
    [InlineData("KKT")]
    [InlineData("KKT-\n")]
    public void NumberIssuerRejectsPrefixesContainingSequenceDigits(string prefix) =>
        Assert.Throws<ArgumentException>(() => new InMemoryTicketNumberIssuer().Next(prefix));

    [Fact]
    public void DiUsesSingletonsAndRespectsReplacementPorts()
    {
        var services = new ServiceCollection();
        var issuer = new InMemoryTicketNumberIssuer();
        services.AddSingleton<ITicketNumberIssuer>(issuer);
        services.AddTicketing("TEST_1-");
        using var provider = services.BuildServiceProvider();
        Assert.Same(issuer, provider.GetRequiredService<ITicketNumberIssuer>());
        Assert.Same(provider.GetRequiredService<TicketingService>(), provider.GetRequiredService<TicketingService>());
        Assert.Equal("TEST_1-0001", provider.GetRequiredService<TicketingService>().RegisterTicket("title", Actor).Value!.Id.Value);
    }

    [Fact]
    public void RejectedTicketCanResumeOnlyWithExplicitRecordedSessionReference()
    {
        var ticket = At(TicketStatus.Rejected);
        Assert.Equal(TransitionPermission.ResumeRequired, TicketTransitions.GetPermission(TicketStatus.Rejected, TicketStatus.InProgress));
        Assert.Throws<InvalidOperationException>(() => ticket.Transition(TicketStatus.InProgress, Now));
        ticket.Transition(TicketStatus.InProgress, Now, sessionRef: "recorded-session");
        Assert.Equal(TicketStatus.InProgress, ticket.Status);
    }

    private static Ticket At(TicketStatus status)
    {
        var ticket = new Ticket(new("KKT-9999"), "test", TicketKind.Implement, Now);
        TicketStatus[] route = status switch
        {
            TicketStatus.New => [],
            TicketStatus.Ready => [TicketStatus.Ready],
            TicketStatus.Cancelled => [TicketStatus.Cancelled],
            TicketStatus.OnHold => [TicketStatus.Ready, TicketStatus.OnHold],
            TicketStatus.InProgress => [TicketStatus.Ready, TicketStatus.InProgress],
            TicketStatus.Interrupted => [TicketStatus.Ready, TicketStatus.InProgress, TicketStatus.Interrupted],
            TicketStatus.Failed => [TicketStatus.Ready, TicketStatus.InProgress, TicketStatus.Failed],
            TicketStatus.Processed => [TicketStatus.Ready, TicketStatus.InProgress, TicketStatus.Processed],
            TicketStatus.InReview => [TicketStatus.Ready, TicketStatus.InProgress, TicketStatus.Processed, TicketStatus.InReview],
            TicketStatus.Accepted => [TicketStatus.Ready, TicketStatus.InProgress, TicketStatus.Processed, TicketStatus.InReview, TicketStatus.Accepted],
            TicketStatus.Rejected => [TicketStatus.Ready, TicketStatus.InProgress, TicketStatus.Processed, TicketStatus.InReview, TicketStatus.Rejected],
            _ => throw new ArgumentOutOfRangeException(nameof(status))
        };
        foreach (var next in route) ticket.Transition(next, Now, "setup");
        return ticket;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider provider;
        public TicketingService Service { get; }
        public ITicketRepository Repository { get; }
        public ITicketEventStore Events { get; }
        public IForceOperationStore Forces { get; }
        private readonly string? directory;
        public Fixture(bool sqlite)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IClock>(new FixedClock());
            services.AddSingleton(new EnvelopeStamper(() => Now.ToUnixTimeSeconds()));
            if (sqlite)
            {
                directory = Path.Combine(Path.GetTempPath(), "kkt0105-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                services.AddTicketingSqlite($"Data Source={Path.Combine(directory, "tickets.db")};Pooling=False");
            }
            else services.AddTicketing();
            provider = services.BuildServiceProvider();
            Service = provider.GetRequiredService<TicketingService>();
            Repository = provider.GetRequiredService<ITicketRepository>();
            Events = provider.GetRequiredService<ITicketEventStore>();
            Forces = provider.GetRequiredService<IForceOperationStore>();
        }
        public TicketId Register(string title)
        {
            var result = Service.RegisterTicket(title, Actor);
            Assert.True(result.Success, result.Error);
            return result.Value!.Id;
        }
        public void Move(TicketId id, params TicketStatus[] statuses)
        {
            foreach (var status in statuses)
            {
                var result = Service.Transition(id, status, Actor, "reason");
                Assert.True(result.Success, result.Error);
            }
        }
        public void Accept(TicketId id) => Move(id, TicketStatus.Ready, TicketStatus.InProgress, TicketStatus.Processed, TicketStatus.InReview, TicketStatus.Accepted);
        public void Dispose()
        {
            provider.Dispose();
            if (directory is not null) Directory.Delete(directory, true);
        }
    }
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
        public long UnixTimeSeconds => Now.ToUnixTimeSeconds();
    }
}
