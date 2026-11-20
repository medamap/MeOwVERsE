using MessagePack;

namespace MeOwVERsE.Global.Domain;

public enum MessageType
{
    TicketRegistered, TicketTransitioned, SessionStarted, SessionEnded, ReportSubmitted,
    ReportVerified, VerdictSubmitted, VerdictReversed, ArchiveBuilt, HandoffGenerated,
    ContextRegenerated, ManualOperationPerformed, ForceOperationExecuted, DelegationGranted,
    DelegationRevoked, FailureLessonRecorded, VcsEventObserved, ProjectInitialized, TicketStalledDetected
}

[MessagePackObject]
public sealed record DelegationPayload(
    [property: Key(0)] string Id, [property: Key(1)] string Project,
    [property: Key(2)] string? Milestone, [property: Key(3)] string[] Operations,
    [property: Key(4)] string? ExpiresAt, [property: Key(5)] string? RevokedAt,
    [property: Key(6)] string? LessonId = null, [property: Key(7)] string? Lesson = null,
    [property: Key(8)] string? Importance = null);

public enum DomainGroup { Global, Common, KittenKitten, Nyajesty }
public enum DomainRole
{
    Core, Common, Ticketing, Registry, AgentDispatch, Verification, Judgment, Archive,
    Doctor, Vcs, Board, Consultation, Handoff
}
public enum MessageDirection { In, Out, Inner, InGroup, OutGroup, InnerGroup, OtherGroup }
public readonly record struct MessageAddress(DomainGroup Group, DomainRole Role);
public readonly record struct CorrelationId(Guid Value)
{
    public static CorrelationId New() => new(Guid.NewGuid());
    public static CorrelationId Empty => new(Guid.Empty);
}
public readonly record struct GatewayHistoryEntry(
    DomainGroup Group, DomainRole Role, MessageDirection Direction, long UnixTimeSeconds);

public readonly record struct MessageEnvelope
{
    private readonly IReadOnlyList<GatewayHistoryEntry>? history;
    public MessageType MessageType { get; }
    public DomainGroup SourceGroup { get; }
    public DomainRole SourceRole { get; }
    public DomainGroup DestinationGroup { get; }
    public DomainRole DestinationRole { get; }
    public MessageDirection Direction { get; }
    public ulong Serial { get; }
    public long UnixTimeSeconds { get; }
    public CorrelationId CorrelationId { get; }
    public IReadOnlyList<GatewayHistoryEntry> History => history ?? Array.Empty<GatewayHistoryEntry>();
    public MessageAddress Source => new(SourceGroup, SourceRole);
    public MessageAddress Destination => new(DestinationGroup, DestinationRole);

    public MessageEnvelope(MessageType messageType, MessageAddress source, MessageAddress destination,
        MessageDirection direction = MessageDirection.Out, CorrelationId correlationId = default)
        : this(messageType, source, destination, direction, 0, 0, correlationId, []) { }

    internal MessageEnvelope(MessageType messageType, MessageAddress source, MessageAddress destination,
        MessageDirection direction, ulong serial, long unixTimeSeconds, CorrelationId correlationId,
        IEnumerable<GatewayHistoryEntry> history)
    {
        MessageType = messageType;
        SourceGroup = source.Group;
        SourceRole = source.Role;
        DestinationGroup = destination.Group;
        DestinationRole = destination.Role;
        Direction = direction;
        Serial = serial;
        UnixTimeSeconds = unixTimeSeconds;
        CorrelationId = correlationId;
        this.history = Array.AsReadOnly(history.ToArray());
    }
}

public readonly record struct MvMessage(MessageEnvelope Envelope, ReadOnlyMemory<byte> Payload);

[MessagePackObject]
public sealed record TicketRegisteredPayload(
    [property: Key(0)] string TicketId, [property: Key(1)] string Kind,
    [property: Key(2)] string Title, [property: Key(3)] string RegisteredBy);
[MessagePackObject]
public sealed record TicketTransitionedPayload(
    [property: Key(0)] string TicketId, [property: Key(1)] string OldStatus,
    [property: Key(2)] string NewStatus, [property: Key(3)] string PerformedBy,
    [property: Key(4)] string? Reason = null);
[MessagePackObject]
public sealed record ManualOperationPerformedPayload(
    [property: Key(0)] string Target, [property: Key(1)] string Operation,
    [property: Key(2)] string PerformedBy);
