namespace MeOwVERsE.Global.Domain;

// No payload bytes or decoded text: even a short excerpt can expose credentials.
public sealed record BoundaryTrace(long Sequence, DateTimeOffset Timestamp, MessageAddress Relay,
    MessageAddress NextHop, MessageDirection Direction, MessageAddress Source, MessageAddress Destination,
    MessageType MessageKind, ulong Serial, long EnvelopeUnixTimeSeconds, CorrelationId CorrelationId,
    int HistoryCount, int PayloadSize, string PayloadSha256);

public sealed record BoundaryTraceState(long CountEvictions, long AgeEvictions, long DroppedRecords);
public sealed record GatewayDropState(long CapacityDrops, long RetentionDrops);
