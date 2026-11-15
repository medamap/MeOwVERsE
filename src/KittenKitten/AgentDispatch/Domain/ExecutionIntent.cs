using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Domain;

public sealed record ExecutionIntent(string IntentId, string State, int Version, Guid ProposedAttemptId,
    Guid? AttemptId, string TicketId, string ActorId, string RequestJson, string RequestHash,
    string OwnerNonce, string? ObservedExternalId, string TicketVersion);

/// <summary>Durable control ledger. All mutations enlist in the project transaction.</summary>
public interface IExecutionIntentStore
{
    string ResolveWorkspace(string path);
    IDisposable? TryAcquire();
    T Atomic<T>(Func<T> action);
    ExecutionIntent? Get(string id);
    ExecutionIntent? ForAttempt(Guid id);
    bool Recover(DateTimeOffset now);
    ExecutionIntent Reserve(string id, TicketId ticket, ActorId actor, string cli, string operation,
        string workspace, string requestJson, string ticketVersion, string? body, string? expectedId, DateTimeOffset now);
    ExecutionIntent Change(ExecutionIntent intent, string state, DateTimeOffset now, string reason,
        string? observedId = null, Guid? attempt = null, string? actor = null, string? evidence = null, DateTimeOffset? exitObservedAt = null);
    void PrepareBaseline(ExecutionIntent intent, string baseline);
    bool LegacyUnfinished { get; }
    void RecordLegacyResolution(Guid attempt, DateTimeOffset now, string actor, string reason, string evidence);
}

public sealed record ExecutionResolution(string Kind, string Reason, string Evidence,
    bool ExecutionAbsent, int? ExitCode = null, DateTimeOffset? ProcessExitObservedAt = null);

/// <summary>Optional observation boundary for deterministic lifecycle instrumentation.</summary>
public interface IExecutionObserver
{
    Task Observe(string boundary, ExecutionIntent intent);
}
