using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>OpenCode ACP transport. Session identity comes from session/new or session/load.</summary>
public sealed class OpenCodeWorkerAdapter(string executable = "opencode", CliErrorClassifier? classifier = null) : IWorkerAdapter, IAsyncDisposable
{
    private readonly CliErrorClassifier errors = classifier ?? new(Path.Combine(AppContext.BaseDirectory, "Infrastructure", "error-patterns.opencode.json"));
    private readonly ConcurrentDictionary<string, Run> active = new(StringComparer.Ordinal);
    private readonly HashSet<Run> pending = []; private readonly object lifecycle = new(); private bool disposed;
    private sealed class Run(Process process, string directory, string scratchDirectory, string? stagingDirectory)
    {
        public Process Process { get; } = process; public string Directory { get; } = directory;
        // The second permitted root for permission grants, and the place the worker puts temporary files.
        public string ScratchDirectory { get; } = scratchDirectory;
        // The third permitted root for permission grants: this run's staging area, and nothing else.
        public string? StagingDirectory { get; } = stagingDirectory;
        // The process id is read once at launch: the raw process is disposed when the
        // run completes, so a later read would race with that disposal.
        public int? ProcessId { get; } = TryId(process);
        public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow; public volatile bool Interrupted;
        public string? SessionId; public int NextId; public readonly SemaphoreSlim Writer = new(1, 1);
        public readonly List<string> Output = []; public readonly BoundedLineBuffer Error = new();
        // Permission rejections the adapter issued, and whether a failure is still unrecovered at the session's end.
        public int PermissionRejections; public bool FailureOpen;
        // Every permission request the policy judged, and whether a permission rejection is still unrecovered.
        public int PermissionRequests; public bool PermissionFailureOpen;
        // The distinct paths the policy refused, first seen first, capped so the evidence line stays small.
        public readonly List<string> RejectedPaths = []; public const int RejectedPathLimit = 10;
        public readonly TaskCompletionSource<SpawnResult> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<WorkerCompletion> Completion { get; set; } = null!;
        private static int? TryId(Process process)
        {
            try { return process.Id; }
            catch (InvalidOperationException) { return null; }
        }
    }

    public Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default) => Start(request.WorkingDirectory, request.Model, request.PromptReference, null, request.StagingDirectory, cancellationToken);
    public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(request.RecordedSessionId) ? Task.FromResult(SpawnResult.Failed(Failure("invalid_session_id", "Invalid recorded session ID."))) : Start(request.WorkingDirectory, request.Model, request.Prompt, request.RecordedSessionId, request.StagingDirectory, cancellationToken);

    private Task<SpawnResult> Start(string directory, string? model, string prompt, string? recordedId, string? stagingDirectory, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this); Run run;
            try { run = Launch(directory, stagingDirectory); } catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException) { return Task.FromResult(SpawnResult.Failed(ErrorMapper.FromException(ex))); }
            pending.Add(run); run.Completion = Task.Run(() => Execute(run, model, prompt, recordedId, token));
            _ = run.Completion.ContinueWith(_ => { lock (lifecycle) pending.Remove(run); }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default); return run.Ready.Task;
        }
    }
    private Run Launch(string directory, string? stagingDirectory = null, bool withScratch = true)
    {
        // The scratch area is created per run and never deleted: the OS temp area owns its cleanup.
        var scratch = WorkerScratchDirectory.For(directory);
        if (withScratch) Directory.CreateDirectory(scratch);
        // The staging area is created per run as well: it is the place the worker writes its deliverables.
        if (!string.IsNullOrWhiteSpace(stagingDirectory)) Directory.CreateDirectory(stagingDirectory);
        var info = new ProcessStartInfo(executable) { WorkingDirectory = directory, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        // The worker shell inherits the scratch location, so temporary files go to a permitted root.
        info.Environment[WorkerScratchDirectory.EnvironmentVariable] = Path.GetFullPath(scratch);
        // The worker shell inherits the staging location too, so its deliverables go to a permitted root.
        if (!string.IsNullOrWhiteSpace(stagingDirectory))
            info.Environment[WorkerStagingDirectory.EnvironmentVariable] = Path.GetFullPath(stagingDirectory);
        // OpenCode has no sandbox switch; host isolation is authoritative.
        info.ArgumentList.Add("acp"); var process = new Process { StartInfo = info }; try { process.Start(); return new Run(process, directory, scratch, stagingDirectory); } catch { process.Dispose(); throw; }
    }

    private async Task<WorkerCompletion> Execute(Run run, string? model, string prompt, string? recordedId, CancellationToken token)
    {
        using var cancellation = token.Register(() => Kill(run)); var stderr = DrainError(run); AdapterError? error = null; int? exitCode = null; string? registered = null;
        try
        {
            await Initialize(run); var session = await Call(run, recordedId is null ? "session/new" : "session/load", recordedId is null ? new { cwd = run.Directory, mcpServers = Array.Empty<object>() } : (object)new { sessionId = recordedId, cwd = run.Directory, mcpServers = Array.Empty<object>() }, recordedId is null ? "acp_rpc_error" : "session_load_failed");
            if (recordedId is null)
            {
                run.SessionId = Text(session, "sessionId");
                if (string.IsNullOrWhiteSpace(run.SessionId)) throw new FrameworkErrorException(Failure("invalid_session_id", "Missing ACP session ID."));
            }
            else
            {
                if (session.TryGetProperty("sessionId", out var responseId) && (responseId.ValueKind != JsonValueKind.String || !string.Equals(responseId.GetString(), recordedId, StringComparison.Ordinal))) throw new FrameworkErrorException(Failure("invalid_session_id", "ACP session ID does not match the recorded session ID."));
                run.SessionId = recordedId;
            }
            var catalog = Catalog(session);
            if (model is { Length: > 0 })
            {
                if (!catalog.Models.Contains(model, StringComparer.Ordinal)) throw new FrameworkErrorException(new AdapterError("model_unavailable", ErrorKind.model_unavailable, "Requested model is absent from the ACP catalog."));
                if (model != catalog.Current)
                {
                    // A loaded session must end up on the requested model. When the transport offers
                    // no model setting, the resume fails explicitly instead of running on the old model.
                    var switched = await Call(run, "session/set_config_option", new { sessionId = run.SessionId, configId = "model", value = model }, "model_selection_failed");
                    if (Catalog(switched).Current != model) throw new FrameworkErrorException(Failure("model_selection_failed", "OpenCode did not apply the requested model."));
                }
            }
            if (!active.TryAdd(run.SessionId, run)) throw new FrameworkErrorException(Failure("session_already_running", "Session already has a running process.")); registered = run.SessionId;
            run.Ready.TrySetResult(new SpawnResult(run.SessionId, run.StartedAt, null, run.Completion) { InterruptOwnedRun = t => InterruptRun(run, t), ProcessId = run.ProcessId });
            var response = await Call(run, "session/prompt", new { sessionId = run.SessionId, prompt = new[] { new { type = "text", text = prompt } } });
            OutputLine(run, JsonSerializer.Serialize(new { stopReason = Text(response, "stopReason"), usage = response.TryGetProperty("usage", out var u) ? u : (JsonElement?)null }));
            var reason = Text(response, "stopReason") ?? "unknown";
            if (reason == "end_turn")
            {
                // A turn that ends right after a failed tool call or a rejected permission is not a finished job.
                // A permission rejection the policy issued gets its own code: the run ended without ever recovering it.
                if (run.PermissionFailureOpen && !run.Interrupted) { exitCode = null; error = Failure("worker_stopped_after_permission_rejection", "The worker session ended with an unrecovered permission rejection and no subsequent successful tool call."); }
                else if (run.FailureOpen && !run.Interrupted) { exitCode = null; error = Failure("worker_stopped_after_failure", "The worker session ended immediately after a failed tool call or a rejected permission request, with no recovery."); }
                else exitCode = 0;
            }
            else if (!(reason == "cancelled" && run.Interrupted)) error = Failure("acp_stop_" + reason, "ACP prompt stopped: " + reason);
        }
        catch (Exception ex) when (ex is FrameworkErrorException or IOException or JsonException or InvalidOperationException or Win32Exception) { error = run.Interrupted ? null : ErrorMapper.FromException(ex); }
        finally
        {
            await Close(run); await stderr; if (registered is not null) active.TryRemove(new KeyValuePair<string, Run>(registered, run));
            if (!run.Interrupted && error is null && run.Process.HasExited && run.Process.ExitCode != 0)
            {
                var classified = errors.Classify(run.Process.ExitCode, run.Output, run.Error.Lines);
                // A quota exhaustion and an authentication failure each get their own completion code.
                error = classified is null ? null : classified with { Code = DedicatedCode(classified.Kind) };
            }
            run.Process.Dispose(); run.Writer.Dispose(); if (token.IsCancellationRequested) run.Ready.TrySetCanceled(token); else run.Ready.TrySetResult(SpawnResult.Failed(error ?? Failure("missing_session_id", "No confirmed session ID was received.")));
        }
        token.ThrowIfCancellationRequested();
        // The classification evidence is recorded for every failed run, whichever completion code won.
        if (error is not null || exitCode != 0) EmitErrorFacts(run, errors.Match(exitCode ?? 1, run.Output, run.Error.Lines, true));
        // Every completed run states the facts a downstream audit needs to tell a finished job from an abandoned one.
        OutputLine(run, JsonSerializer.Serialize(new { run_facts = new { permission_requests = run.PermissionRequests, permission_rejections = run.PermissionRejections, rejected_paths = run.RejectedPaths.ToArray(), ended_after_failure = run.FailureOpen, ended_after_permission_rejection = run.PermissionFailureOpen } }));
        return new WorkerCompletion(exitCode, run.Interrupted, error, run.Output.AsReadOnly(), run.Error.Lines);
    }

    /// <summary>The completion code a classified failure carries; every other kind stays generic.</summary>
    internal static string DedicatedCode(ErrorKind kind) => kind switch
    {
        ErrorKind.quota => "worker_stopped_after_quota",
        ErrorKind.auth => "auth_required",
        _ => "cli_failed"
    };

    /// <summary>Records the matched signature, its surface and its kind as one line of session output.</summary>
    private static void EmitErrorFacts(Run run, CliErrorClassifier.Evidence? evidence)
    {
        if (evidence is null) return;
        OutputLine(run, JsonSerializer.Serialize(new { error_facts = new { kind = evidence.Kind.ToString(), pattern = evidence.Pattern, surface = evidence.Surface } }));
    }
    private static Task<JsonElement> Initialize(Run run) => Call(run, "initialize", new { protocolVersion = 1, clientInfo = new { name = "meowverse-kittenkitten", version = "1.0" }, clientCapabilities = new { fs = new { readTextFile = false, writeTextFile = false }, terminal = false } });
    private static async Task Send(Run run, object message) { await run.Writer.WaitAsync(); try { await run.Process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message)); await run.Process.StandardInput.FlushAsync(); } finally { run.Writer.Release(); } }
    private static async Task<JsonElement> Call(Run run, string method, object parameters, string errorCode = "acp_rpc_error", CancellationToken token = default)
    {
        var id = ++run.NextId; await Send(run, new { jsonrpc = "2.0", id, method, @params = parameters });
        while (await run.Process.StandardOutput.ReadLineAsync(token) is { } line)
        {
            if (!TryParse(line, out var message)) { run.Output.Add(line); continue; }
            if (message.TryGetProperty("method", out var incoming)) { await Handle(run, message, incoming.GetString()); continue; }
            if (!message.TryGetProperty("id", out var responseId) || responseId.ValueKind != JsonValueKind.Number || responseId.GetInt32() != id) continue;
            if (message.TryGetProperty("error", out var rpc))
            {
                var detail = Text(rpc, "message") ?? rpc.ToString(); if (method == "session/set_config_option" && detail.Contains("model not found", StringComparison.OrdinalIgnoreCase)) throw new FrameworkErrorException(new AdapterError("model_unavailable", ErrorKind.model_unavailable, "Requested model is unavailable.", rpc.ToString()));
                // A transport without a model setting cannot land a requested model on a loaded session.
                if (method == "session/set_config_option" && IsMethodUnknown(rpc, detail)) throw new FrameworkErrorException(Failure("resume_model_unsupported", "The ACP transport offers no way to change the model of a loaded session.", rpc.ToString()));
                throw new FrameworkErrorException(Failure(errorCode, "ACP request failed: " + method, rpc.ToString()));
            }
            return message.GetProperty("result").Clone();
        }
        throw new FrameworkErrorException(Failure("acp_rpc_error", "ACP server exited before responding.", string.Join('\n', run.Error.Lines)));
    }
    private static async Task Handle(Run run, JsonElement message, string? method)
    {
        if (message.TryGetProperty("id", out var id) && method == "session/request_permission")
        {
            var p = message.GetProperty("params"); var decision = OpenCodePermissionPolicy.Decide(p.GetProperty("toolCall"), p.GetProperty("options"), run.Directory, run.ScratchDirectory, run.StagingDirectory); OutputLine(run, decision.LogLine);
            // Every request the policy judged is counted, granted or refused.
            run.PermissionRequests++;
            // A decision that grants nothing is a rejection: the policy picked a reject option, or no option was selected.
            var rejected = decision.Rejected; if (rejected) { run.PermissionRejections++; run.FailureOpen = true; run.PermissionFailureOpen = true; foreach (var path in decision.Paths) if (run.RejectedPaths.Count < Run.RejectedPathLimit && !run.RejectedPaths.Contains(path, StringComparer.Ordinal)) run.RejectedPaths.Add(path); }
            object outcome = decision.OptionId is { } option ? new { outcome = "selected", optionId = option } : new { outcome = "cancelled" }; await Send(run, new { jsonrpc = "2.0", id = id.Clone(), result = new { outcome } });
        }
        else if (method == "session/update")
        {
            var update = message.GetProperty("params").GetProperty("update");
            if (Text(update, "sessionUpdate") == "agent_message_chunk" && update.TryGetProperty("content", out var content) && Text(content, "type") == "text")
            {
                var text = Text(content, "text") ?? ""; OutputLine(run, text);
                // A delivered agent message is evidence that the session moved on past a failure.
                // It says nothing about a refused permission: only a successful tool call recovers that.
                if (text.Length > 0) run.FailureOpen = false;
            }
            else if (Text(update, "sessionUpdate") is "tool_call" or "tool_call_update")
            {
                OutputLine(run, "[tool] " + (Text(update, "title") ?? ""));
                var status = Text(update, "status");
                // A failed tool call does not recover a refused permission; a completed one does.
                if (status == "failed") run.FailureOpen = true;
                else if (status == "completed") { run.FailureOpen = false; run.PermissionFailureOpen = false; }
            }
        }
        else if (message.TryGetProperty("id", out var unknownId)) await Send(run, new { jsonrpc = "2.0", id = unknownId.Clone(), error = new { code = -32601, message = "Method not found" } });
    }
    private static void OutputLine(Run run, string line) => run.Output.Add(line);
    private static bool TryParse(string line, out JsonElement element) { try { using var d = JsonDocument.Parse(line); element = d.RootElement.Clone(); return true; } catch (JsonException) { element = default; return false; } }
    private static string? Text(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static (string[] Models, string Current) Catalog(JsonElement session)
    {
        if (!session.TryGetProperty("configOptions", out var options) || options.ValueKind != JsonValueKind.Array) throw new FrameworkErrorException(Failure("invalid_model_catalog", "Missing or invalid ACP model catalog."));
        foreach (var option in options.EnumerateArray()) if (Text(option, "id") == "model")
        {
            if (Text(option, "currentValue") is not { Length: > 0 } current || !option.TryGetProperty("options", out var values) || values.ValueKind != JsonValueKind.Array) break;
            var models = new List<string>(); foreach (var value in values.EnumerateArray()) if (Text(value, "value") is { Length: > 0 } id) models.Add(id); else throw new FrameworkErrorException(Failure("invalid_model_catalog", "Invalid ACP model catalog entry.")); return (models.ToArray(), current);
        }
        throw new FrameworkErrorException(Failure("invalid_model_catalog", "Missing or invalid ACP model configOption."));
    }
    private static AdapterError Failure(string code, string message, object? details = null) => new(code, ErrorKind.unknown, message, details);
    /// <summary>The peer answered that it does not implement the requested method.</summary>
    private static bool IsMethodUnknown(JsonElement rpc, string detail) =>
        (rpc.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number && code.GetInt32() == -32601) ||
        detail.Contains("Method not found", StringComparison.OrdinalIgnoreCase);
    private static async Task DrainError(Run run) { while (await run.Process.StandardError.ReadLineAsync() is { } line) run.Error.Add(line); }
    private static async Task Close(Run run)
    {
        try { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1)); if (!run.Process.HasExited && run.SessionId is not null) await Call(run, "session/close", new { sessionId = run.SessionId }, token: timeout.Token); run.Process.StandardInput.Close(); await run.Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or OperationCanceledException or FrameworkErrorException or JsonException) { } finally { Kill(run); try { await run.Process.WaitForExitAsync(); } catch (InvalidOperationException) { } }
    }
    public async Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default) => active.TryGetValue(sessionRef, out var run) ? await InterruptRun(run, cancellationToken) : new(false, Failure("session_not_running", "No running process for this session."));
    private static async Task<InterruptResult> InterruptRun(Run run, CancellationToken token) { if (run.Completion.IsCompleted) return new(true, null); run.Interrupted = true; try { await Send(run, new { jsonrpc = "2.0", method = "session/cancel", @params = new { sessionId = run.SessionId } }); } catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { } Kill(run); await run.Completion.WaitAsync(token); return new(true, null); }
    private static void Kill(Run run) { try { if (!run.Process.HasExited) run.Process.Kill(true); } catch (InvalidOperationException) { } }

    public async Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(Path.GetTempPath(), "opencode-probe-" + Guid.NewGuid()); Directory.CreateDirectory(directory); string version = ""; string[] models = []; AdapterError? error = null; var summary = new List<string>(); Run? run = null;
        try
        {
            run = Launch(directory, withScratch: false); var stderr = DrainError(run); try
            {
                var init = await Initialize(run); if (init.TryGetProperty("agentInfo", out var agent) && agent.ValueKind == JsonValueKind.Object) version = Text(agent, "version") ?? "";
                var result = await Call(run, "session/new", new { cwd = directory, mcpServers = Array.Empty<object>() }); (models, _) = Catalog(result); summary.Add(result.ToString());
            }
            catch (Exception ex) when (ex is FrameworkErrorException or IOException or JsonException or InvalidOperationException) { error = ErrorMapper.FromException(ex); }
            await Close(run); await stderr; if (error is null && run.Process.ExitCode != 0) error = errors.Classify(run.Process.ExitCode, run.Output, run.Error.Lines);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException) { error = ErrorMapper.FromException(ex); }
        finally { if (run is not null) run.Process.Dispose(); Directory.Delete(directory, true); }
        return new ProbeResult(CliKind.OpenCode, version, error is null ? "valid" : "unknown", models, DateTimeOffset.UtcNow, string.Join('\n', summary.Concat(run?.Error.Lines ?? []))) { Error = error };
    }
    public async ValueTask DisposeAsync() { Task[] tasks; lock (lifecycle) { disposed = true; foreach (var run in pending) { run.Interrupted = true; Kill(run); } tasks = pending.Select(r => r.Completion).ToArray(); } try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { } }
}
