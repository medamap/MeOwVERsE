using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Domain;

public sealed record ExecutionSession(Guid SessionId, string ExternalSessionId, TicketId TicketId,
    ActorId WorkerActorId, CliKind CliKind, string Model, DateTimeOffset StartedAt,
    string CaptureProvenance, DateTimeOffset? EndedAt = null, int? ExitCode = null, ErrorKind? ErrorKind = null,
    string? ExternalSessionPk = null, int AttemptNo = 0, long RecordedOrder = 0,
    string Operation = "unknown", string Outcome = "unknown", int? WorkerPid = null);

public interface ISessionRepository
{
    void Create(ExecutionSession session);
    bool ExternalSessionExists(string externalSessionId);
    void End(Guid sessionId, DateTimeOffset endedAt, int? exitCode, ErrorKind? errorKind, string? outcome = null);
    ExecutionSession? Get(Guid sessionId);
    IReadOnlyList<ExecutionSession> GetByTicket(TicketId ticketId);
    IReadOnlyList<ExecutionSession> GetUnfinishedByActor(ActorId actorId);
}

public interface IBaselineCapture
{
    Task<string?> CaptureAsync(string workingDirectory, CancellationToken cancellationToken = default);
}

public interface IWorkerAdapterResolver
{
    IWorkerAdapter? Resolve(CliKind cliKind);
    IWorkerAdapter? Resolve(ExecutionActor actor) => actor.CliKind is { } cli ? Resolve(cli) : null;
}

public sealed record ExecutionResult(bool Succeeded, ExecutionSession? Session, AdapterError? Error,
    Task? Completion = null, ExecutionIntent? Intent = null);
