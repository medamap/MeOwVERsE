namespace MeOwVERsE.KittenKitten.Common.Domain;

/// <summary>How an actor may be dispatched: through a process adapter, manually, or not at all.</summary>
public enum WorkerClass { Process, Manual, NonWorker }

/// <summary>Registry-owned view consumed across responsibility boundaries.</summary>
public sealed record ExecutionActor(string ActorId, CliKind? CliKind, bool CanAssign,
    int MaxConcurrency, ProbeResult? ProbeSnapshot, bool IsSystem = false, string? EndpointReference = null,
    WorkerClass WorkerClass = WorkerClass.Process);

public interface IExecutionRegistry
{
    ExecutionActor? GetExecutionActor(string actorId);
    void UpdateProbe(string actorId, ProbeResult probe);
}
