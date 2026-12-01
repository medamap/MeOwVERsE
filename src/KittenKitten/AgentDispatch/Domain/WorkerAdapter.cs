using MeOwVERsE.KittenKitten.Common.Domain;
using System.Text.Json.Serialization;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Domain;

public sealed record SpawnRequest(string TicketId, string InstructionReference, string WorkingDirectory,
    string Sandbox, string Model, string PromptReference, string? StagingDirectory = null);

/// <summary>A continuation of an ID already recorded by the caller; never selects a latest session.</summary>
/// <param name="PromptReference">The context reference recorded for the attempt; kept for provenance.</param>
/// <param name="PromptContent">The readable prompt delivered to the worker. When null the
/// reference itself is delivered, so a bare path never stands in for the instruction.</param>
/// <param name="StagingDirectory">The run's staging area: a third permitted root for the worker.</param>
public sealed record ResumeRequest(string RecordedSessionId, string WorkingDirectory,
    string Sandbox, string Model, string PromptReference, string? PromptContent = null,
    string? StagingDirectory = null)
{
    /// <summary>The prompt the worker actually reads.</summary>
    public string Prompt => string.IsNullOrEmpty(PromptContent) ? PromptReference : PromptContent;
}

/// <summary>Completion is separate from ID capture, so running sessions can be interrupted.</summary>
public sealed record WorkerCompletion(int? ExitCode, bool Interrupted, AdapterError? Error,
    IReadOnlyList<string> StandardOutput, IReadOnlyList<string> StandardError);

public sealed record SpawnResult(string? SessionId, DateTimeOffset? StartedAt,
    AdapterError? Error, Task<WorkerCompletion>? Completion)
{
    // Captures the exact Run; callers must never clean up by external ID after an admission failure.
    [JsonIgnore]
    public Func<CancellationToken, Task<InterruptResult>>? InterruptOwnedRun { get; init; }
    // The OS process id of the launched worker process, when the adapter started one.
    [JsonIgnore]
    public int? ProcessId { get; init; }
    public bool Succeeded => SessionId is not null && Error is null;
    public static SpawnResult Failed(AdapterError error) => new(null, null, error, null);
}

public sealed record InterruptResult(bool Succeeded, AdapterError? Error);

public interface IWorkerAdapter
{
    Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default);
    Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default);
    Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default);
    Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default);
}
