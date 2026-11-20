namespace MeOwVERsE.KittenKitten.Common.Domain;

/// <summary>Registry-owned view consumed across responsibility boundaries.</summary>
public sealed record ExecutionActor(string ActorId, CliKind? CliKind, bool CanAssign,
    int MaxConcurrency, ProbeResult? ProbeSnapshot, bool IsSystem = false, string? EndpointReference = null);

public interface IExecutionRegistry
{
    ExecutionActor? GetExecutionActor(string actorId);
    void UpdateProbe(string actorId, ProbeResult probe);
}
