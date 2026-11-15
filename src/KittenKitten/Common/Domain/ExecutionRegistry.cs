namespace MeOwVERsE.KittenKitten.Common.Domain;

/// <summary>Registry-owned view consumed across responsibility boundaries.</summary>
public sealed record ExecutionActor(string ActorId, CliKind? CliKind, bool CanAssign,
    int MaxConcurrency, ProbeResult? ProbeSnapshot, bool IsSystem = false);

public interface IExecutionRegistry
{
    ExecutionActor? GetExecutionActor(string actorId);
    void UpdateProbe(string actorId, ProbeResult probe);
}
