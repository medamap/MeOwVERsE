using System.Text.Json.Serialization;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<ErrorKind>))]
public enum ErrorKind { auth, quota, context, model_unavailable, network, sandbox, unknown }

public sealed record AdapterError(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("kind")] ErrorKind Kind,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("details")] string Details);

public sealed record SpawnRequest(string TicketId, string InstructionReference, string WorkingDirectory,
    string Sandbox, string Model, string PromptReference);

/// <summary>A continuation of an ID already recorded by the caller; never selects a latest session.</summary>
public sealed record ResumeRequest(string RecordedSessionId, string WorkingDirectory,
    string Sandbox, string Model, string PromptReference);

/// <summary>Completion is separate from ID capture, so running sessions can be interrupted.</summary>
public sealed record WorkerCompletion(int? ExitCode, bool Interrupted, AdapterError? Error,
    IReadOnlyList<string> StandardOutput, IReadOnlyList<string> StandardError);

public sealed record SpawnResult(string? SessionId, DateTimeOffset? StartedAt,
    AdapterError? Error, Task<WorkerCompletion>? Completion)
{
    public bool Succeeded => SessionId is not null && Error is null;
    public static SpawnResult Failed(AdapterError error) => new(null, null, error, null);
}

public sealed record InterruptResult(bool Succeeded, AdapterError? Error);

/// <summary>MV5 §4.3 snapshot. Kept local to avoid a dependency on the Registry responsibility.</summary>
public sealed record ProbeResult(
    [property: JsonPropertyName("cliKind")] string CliKind,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("authStatus")] string AuthStatus,
    [property: JsonPropertyName("models")] IReadOnlyList<string> Models,
    [property: JsonPropertyName("probedAt")] DateTimeOffset ProbedAt,
    [property: JsonPropertyName("rawSummary")] string RawSummary)
{
    [JsonIgnore] public AdapterError? Error { get; init; }
}

public interface IWorkerAdapter
{
    Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default);
    Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default);
    Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default);
    Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default);
}
