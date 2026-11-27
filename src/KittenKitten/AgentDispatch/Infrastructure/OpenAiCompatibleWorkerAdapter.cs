using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Text-only HTTP worker. Credentials exist only in local memory and request headers.</summary>
public sealed class OpenAiCompatibleWorkerAdapter : IOpenAiCompatibleWorkerAdapter
{
    private static readonly HttpClient Transport = new(new HttpClientHandler { AllowAutoRedirect = false });
    private readonly HttpClient http;
    private readonly IApiConversationStore? store;
    private readonly IApiErrorClassifier errors;
    private readonly int networkRetries;
    private readonly TimeSpan timeout;
    private readonly AdapterError? configurationError;
    private readonly ConcurrentDictionary<string, Run> active = new(StringComparer.Ordinal);
    public ApiActorBinding? Binding { get; }
    private sealed class Run(CancellationToken token)
    {
        public CancellationTokenSource Cancellation { get; } = CancellationTokenSource.CreateLinkedTokenSource(token);
        public TaskCompletionSource<WorkerCompletion> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<WorkerCompletion> Completion => Done.Task;
    }

    public OpenAiCompatibleWorkerAdapter(ApiActorBinding? binding = null, IApiConversationStore? store = null,
        HttpClient? httpClient = null, IApiErrorClassifier? classifier = null, int networkRetries = 0,
        TimeSpan? requestTimeout = null, AdapterError? configurationError = null)
    {
        if (networkRetries is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(networkRetries));
        Binding = binding; this.store = store; http = httpClient ?? Transport;
        errors = classifier ?? new ApiErrorClassifier(); this.networkRetries = networkRetries;
        timeout = requestTimeout ?? TimeSpan.FromSeconds(100);
        if (timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(requestTimeout));
        this.configurationError = configurationError;
        if (binding is not null) { ApiEndpointConfiguration.Validate(binding.Endpoint); ArgumentNullException.ThrowIfNull(store); }
    }

    private AdapterError Unavailable => configurationError ?? Error("api_adapter_not_supported", "API adapter has no actor binding.");
    private static AdapterError Error(string code, string message) => new(code, ErrorKind.unknown, message);
    private static readonly string[] Advisory = ["Sandbox unsupported/advisory; isolation belongs to the host. API workers do not enforce the requested sandbox."];
    private string? Credential() => Binding!.Endpoint.Authentication == ApiAuthenticationMethod.None ? null :
        Environment.GetEnvironmentVariable(Binding.Endpoint.CredentialReference!);
    private bool CredentialPresent(string? credential) => Binding!.Endpoint.Authentication == ApiAuthenticationMethod.None || credential is not null;
    private string Identity => JsonSerializer.Serialize(Binding!.Endpoint);
    private static string Redact(string value, string? credential) => string.IsNullOrEmpty(credential) ? value :
        value.Replace(credential, "[redacted]", StringComparison.Ordinal);

    public async Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
        (await ProbeApiAsync(cancellationToken)).Snapshot;

    public async Task<ApiProbeResult> ProbeApiAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Binding is null)
            return new(new ProbeResult(CliKind.OpenAiCompatible, "unknown", "unsupported", [], DateTimeOffset.UtcNow,
                "API endpoint, credentials and models not observed.") { Error = Unavailable },
                ApiObservation.Unsupported, ApiObservation.Unsupported, null, null);
        var credential = Credential();
        var present = CredentialPresent(credential);
        // A response, including 401/404, establishes reachability; discovery is a separate observation.
        var response = await SendAsync(HttpMethod.Get, Binding.Endpoint.ModelsPath, null, credential, cancellationToken);
        var reachable = response.Reached ? ApiObservation.Succeeded : ApiObservation.Failed;
        string[] models = [];
        AdapterError? error = response.Error;
        if (error is null)
        {
            try
            {
                using var json = JsonDocument.Parse(response.Body!);
                models = json.RootElement.GetProperty("data").EnumerateArray()
                    .Select(m => Redact(m.GetProperty("id").GetString() ?? "", credential)).Distinct(StringComparer.Ordinal).ToArray();
                if (models.Length == 0 || models.Any(string.IsNullOrWhiteSpace)) throw new JsonException();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
            { error = Error("invalid_probe", "API model discovery returned no valid text model catalog."); models = []; }
        }
        var discovery = error is null ? ApiObservation.Succeeded : ApiObservation.Failed;
        if (!present) error = new("auth_required", ErrorKind.auth, "API credential environment variable is not set.");
        var valid = reachable == ApiObservation.Succeeded && present && discovery == ApiObservation.Succeeded;
        var summary = $"Reachability={reachable}; ModelDiscovery={discovery}; Authentication={Binding.Endpoint.Authentication}; CredentialAvailable={present}. Inference not tested.";
        return new(new ProbeResult(CliKind.OpenAiCompatible, "unknown", valid ? "valid" : "unknown", models,
            DateTimeOffset.UtcNow, summary) { Error = error }, reachable, discovery, Binding.Endpoint.Authentication, present);
    }

    public async Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Binding is null) return SpawnResult.Failed(Unavailable);
        var credential = Credential();
        if (!CredentialPresent(credential)) return SpawnResult.Failed(new("auth_required", ErrorKind.auth, "API credential environment variable is not set."));
        var conversation = new ApiConversation("kk-api-" + Guid.NewGuid().ToString("N"), Binding.ActorId,
            Binding.EndpointReference, Redact(request.Model, credential), 0,
            [new(ApiMessageRole.System, Redact(request.InstructionReference, credential)),
             new(ApiMessageRole.User, Redact(request.PromptReference, credential))]) { EndpointIdentity = Identity };
        if (conversation.Model != request.Model || string.IsNullOrWhiteSpace(request.Model))
            return SpawnResult.Failed(Error("invalid_model", "Invalid API model."));
        try { await store!.CreateAsync(conversation, cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (StorageFailure(ex)) { return SpawnResult.Failed(StoreError()); }
        return Start(conversation, conversation.Messages, credential, cancellationToken);
    }

    public async Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Binding is null) return SpawnResult.Failed(Unavailable);
        if (!FileApiConversationStore.IsValidId(request.RecordedSessionId))
            return SpawnResult.Failed(Error("invalid_session_id", "Invalid API session ID."));
        ApiConversation? conversation;
        try { conversation = await store!.GetAsync(request.RecordedSessionId, cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (StorageFailure(ex)) { return SpawnResult.Failed(StoreError()); }
        if (conversation is null) return SpawnResult.Failed(Error("api_history_missing", "Recorded API conversation does not exist."));
        if (conversation.LogicalSessionId != request.RecordedSessionId || conversation.ActorId != Binding.ActorId ||
            conversation.EndpointReference != Binding.EndpointReference || conversation.EndpointIdentity != Identity ||
            conversation.Model != request.Model || !ValidHistory(conversation))
            return SpawnResult.Failed(Error("api_history_mismatch", "API conversation identity, ownership, endpoint, model or history differs."));
        var credential = Credential();
        if (!CredentialPresent(credential)) return SpawnResult.Failed(new("auth_required", ErrorKind.auth, "API credential environment variable is not set."));
        // Unsuccessful first attempts retain system/user. A continuation replaces that pending user turn.
        var history = conversation.Messages.ToList();
        if (history[^1].Role == ApiMessageRole.User) history.RemoveAt(history.Count - 1);
        // The delivered prompt is the readable content, so the operator instruction reaches the worker.
        history.Add(new(ApiMessageRole.User, Redact(request.Prompt, credential)));
        // Redact again if credentials were rotated since the previous turn.
        history = history.Select(m => m with { Content = Redact(m.Content, credential) }).ToList();
        return Start(conversation, history, credential, cancellationToken);
    }

    private static bool ValidHistory(ApiConversation c) => c.Revision >= 0 && c.Messages is { Count: >= 2 } &&
        c.Messages[0] is { Role: ApiMessageRole.System, Content: not null } &&
        c.Messages.Skip(1).Select((m, i) => m is { Content: not null } && m.Role == (i % 2 == 0 ? ApiMessageRole.User : ApiMessageRole.Assistant)).All(v => v);

    private SpawnResult Start(ApiConversation conversation, IReadOnlyList<ApiMessage> messages, string? credential, CancellationToken token)
    {
        var run = new Run(token);
        if (!active.TryAdd(conversation.LogicalSessionId, run))
        { run.Cancellation.Dispose(); return SpawnResult.Failed(Error("session_already_running", "API session is already running.")); }
        var started = DateTimeOffset.UtcNow;
        _ = Finish();
        return new(conversation.LogicalSessionId, started, null, run.Completion)
        { InterruptOwnedRun = cancellation => InterruptRun(run, cancellation) };

        async Task Finish()
        {
            try { run.Done.TrySetResult(await Complete()); }
            catch (Exception ex) { run.Done.TrySetException(ex); }
        }

        async Task<WorkerCompletion> Complete()
        {
            try
            {
                var token = run.Cancellation.Token;
                var payload = new { model = conversation.Model,
                    messages = messages.Select(m => new { role = m.Role.ToString().ToLowerInvariant(), content = m.Content }) };
                var response = await SendAsync(HttpMethod.Post, "chat/completions", payload, credential, token);
                token.ThrowIfCancellationRequested();
                if (response.Error is { } failure) return new(null, false, failure, [], Advisory);
                string output;
                try
                {
                    using var json = JsonDocument.Parse(response.Body!);
                    var choice = json.RootElement.GetProperty("choices")[0];
                    var message = choice.GetProperty("message");
                    if (choice.GetProperty("finish_reason").GetString() != "stop" ||
                        message.GetProperty("role").GetString() != "assistant" ||
                        message.TryGetProperty("tool_calls", out _) || message.TryGetProperty("function_call", out _) ||
                        message.TryGetProperty("audio", out _) || message.GetProperty("content").ValueKind != JsonValueKind.String)
                        throw new JsonException();
                    output = Redact(message.GetProperty("content").GetString()!, credential);
                }
                catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
                { return new(null, false, Error("api_invalid_response", "API response is incomplete or outside the text-only contract."), [], Advisory); }
                token.ThrowIfCancellationRequested();
                await store!.SaveAsync(conversation with { Messages = [.. messages, new(ApiMessageRole.Assistant, output)] }, conversation.Revision, token);
                return new(0, false, null, [output], Advisory);
            }
            catch (OperationCanceledException) when (run.Cancellation.IsCancellationRequested)
            { return new(null, true, null, [], Advisory); }
            catch (Exception ex) when (StorageFailure(ex)) { return new(null, false, StoreError(), [], Advisory); }
            finally
            {
                active.TryRemove(new KeyValuePair<string, Run>(conversation.LogicalSessionId, run));
                run.Cancellation.Dispose();
            }
        }
    }

    public async Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Binding is null) return new(false, Unavailable);
        if (!active.TryGetValue(sessionRef, out var run)) return new(false, Error("session_not_running", "No running API request for this session."));
        return await InterruptRun(run, cancellationToken);
    }

    private static async Task<InterruptResult> InterruptRun(Run run, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!run.Completion.IsCompleted)
        {
            try { run.Cancellation.Cancel(); }
            catch (ObjectDisposedException) { /* Completion won the race. */ }
        }
        await run.Completion.WaitAsync(token);
        return new(true, null);
    }

    private sealed record Response(bool Reached, string? Body, AdapterError? Error);
    private async Task<Response> SendAsync(HttpMethod method, string path, object? payload, string? credential, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            Response result;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(timeout);
            try
            {
                using var request = new HttpRequestMessage(method, new Uri(Binding!.Endpoint.BaseUri, path));
                if (credential is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
                if (payload is not null) request.Content = JsonContent.Create(payload);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, deadline.Token);
                var body = await response.Content.ReadAsStringAsync(deadline.Token);
                if (response.IsSuccessStatusCode) return new(true, Redact(body, credential), null);
                string? code = null;
                try
                {
                    using var json = JsonDocument.Parse(body);
                    var error = json.RootElement.GetProperty("error");
                    if (error.TryGetProperty("code", out var value) && value.ValueKind == JsonValueKind.String) code = value.GetString();
                    else if (error.TryGetProperty("type", out value) && value.ValueKind == JsonValueKind.String) code = value.GetString();
                }
                catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
                // Provider bodies, headers and exception prose never enter evidence (even if they echo a key).
                result = new(true, null, errors.Classify(new((int)response.StatusCode, Redact(code ?? "", credential), false, false,
                    $"HTTP {(int)response.StatusCode}; response body omitted.")));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (OperationCanceledException)
            { result = new(false, null, errors.Classify(new(null, null, false, true, "API request timed out."))); }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            { result = new(false, null, errors.Classify(new(null, null, true, false, "API transport failed."))); }
            catch (FormatException)
            { return new(false, null, new("auth_required", ErrorKind.auth, "API credential cannot be used as a Bearer header.")); }
            if (result.Error?.Kind != ErrorKind.network || attempt >= networkRetries) return result;
        }
    }

    private static bool StorageFailure(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or OverflowException;
    private static AdapterError StoreError() => Error("api_conversation_store_failed", "API conversation storage failed or revision conflict occurred.");
}
