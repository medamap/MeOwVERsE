using MeOwVERsE.KittenKitten.Common.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Domain;

public enum ApiAuthenticationMethod { None, BearerApiKey }

/// <summary>
/// Non-secret configuration. BaseUri includes any API prefix (e.g. /v1/), without
/// user info, query, fragment or credentials. ModelsPath is relative to BaseUri.
/// CredentialReference is an opaque external Secure Vault reference, never a key.
/// None supports local servers without authentication. BearerApiKey requires a reference.
/// No credential value may enter DTOs, Registry, session storage, evidence or logs.
/// </summary>
public sealed record ApiEndpoint(Uri BaseUri, ApiAuthenticationMethod Authentication,
    string? CredentialReference, string ModelsPath = "models");

/// <summary>
/// ActorId is an opaque Registry actor ID, avoiding a sibling-context dependency.
/// Registry ActorKind.Api uses CliKind.OpenAiCompatible; ExecutablePath holds a
/// non-secret endpoint configuration reference. CostTier is operator-supplied,
/// never inferred from a local URL. MaxConcurrency is enforced by the supervisor.
/// A bound adapter must use this actor's endpoint; another actor must not inherit it.
/// </summary>
public sealed record ApiActorBinding(string ActorId, string EndpointReference, ApiEndpoint Endpoint);

public enum ApiObservation { NotObserved, Succeeded, Failed, Unsupported }

/// <summary>
/// Reachability and /models discovery are separate observations. CredentialAvailable
/// observes only vault-entry presence, not key validity, balance or inference rights.
/// Snapshot uses the shared six-field JSON shape; version is observed or "unknown".
/// authStatus="valid" means reachability plus credential presence (or explicit None),
/// and never successful inference. Failed/unsupported probes must not grant activation.
/// Models must come from discovery, never constants; unsupported discovery fails closed.
/// Snapshot.RawSummary retains a sanitized summary of these observations for Registry.
/// </summary>
public sealed record ApiProbeResult(ProbeResult Snapshot, ApiObservation Reachability,
    ApiObservation ModelDiscovery, ApiAuthenticationMethod? Authentication, bool? CredentialAvailable);

public enum ApiMessageRole { System, User, Assistant }
public sealed record ApiMessage(ApiMessageRole Role, string Content);

/// <summary>
/// The adapter issues kk-api- + a new nonempty Guid in N format BEFORE its first API
/// request. The ID is authoritative, not inferred from response text or a provider ID.
/// Store creation must succeed before sending; failure returns SpawnResult.Failed,
/// with no request. Successful SpawnResult carries exactly this LogicalSessionId,
/// StartedAt and Completion. Response failures after capture belong to Completion.
/// Model is exact (no fallback); endpoint and actor ownership cannot change on resume.
/// History is the ordered, complete system/user/assistant text sent on continuation.
/// Tool calls, multimodal content and remote filesystem/sandbox execution are unsupported
/// in this text-only contract. Never silently claim the requested sandbox was enforced.
/// </summary>
public sealed record ApiConversation(string LogicalSessionId, string ActorId,
    string EndpointReference, string Model, long Revision, IReadOnlyList<ApiMessage> Messages)
{
    // Non-secret endpoint identity prevents a changed configuration from redirecting a continuation.
    public string? EndpointIdentity { get; init; }
}

/// <summary>
/// Authoritative adapter-owned conversation history, separate from execution-attempt
/// rows in ISessionRepository. Implementations must be durable across process restart.
/// Create is insert-only (collision fails); Save atomically compares expectedRevision,
/// updates the complete history and increments Revision, rejecting concurrent writers.
/// Get is read-only. Resume must load and validate the exact recorded ID, actor,
/// endpoint and model BEFORE any mutation or HTTP request; missing history fails,
/// never creates a fresh conversation. Storage failures must be observable failures.
/// Interrupted/failed partial turns must not become a committed assistant message.
/// The file-backed implementation requires no database schema migration.
/// </summary>
public interface IApiConversationStore
{
    Task<ApiConversation?> GetAsync(string logicalSessionId, CancellationToken cancellationToken = default);
    Task CreateAsync(ApiConversation conversation, CancellationToken cancellationToken = default);
    Task SaveAsync(ApiConversation conversation, long expectedRevision, CancellationToken cancellationToken = default);
}

/// <summary>
/// Shared Spawn/Resume operate on a configured Binding and IApiConversationStore.
/// Logical ID generation and durable creation precede sending the first request.
/// Resume returns the same recorded ID. Interrupt cancels the local in-flight HTTP
/// request and completes with Interrupted=true; provider-side cancellation/billing
/// cessation is not guaranteed. There is no OS process or external session to kill.
/// Unknown/not-running IDs fail explicitly. ProbeAsync returns ProbeApiAsync.Snapshot.
/// An unbound adapter supports none of these operations and never sends HTTP.
/// </summary>
public interface IOpenAiCompatibleWorkerAdapter : IWorkerAdapter
{
    ApiActorBinding? Binding { get; }
    Task<ApiProbeResult> ProbeApiAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Structured error input after parsing an unsuccessful HTTP response. ApiCode is
/// the provider error.code (or error.type if code is absent), not arbitrary prose.
/// SanitizedEvidenceTail must exclude credentials and sensitive headers beforehand.
/// Timeout/transport failure can have no HTTP status; caller cancellation is an
/// interruption, never a retryable network error. No automatic model substitution.
/// Only network permits up to one configured retry; default zero. Auth never retries;
/// quota goes on_hold through the existing supervisor.
/// </summary>
public sealed record ApiFailure(int? HttpStatus, string? ApiCode,
    bool TransportFailure, bool TimedOut, string SanitizedEvidenceTail);

public interface IApiErrorClassifier
{
    AdapterError Classify(ApiFailure failure);
}
