using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

public sealed class ResumeBridgeTests : IDisposable
{
    private static readonly ActorId Boss = new("boss"), Operator = new("operator");
    private readonly string path = Path.Combine(Path.GetTempPath(), "resume-bridge-" + Guid.NewGuid() + ".db");
    private readonly ServiceProvider provider;
    private TicketCommandService Commands => provider.GetRequiredService<TicketCommandService>();
    private TicketingService Ticketing => provider.GetRequiredService<TicketingService>();
    private ITicketRepository Tickets => provider.GetRequiredService<ITicketRepository>();
    private ITicketEventStore Events => provider.GetRequiredService<ITicketEventStore>();
    private ISessionRepository Sessions => provider.GetRequiredService<ISessionRepository>();

    public ResumeBridgeTests()
    {
        var services = new ServiceCollection();
        var connection = "Data Source=" + path + ";Pooling=False";
        services.AddTicketingSqlite(connection).AddRegistrySqlite(connection);
        services.AddSingleton<ISessionRepository, SqliteSessionRepository>();
        services.AddSingleton<TicketCommandService>();
        provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<RegistryService>();
        registry.RegisterActor(new(Boss, "Boss", ActorKind.Human, DateTimeOffset.UtcNow,
            state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(Operator, "Operator", ActorKind.Manual, DateTimeOffset.UtcNow,
            state: ActorState.Active));
    }

    private TicketId Ticket(TicketStatus status = TicketStatus.InProgress)
    {
        var id = Commands.Register([new("work", "bridge")], [], Operator)[0].Id;
        Assert.True(Ticketing.Transition(id, TicketStatus.Ready, Boss).Success);
        if (status == TicketStatus.InProgress)
            Assert.True(Ticketing.Transition(id, status, Boss).Success);
        return id;
    }

    private void Session(TicketId id, string? outcome = null)
    {
        var attempt = Guid.NewGuid();
        Sessions.Create(new(attempt, Guid.NewGuid().ToString(), id, Boss, CliKind.Fake,
            "fake", DateTimeOffset.UtcNow, "test"));
        if (outcome is not null)
            Sessions.End(attempt, DateTimeOffset.UtcNow, outcome == "succeeded" ? 0 : null, null, outcome);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("succeeded")]
    [InlineData("failed")]
    [InlineData("unknown")]
    public void OperatorCanBridgeWithAnyRecordedSessionState(string? outcome)
    {
        var id = Ticket(); Session(id, outcome);
        var before = Events.GetAll().Count;
        var ticket = Commands.Transition(id, TicketStatus.Interrupted, Operator, "ambiguity needs judgment", "operator-context");
        Assert.Equal(TicketStatus.Interrupted, ticket.Status);
        var changed = Assert.Single(Events.GetAll().Skip(before));
        Assert.Equal(Operator, changed.ActorId);
        Assert.Equal("ambiguity needs judgment", changed.Reason);
        Assert.Equal(TicketStatus.InProgress, changed.From);
        Assert.Equal(TicketStatus.Interrupted, changed.To);
        Assert.True(changed.IsManual);
        Assert.Equal("operator-context", changed.SessionRef);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingTicketSessionRejectsWithoutTicketOrEventChanges(bool otherTicketHasSession)
    {
        var id = Ticket();
        if (otherTicketHasSession) Session(Ticket());
        RejectUnchanged(id, TicketStatus.Interrupted, Operator);
    }

    [Theory]
    [InlineData(TicketStatus.Ready, TicketStatus.InProgress)]
    [InlineData(TicketStatus.Ready, TicketStatus.Interrupted)]
    [InlineData(TicketStatus.InProgress, TicketStatus.OnHold)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Processed)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Accepted)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Cancelled)]
    public void OtherPairsRemainBossOnlyEvenWithSession(TicketStatus from, TicketStatus to)
    {
        var id = Ticket(from); Session(id);
        RejectUnchanged(id, to, Operator);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("system:zipdekure")]
    public void UnregisteredAndSystemActorsCannotBridge(string actor)
    {
        var id = Ticket(); Session(id);
        RejectUnchanged(id, TicketStatus.Interrupted, new(actor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BossCanBridgeWithOrWithoutSession(bool hasSession)
    {
        var id = Ticket(); if (hasSession) Session(id);
        Assert.Equal(TicketStatus.Interrupted, Commands.Transition(id, TicketStatus.Interrupted, Boss, "park").Status);
    }

    [Fact]
    public void InactiveBossRetainsExistingAuthorizationFailure()
    {
        var id = Ticket(); Session(id);
        provider.GetRequiredService<RegistryService>().SetState(Boss, ActorState.Disabled);
        RejectUnchanged(id, TicketStatus.Interrupted, Boss);
    }

    [Theory]
    [InlineData(ActorState.Disabled)]
    [InlineData(ActorState.Excluded)]
    public void InactiveOperatorCannotBridgeEvenWithSession(ActorState state)
    {
        var id = Ticket(); Session(id);
        provider.GetRequiredService<RegistryService>().SetState(Operator, state);
        var before = Tickets.Get(id)!;
        var events = Events.GetAll().ToArray();
        var error = Assert.Throws<InvalidOperationException>(() =>
            Commands.Transition(id, TicketStatus.Interrupted, Operator, "park"));
        Assert.Equal("An active registered actor (boss for decisions) is required.", error.Message);
        AssertUnchanged(id, before, events);
    }

    [Theory]
    [InlineData(ActorState.Disabled, false)]
    [InlineData(ActorState.Disabled, true)]
    [InlineData(ActorState.Excluded, false)]
    [InlineData(ActorState.Excluded, true)]
    public void InactiveOperatorOutsideBridgeRetainsBossOnlyFailure(ActorState state, bool hasSession)
    {
        var id = Ticket(); if (hasSession) Session(id);
        provider.GetRequiredService<RegistryService>().SetState(Operator, state);
        RejectUnchanged(id, hasSession ? TicketStatus.OnHold : TicketStatus.Interrupted, Operator);
    }

    [Fact]
    public void BossOtherTransitionsAndAcceptanceAndCancelGatesArePreserved()
    {
        var id = Ticket(TicketStatus.Ready);
        Commands.Transition(id, TicketStatus.InProgress, Boss, "start");
        Commands.Transition(id, TicketStatus.OnHold, Boss, "wait");
        Commands.Transition(id, TicketStatus.InProgress, Boss, "continue");
        Commands.Transition(id, TicketStatus.Processed, Boss, "report");
        var before = Events.GetAll().ToArray();
        Assert.Equal("Use final acceptance.", Assert.Throws<InvalidOperationException>(() =>
            Commands.Transition(id, TicketStatus.Accepted, Boss, "accept")).Message);
        Assert.Throws<UnauthorizedAccessException>(() => Commands.Cancel(id, Operator, "cancel"));
        Assert.Equal(before, Events.GetAll());
        Assert.Equal(TicketStatus.Cancelled, Commands.Cancel(Ticket(TicketStatus.Ready), Boss, "cancel").Status);
    }

    private void RejectUnchanged(TicketId id, TicketStatus to, ActorId actor)
    {
        var before = Tickets.Get(id)!;
        var events = Events.GetAll().ToArray();
        var error = Assert.Throws<UnauthorizedAccessException>(() => Commands.Transition(id, to, actor, "park"));
        Assert.Equal("An active human boss is required.", error.Message);
        AssertUnchanged(id, before, events);
    }

    private void AssertUnchanged(TicketId id, Ticket before, TicketEvent[] events)
    {
        var after = Tickets.Get(id)!;
        Assert.Equal(before.Status, after.Status);
        Assert.Equal(before.PreviousStatus, after.PreviousStatus);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal(events, Events.GetAll());
    }

    public void Dispose()
    {
        provider.Dispose();
        File.Delete(path);
    }
}
