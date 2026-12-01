using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Antigravity ACP transport. Identity and model selection precede prompt execution.</summary>
public sealed class AgyAcpWorkerAdapter(string executable = "agy", CliErrorClassifier? classifier = null) : IWorkerAdapter, IAsyncDisposable
{
    private readonly CliErrorClassifier errors = classifier ?? new CliErrorClassifier(
        Path.Combine(AppContext.BaseDirectory, "Infrastructure", "error-patterns.agy.json"));
    private readonly ConcurrentDictionary<string, Run> active = new(StringComparer.Ordinal);
    private readonly HashSet<Run> pending = [];
    private readonly object lifecycle = new();
    private bool disposed;

    private sealed class Run(Process process, string directory, string scratchDirectory, string? stagingDirectory)
    {
        public Process Process { get; } = process;
        // The process id is read once at launch: the raw process is disposed when the
        // run completes, so a later read would race with that disposal.
        public int? ProcessId { get; } = TryId(process);
        public string Directory { get; } = directory;
        // The second permitted root for permission grants, and the place the worker puts temporary files.
        public string ScratchDirectory { get; } = scratchDirectory;
        // The third permitted root for permission grants: this run's staging area, and nothing else.
        public string? StagingDirectory { get; } = stagingDirectory;
        public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
        public volatile bool Interrupted;
        public string? SessionId;
        public int NextId;
        public readonly SemaphoreSlim Writer = new(1, 1);
        public readonly List<string> Output = [];
        public readonly BoundedLineBuffer Error = new();
        public readonly StringBuilder Fragment = new();
        public readonly TaskCompletionSource<SpawnResult> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<WorkerCompletion> Completion { get; set; } = null!;
        private static int? TryId(Process process)
        {
            try { return process.Id; }
            catch (InvalidOperationException) { return null; }
        }
    }

    public Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default) =>
        Start(request.WorkingDirectory, request.Sandbox, request.Model, request.PromptReference, null,
            request.StagingDirectory, cancellationToken);

    public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(request.RecordedSessionId)
            ? Task.FromResult(SpawnResult.Failed(Failure("invalid_session_id", "Invalid recorded session ID.")))
            : Start(request.WorkingDirectory, request.Sandbox, request.Model, request.Prompt,
                request.RecordedSessionId, request.StagingDirectory, cancellationToken);

    private Task<SpawnResult> Start(string directory, string sandbox, string? model, string prompt,
        string? recordedId, string? stagingDirectory, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Run run;
            try { run = Launch(directory, sandbox, stagingDirectory); }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException)
            { return Task.FromResult(SpawnResult.Failed(ErrorMapper.FromException(ex))); }
            pending.Add(run);
            // Schedule after assigning Completion, so the published result always owns its task.
            run.Completion = Task.Run(() => Execute(run, model, prompt, recordedId, token), CancellationToken.None);
            _ = run.Completion.ContinueWith(_ => { lock (lifecycle) pending.Remove(run); },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return run.Ready.Task;
        }
    }

    private Run Launch(string directory, string sandbox, string? stagingDirectory = null, bool withScratch = true)
    {
        // The scratch area is created per run and never deleted: the OS temp area owns its cleanup.
        var scratch = WorkerScratchDirectory.For(directory);
        if (withScratch) Directory.CreateDirectory(scratch);
        // The staging area is created per run as well: it is the place the worker writes its deliverables.
        if (!string.IsNullOrWhiteSpace(stagingDirectory)) Directory.CreateDirectory(stagingDirectory);
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        // The worker shell inherits the scratch location, so temporary files go to a permitted root.
        info.Environment[WorkerScratchDirectory.EnvironmentVariable] = Path.GetFullPath(scratch);
        // The worker shell inherits the staging location too, so its deliverables go to a permitted root.
        if (!string.IsNullOrWhiteSpace(stagingDirectory))
            info.Environment[WorkerStagingDirectory.EnvironmentVariable] = Path.GetFullPath(stagingDirectory);
        info.ArgumentList.Add("acp");
        if (sandbox != "danger-full-access") info.ArgumentList.Add("--sandbox");
        var process = new Process { StartInfo = info };
        try { process.Start(); return new Run(process, directory, scratch, stagingDirectory); }
        catch { process.Dispose(); throw; }
    }

    private async Task<WorkerCompletion> Execute(Run run, string? model, string prompt, string? recordedId, CancellationToken token)
    {
        // Start waits on this lock until Completion has been assigned.
        lock (lifecycle) { }
        using var cancellation = token.Register(() => Kill(run));
        var stderr = DrainError(run);
        AdapterError? error = null;
        int? exitCode = null;
        string? registered = null;
        try
        {
            await Initialize(run);
            var session = await Call(run, recordedId is null ? "session/new" : "session/load",
                recordedId is null ? new { cwd = run.Directory, mcpServers = Array.Empty<object>() } :
                (object)new { sessionId = recordedId, cwd = run.Directory, mcpServers = Array.Empty<object>() },
                recordedId is null ? "acp_rpc_error" : "session_load_failed");
            run.SessionId = recordedId ?? Text(session, "sessionId");
            if (string.IsNullOrWhiteSpace(run.SessionId))
                throw new FrameworkErrorException(Failure("invalid_session_id", "Missing ACP session ID."));
            var (models, current) = Catalog(session);
            if (!string.IsNullOrEmpty(model))
            {
                if (!models.Contains(model, StringComparer.Ordinal))
                    throw new FrameworkErrorException(Failure("model_not_available", "Requested model is unavailable.", models));
                if (model != current)
                {
                    // A loaded session must end up on the requested model. When the transport offers
                    // no model setting, the resume fails explicitly instead of running on the old model.
                    // The transport returns no catalog from set_model, so the applied state is read
                    // back with session/load.
                    await Call(run, "session/set_model", new { sessionId = run.SessionId, modelId = model }, "model_selection_failed");
                    var verified = await Call(run, "session/load", new { sessionId = run.SessionId, cwd = run.Directory, mcpServers = Array.Empty<object>() }, "model_selection_failed");
                    var applied = Catalog(verified);
                    if (applied.CurrentModelId != model)
                        throw new FrameworkErrorException(Failure("model_selection_failed", "Antigravity did not apply the requested model."));
                }
            }
            if (!active.TryAdd(run.SessionId, run))
                throw new FrameworkErrorException(Failure("session_already_running", "Session already has a running process."));
            registered = run.SessionId;
            if (run.Interrupted) throw new IOException("Run disposed before prompt.");
            run.Ready.TrySetResult(new SpawnResult(run.SessionId, run.StartedAt, null, run.Completion)
                { InterruptOwnedRun = t => InterruptRun(run, t), ProcessId = run.ProcessId });
            var response = await Call(run, "session/prompt", new
            { sessionId = run.SessionId, prompt = new[] { new { type = "text", text = prompt } } });
            var reason = Text(response, "stopReason") ?? "unknown";
            if (reason == "end_turn") exitCode = 0;
            else if (!(reason == "cancelled" && run.Interrupted))
                error = Failure("acp_stop_" + reason, "ACP prompt stopped: " + reason);
        }
        catch (Exception ex) when (ex is FrameworkErrorException or IOException or JsonException or InvalidOperationException or Win32Exception)
        { error = run.Interrupted ? null : ErrorMapper.FromException(ex); }
        finally
        {
            await Close(run);
            await stderr;
            if (run.Fragment.Length > 0) run.Output.Add(run.Fragment.ToString());
            if (registered is not null) active.TryRemove(new KeyValuePair<string, Run>(registered, run));
            run.Process.Dispose();
            run.Writer.Dispose();
            if (token.IsCancellationRequested) run.Ready.TrySetCanceled(token);
            else run.Ready.TrySetResult(SpawnResult.Failed(error ?? Failure("missing_session_id", "No confirmed session ID was received.")));
        }
        token.ThrowIfCancellationRequested();
        // A server that died without an RPC error still left its reason on stderr: classify it.
        var evidence = errors.Match(exitCode ?? 1, run.Output, run.Error.Lines, true);
        if (error is not null && error.Code == "acp_rpc_error" && error.Kind == ErrorKind.unknown && evidence is not null)
        {
            // Authentication and quota exhaustion each get their own completion code.
            error = evidence.Kind == ErrorKind.auth
                ? new AdapterError("auth_required", ErrorKind.auth, "Sign in with agy acp --login.",
                    CliErrorClassifier.EvidenceTail(run.Output, run.Error.Lines))
                : new AdapterError(evidence.Kind == ErrorKind.quota ? "worker_stopped_after_quota" : "cli_failed",
                    evidence.Kind, "CLI execution or protocol failed.",
                    CliErrorClassifier.EvidenceTail(run.Output, run.Error.Lines));
        }
        // The classification evidence is recorded for every failed run, whichever completion code won.
        if (error is not null && evidence is not null) EmitErrorFacts(run, evidence);
        return new WorkerCompletion(exitCode, run.Interrupted, error, run.Output.AsReadOnly(), run.Error.Lines);
    }

    /// <summary>Records the matched signature, its surface and its kind as one line of session output.</summary>
    private static void EmitErrorFacts(Run run, CliErrorClassifier.Evidence evidence) =>
        run.Output.Add(JsonSerializer.Serialize(new { error_facts = new { kind = evidence.Kind.ToString(), pattern = evidence.Pattern, surface = evidence.Surface } }));

    private static Task<JsonElement> Initialize(Run run) => Call(run, "initialize", new
    {
        protocolVersion = 1, clientInfo = new { name = "meowverse-kittenkitten", version = "1.0" },
        clientCapabilities = new { fs = new { readTextFile = false, writeTextFile = false }, terminal = false }
    });

    private static async Task Send(Run run, object message)
    {
        await run.Writer.WaitAsync();
        try
        {
            await run.Process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message));
            await run.Process.StandardInput.FlushAsync();
        }
        finally { run.Writer.Release(); }
    }

    // Exactly one round-trip reads stdout at a time; server traffic is serviced while awaiting it.
    private static async Task<JsonElement> Call(Run run, string method, object parameters, string errorCode = "acp_rpc_error", CancellationToken token = default)
    {
        var id = ++run.NextId;
        await Send(run, new { jsonrpc = "2.0", id, method, @params = parameters });
        while (await run.Process.StandardOutput.ReadLineAsync(token) is { } line)
        {
            using var document = JsonDocument.Parse(line);
            var message = document.RootElement;
            if (message.TryGetProperty("method", out var incomingMethod))
            {
                await Handle(run, message, incomingMethod.GetString());
                continue;
            }
            if (!message.TryGetProperty("id", out var responseId) || responseId.ValueKind != JsonValueKind.Number || responseId.GetInt32() != id)
                continue;
            if (message.TryGetProperty("error", out var rpcError))
            {
                var detail = Text(rpcError, "message") ?? rpcError.ToString();
                // A transport without a model setting cannot land a requested model on a loaded session.
                if (method == "session/set_model" && IsMethodUnknown(rpcError, detail))
                    throw new FrameworkErrorException(Failure("resume_model_unsupported",
                        "The ACP transport offers no way to change the model of a loaded session.", rpcError.ToString()));
                // Authentication is the reason itself, so it outranks any operation-specific code.
                var auth = IsAuth(detail);
                throw new FrameworkErrorException(new AdapterError(auth ? "auth_required" : errorCode,
                    auth ? ErrorKind.auth : ErrorKind.unknown,
                    auth ? "Sign in with agy acp --login." : "ACP request failed: " + method, rpcError.ToString()));
            }
            return message.GetProperty("result").Clone();
        }
        throw new FrameworkErrorException(Failure("acp_rpc_error", "ACP server exited before responding.", string.Join('\n', run.Error.Lines)));
    }

    private static async Task Handle(Run run, JsonElement message, string? method)
    {
        if (message.TryGetProperty("id", out var id))
        {
            if (method == "session/request_permission")
            {
                var p = message.GetProperty("params");
                var decision = AgyPermissionPolicy.Decide(p.GetProperty("toolCall"), p.GetProperty("options"),
                    run.Directory, run.ScratchDirectory, run.StagingDirectory);
                OutputLine(run, decision.LogLine);
                object outcome = decision.OptionId is { } optionId ? new { outcome = "selected", optionId } : new { outcome = "cancelled" };
                await Send(run, new { jsonrpc = "2.0", id = id.Clone(), result = new { outcome } });
            }
            else await Send(run, new { jsonrpc = "2.0", id = id.Clone(), error = new { code = -32601, message = "Method not found" } });
        }
        else if (method == "session/update")
        {
            var update = message.GetProperty("params").GetProperty("update");
            switch (Text(update, "sessionUpdate"))
            {
                case "agent_message_chunk":
                    if (update.TryGetProperty("content", out var content) && Text(content, "type") == "text")
                    {
                        run.Fragment.Append(Text(content, "text"));
                        var text = run.Fragment.ToString();
                        var end = text.LastIndexOf('\n');
                        if (end >= 0)
                        {
                            run.Output.AddRange(text[..end].Split('\n').Select(s => s.TrimEnd('\r')));
                            run.Fragment.Clear().Append(text[(end + 1)..]);
                        }
                    }
                    break;
                case "tool_call": case "tool_call_update": OutputLine(run, "[tool] " + (Text(update, "title") ?? "")); break;
            }
        }
    }

    private static void OutputLine(Run run, string line)
    {
        if (run.Fragment.Length > 0) { run.Output.Add(run.Fragment.ToString()); run.Fragment.Clear(); }
        run.Output.Add(line);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static (string[] Models, string CurrentModelId) Catalog(JsonElement session)
    {
        if (!session.TryGetProperty("models", out var catalog) || catalog.ValueKind != JsonValueKind.Object ||
            !catalog.TryGetProperty("availableModels", out var available) || available.ValueKind != JsonValueKind.Array ||
            Text(catalog, "currentModelId") is not { Length: > 0 } current)
            throw new FrameworkErrorException(Failure("invalid_model_catalog", "Missing or invalid ACP models catalog.", session.ToString()));
        var models = new List<string>();
        foreach (var model in available.EnumerateArray())
        {
            if (model.ValueKind != JsonValueKind.Object || Text(model, "modelId") is not { Length: > 0 } id)
                throw new FrameworkErrorException(Failure("invalid_model_catalog", "Missing or invalid ACP model ID.", catalog.ToString()));
            models.Add(id);
        }
        return (models.ToArray(), current);
    }
    private static bool IsAuth(string message) => new[] { "auth", "sign in", "sign-in", "login", "log in", "unauthorized" }
        .Any(s => message.Contains(s, StringComparison.OrdinalIgnoreCase));
    /// <summary>The peer answered that it does not implement the requested method.</summary>
    private static bool IsMethodUnknown(JsonElement rpc, string detail) =>
        (rpc.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number && code.GetInt32() == -32601) ||
        detail.Contains("Method not found", StringComparison.OrdinalIgnoreCase);
    private static AdapterError Failure(string code, string message, object? details = null) => new(code, ErrorKind.unknown, message, details);

    private static async Task DrainError(Run run)
    {
        while (await run.Process.StandardError.ReadLineAsync() is { } line) run.Error.Add(line);
    }

    private static async Task Close(Run run)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            if (!run.Process.HasExited && run.SessionId is not null)
                await Call(run, "session/close", new { sessionId = run.SessionId }, token: timeout.Token);
            run.Process.StandardInput.Close();
            await run.Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or OperationCanceledException or FrameworkErrorException or JsonException) { }
        finally { Kill(run); await run.Process.WaitForExitAsync(); }
    }

    public async Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return active.TryGetValue(sessionRef, out var run) ? await InterruptRun(run, cancellationToken)
            : new(false, Failure("session_not_running", "No running process for this session."));
    }

    private static async Task<InterruptResult> InterruptRun(Run run, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (run.Completion.IsCompleted) return new(true, null);
        run.Interrupted = true;
        try { await Send(run, new { jsonrpc = "2.0", method = "session/cancel", @params = new { sessionId = run.SessionId } }); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { }
        Kill(run);
        await run.Completion.WaitAsync(token);
        return new(true, null);
    }

    private static void Kill(Run run)
    {
        try { if (!run.Process.HasExited) run.Process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }

    public async Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(Path.GetTempPath(), "agy-probe-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        string version = "";
        string[] models = [];
        bool authenticated = false;
        AdapterError? error = null;
        var summary = new List<string>();
        try
        {
            using (var process = new Process { StartInfo = new ProcessStartInfo(executable)
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, ArgumentList = { "--version" } } })
            {
                process.Start();
                using var cancelVersion = cancellationToken.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });
                var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
                var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
                await process.WaitForExitAsync(cancellationToken);
                var text = await stdout;
                version = text.Split('\n')[0].TrimEnd('\r');
                summary.Add(text); summary.Add(await stderr);
                if (process.ExitCode != 0) error = Failure("invalid_probe", "agy --version failed.");
            }
            // Probe uses the same pending lifecycle as worker handshakes, without sending a prompt.
            Run run;
            lock (lifecycle)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                run = Launch(directory, "workspace-write", withScratch: false);
                pending.Add(run);
                run.Completion = Task.Run(ProbeSession, CancellationToken.None);
            }
            var completion = await run.Completion;
            error ??= completion.Error;
            summary.AddRange(completion.StandardOutput.Concat(completion.StandardError));

            async Task<WorkerCompletion> ProbeSession()
            {
                lock (lifecycle) { }
                using var cancellation = cancellationToken.Register(() => Kill(run));
                var stderr = DrainError(run);
                AdapterError? failure = null;
                try
                {
                    await Initialize(run);
                    var result = await Call(run, "session/new", new { cwd = directory, mcpServers = Array.Empty<object>() });
                    run.SessionId = Text(result, "sessionId");
                    authenticated = !string.IsNullOrWhiteSpace(run.SessionId);
                    (models, _) = Catalog(result);
                    summary.Add(result.ToString());
                    if (!authenticated) failure = Failure("invalid_probe", "Missing ACP session ID.");
                }
                catch (Exception ex) when (ex is FrameworkErrorException or IOException or JsonException or InvalidOperationException)
                { failure = ErrorMapper.FromException(ex); }
                finally
                {
                    await Close(run); await stderr;
                    run.Process.Dispose(); run.Writer.Dispose();
                    lock (lifecycle) pending.Remove(run);
                }
                cancellationToken.ThrowIfCancellationRequested();
                return new(null, run.Interrupted, failure, run.Output, run.Error.Lines);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException)
        { error = ErrorMapper.FromException(ex); }
        finally { Directory.Delete(directory, true); }
        return new(CliKind.Antigravity, version, authenticated ? "valid" : "unknown", models,
            DateTimeOffset.UtcNow, string.Join('\n', summary)) { Error = error };
    }

    public async ValueTask DisposeAsync()
    {
        Task[] tasks;
        lock (lifecycle)
        {
            disposed = true;
            foreach (var run in pending) { run.Interrupted = true; Kill(run); }
            tasks = pending.Select(r => r.Completion).ToArray();
        }
        try { await Task.WhenAll(tasks); }
        catch (OperationCanceledException) { }
    }
}
