using MeOwVERsE.Global.Domain;

namespace MeOwVERsE.Global.Application;

public static class DirectionRules
{
    public static IReadOnlyList<(MessageDirection From, MessageDirection To)> Transitions { get; } =
        Array.AsReadOnly<(MessageDirection, MessageDirection)>([
            (MessageDirection.Out, MessageDirection.InnerGroup),
            (MessageDirection.Out, MessageDirection.OutGroup),
            (MessageDirection.InnerGroup, MessageDirection.In),
            (MessageDirection.OutGroup, MessageDirection.OtherGroup),
            (MessageDirection.OtherGroup, MessageDirection.InGroup),
            (MessageDirection.InGroup, MessageDirection.In)]);

    public static bool CanTransition(MessageDirection current, MessageDirection next) =>
        Transitions.Contains((current, next));

    public static bool CanTransition(MessageEnvelope envelope, MessageDirection next, MessageAddress gateway) =>
        CanTransition(envelope.Direction, next) &&
        !envelope.History.Any(h => h.Group == gateway.Group && h.Role == gateway.Role);
}

public enum RouteKind { DeliverLocal, ForwardInGroup, ForwardToGroupCore, ForwardOtherGroup, DeadLetter }
public readonly record struct RouteResult(RouteKind Kind, MessageAddress NextHop,
    MessageDirection? NextDirection = null, string? Reason = null);

public static class RoutingTable
{
    public const int Version = 1;
    public static IReadOnlyList<MessageAddress> Addresses { get; } = Array.AsReadOnly(new[]
    {
        new MessageAddress(DomainGroup.Global, DomainRole.Core),
        new MessageAddress(DomainGroup.Common, DomainRole.Common)
    }.Concat(new[] { DomainRole.Core, DomainRole.Common, DomainRole.Ticketing, DomainRole.Registry,
        DomainRole.AgentDispatch, DomainRole.Verification, DomainRole.Judgment, DomainRole.Archive,
        DomainRole.Doctor, DomainRole.Vcs }.Select(r => new MessageAddress(DomainGroup.KittenKitten, r)))
    .Concat(new[] { DomainRole.Common, DomainRole.Board, DomainRole.Consultation, DomainRole.Handoff }
        .Select(r => new MessageAddress(DomainGroup.Nyajesty, r))).ToArray());

    // Core hops for groups without a Core project are logical transport endpoints.
    public static MessageAddress GroupCore(DomainGroup group) => new(group, DomainRole.Core);
    public static RouteResult Resolve(MessageEnvelope envelope)
    {
        var e = envelope;
        if (!Enum.IsDefined(e.MessageType)) return Dead("Unknown MessageType");
        if (!Addresses.Contains(e.Source)) return Dead("Unknown source Group/Role");
        if (!Addresses.Contains(e.Destination)) return Dead("Unknown destination Group/Role");
        var sameGroup = e.SourceGroup == e.DestinationGroup;
        return e.Direction switch
        {
            MessageDirection.Inner when e.Source == e.Destination => new(RouteKind.DeliverLocal, e.Destination),
            MessageDirection.In => new(RouteKind.DeliverLocal, e.Destination),
            MessageDirection.Out when e.Source == e.Destination => new(RouteKind.DeliverLocal, e.Destination, MessageDirection.InnerGroup),
            MessageDirection.Out when sameGroup => new(RouteKind.ForwardInGroup, e.Destination, MessageDirection.InnerGroup),
            MessageDirection.Out => new(RouteKind.ForwardToGroupCore, GroupCore(e.SourceGroup), MessageDirection.OutGroup),
            MessageDirection.InnerGroup when sameGroup => new(RouteKind.DeliverLocal, e.Destination, MessageDirection.In),
            MessageDirection.OutGroup when !sameGroup => new(RouteKind.ForwardOtherGroup, GroupCore(e.DestinationGroup), MessageDirection.OtherGroup),
            MessageDirection.OtherGroup when !sameGroup => new(RouteKind.ForwardInGroup, e.Destination, MessageDirection.InGroup),
            MessageDirection.InGroup => new(RouteKind.DeliverLocal, e.Destination, MessageDirection.In),
            _ => Dead("Invalid direction for route")
        };
    }
    private static RouteResult Dead(string reason) => new(RouteKind.DeadLetter, default, Reason: reason);
}

public readonly record struct GatewayResult(bool Success, MvMessage Message, string? Reason);
public static class GatewayOperations
{
    public static GatewayResult Transition(MvMessage message, MessageAddress gateway,
        MessageDirection next, long unixTimeSeconds)
    {
        var e = message.Envelope;
        if (!DirectionRules.CanTransition(e.Direction, next)) return new(false, message, "Forbidden direction transition");
        if (!DirectionRules.CanTransition(e, next, gateway)) return new(false, message, "Gateway loop detected");
        var updated = new MessageEnvelope(e.MessageType, e.Source, e.Destination, next, e.Serial,
            e.UnixTimeSeconds, e.CorrelationId,
            e.History.Append(new GatewayHistoryEntry(gateway.Group, gateway.Role, next, unixTimeSeconds)));
        return new(true, new MvMessage(updated, message.Payload), null);
    }
}

public static class EnvelopeFilter
{
    public static bool Matches(MessageEnvelope envelope, MessageType type, MessageAddress destination) =>
        envelope.MessageType == type && envelope.Destination == destination;
}
public readonly record struct DeadLetter(MvMessage Message, string Reason);
public interface IDeadLetterSink { void Write(DeadLetter deadLetter); }
