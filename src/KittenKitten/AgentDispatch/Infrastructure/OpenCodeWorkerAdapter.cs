using MeOwVERsE.KittenKitten.Common.Domain;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Cysharp.Diagnostics;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>OpenCode CLI transport. Session identity comes exclusively from JSONL sessionID fields.</summary>
public sealed class OpenCodeWorkerAdapter(string executable = "opencode",
    CliErrorClassifier? classifier = null) : IWorkerAdapter, IAsyncDisposable
{
    private readonly CliErrorClassifier errors = classifier ?? new CliErrorClassifier(
        Path.Combine(AppContext.BaseDirectory, "Infrastructure", "error-patterns.opencode.json"));
    private readonly ConcurrentDictionary<string, Run> active = new(StringComparer.Ordinal);
    private readonly HashSet<Run> pending = [];
    private readonly object lifecycle = new();
    private bool disposed;

    private sealed class Run(Process process)
    {
        public Process Process { get; } = process;
        public volatile bool Interrupted;
        public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
        public Task<WorkerCompletion> Completion { get; set; } = null!;
    }

    // OpenCode has no sandbox switch. Sandbox is advisory; isolation belongs to the host.
    public Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default) =>
        StartWithModelAsync(request.Model, "spawn", request.WorkingDirectory,
            ["run", "--format", "json", "--model", request.Model, "--", request.PromptReference], null, cancellationToken);

    public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default)
    {
        if (!OpenCodeSessionIdCapture.IsValid(request.RecordedSessionId))
            return Task.FromResult(SpawnResult.Failed(ProtocolError("invalid_session_id", "Invalid recorded session ID.")));
        return StartWithModelAsync(request.Model, "resume", request.WorkingDirectory,
            ["run", "--format", "json", "--model", request.Model, "-s", request.RecordedSessionId,
             "--", request.PromptReference], request.RecordedSessionId, cancellationToken);
    }

    public async Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        var version = await Command(["--version"]);
        var auth = await Command(["providers", "list"]);
        var models = await Command(["models"]);
        var summary = string.Join('\n', new[] { version, auth, models }.SelectMany(c => c.StandardOutput.Concat(c.StandardError)));
        var versionText = version.StandardOutput.Select(Clean).FirstOrDefault(line =>
            System.Text.RegularExpressions.Regex.IsMatch(line, @"^\d+\.\d+\.\d+(?:[-+][\w.-]+)?$"));
        // Registration is observable without inference calls; it does not validate provider keys.
        var authenticated = auth.ExitCode == 0 && auth.StandardOutput.Concat(auth.StandardError)
            .Select(Clean).Any(line => System.Text.RegularExpressions.Regex.IsMatch(line, @"^●\s+.+\s+(oauth|api)$"));
        var slugs = ModelSlugs(models);
        var error = version.Error ?? auth.Error ?? models.Error ?? (!authenticated
            ? new AdapterError("auth_required", ErrorKind.auth, "No registered provider credentials.", CliErrorClassifier.EvidenceTail(auth.StandardOutput, auth.StandardError))
            : versionText is null || slugs.Length == 0 ? ProtocolError("invalid_probe", "Missing OpenCode version or model catalog.") : null);
        return new ProbeResult(CliKind.OpenCode, versionText ?? "", authenticated ? "valid" : "unknown",
            slugs, DateTimeOffset.UtcNow, summary) { Error = error };

        async Task<WorkerCompletion> Command(string[] arguments)
        {
            var (run, _, _, _) = Launch("probe", Environment.CurrentDirectory, arguments, null, cancellationToken);
            return await run.Completion;
        }
    }

    private static string Clean(string line) => System.Text.RegularExpressions.Regex.Replace(line,
        @"\x1B\[[0-?]*[ -/]*[@-~]", "").Trim();

    private static string[] ModelSlugs(WorkerCompletion models) => models.StandardOutput.Select(Clean).Where(line =>
        System.Text.RegularExpressions.Regex.IsMatch(line, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_./:-]+$")).Distinct(StringComparer.Ordinal).ToArray();

    private async Task<SpawnResult> StartWithModelAsync(string model, string operation, string directory,
        string[] arguments, string? expectedId, CancellationToken cancellationToken)
    {
        // 1.19.5 may report an unknown model only as UnknownError, after creating a session.
        // Check the runtime catalog before inference, with no fallback or provider calls.
        var (catalog, _, _, _) = Launch("probe", directory, ["models"], null, cancellationToken);
        var completion = await catalog.Completion;
        if (completion.Error is { } error) return SpawnResult.Failed(error);
        if (completion.Interrupted) return SpawnResult.Failed(ProtocolError("probe_interrupted", "Model lookup was interrupted."));
        var models = ModelSlugs(completion);
        if (models.Length == 0) return SpawnResult.Failed(ProtocolError("invalid_probe", "Missing OpenCode model catalog."));
        if (!models.Contains(model, StringComparer.Ordinal))
            return SpawnResult.Failed(new AdapterError("model_unavailable", ErrorKind.model_unavailable,
                "Requested model is absent from the runtime catalog.", CliErrorClassifier.EvidenceTail(completion.StandardOutput, completion.StandardError)));
        return await StartAsync(operation, directory, arguments, expectedId, cancellationToken);
    }

    private async Task<SpawnResult> StartAsync(string operation, string directory,
        string[] arguments, string? expectedId, CancellationToken cancellationToken)
    {
        var (run, _, _, captured) = Launch(operation, directory, arguments, expectedId, cancellationToken);
        var id = await captured.Task;
        if (id is not null)
            return new SpawnResult(id, run.StartedAt, null, run.Completion)
            { InterruptOwnedRun = token => InterruptRun(run, token) };
        var completion = await run.Completion;
        return SpawnResult.Failed(completion.Error ?? ProtocolError("missing_session_id", "No confirmed session ID was received."));
    }

    private (Run Run, List<string> Output, OpenCodeSessionIdCapture Capture, TaskCompletionSource<string?> Captured)
        Launch(string operation, string directory, string[] arguments,
            string? expectedId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var output = new List<string>();
            var stderr = new List<string>();
            var capture = new OpenCodeSessionIdCapture();
            var captured = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Run run;
            try
            {
                var info = new ProcessStartInfo(executable)
                {
                    WorkingDirectory = directory, UseShellExecute = false,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                foreach (var arg in arguments)
                    info.ArgumentList.Add(arg);
                var (process, stdoutStream, stderrStream) = ProcessX.GetDualAsyncEnumerable(info);
                run = new Run(process);
                process.StandardInput.Close();
                run.Completion = ConsumeAsync();

                async Task<WorkerCompletion> ConsumeAsync()
                {
                    using var cancellation = cancellationToken.Register(() => Kill(run));
                    var stdoutEnumerator = stdoutStream.GetAsyncEnumerator();
                    AdapterError? protocolError = null;
                    var eventFailure = false;
                    string? registered = null;
                    try
                    {
                        async Task ReadOutput()
                        {
                            while (await stdoutEnumerator.MoveNextAsync())
                            {
                                var line = stdoutEnumerator.Current;
                                output.Add(line);
                                if (operation == "probe") continue;
                                using (var document = ParseEvent(line))
                                {
                                    if (document?.RootElement is { ValueKind: JsonValueKind.Object } root &&
                                        root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "error")
                                        eventFailure = true;
                                }
                                capture.Observe(line);
                                if (capture.Invalid || (capture.SessionId is not null && expectedId is not null && capture.SessionId != expectedId))
                                {
                                    protocolError = ProtocolError("invalid_session_event", "Invalid or different session ID received.");
                                    Kill(run);
                                }
                                else if (capture.SessionId is { } id && registered is null)
                                {
                                    if (!active.TryAdd(id, run))
                                    {
                                        protocolError = ProtocolError("session_already_running", "Session already has a running process.");
                                        Kill(run);
                                        continue;
                                    }
                                    registered = id;
                                    captured.TrySetResult(id);
                                }
                            }
                        }
                        async Task ReadError()
                        {
                            await foreach (var line in stderrStream) stderr.Add(line);
                        }
                        try { await Task.WhenAll(ReadOutput(), ReadError()); }
                        catch (ProcessErrorException) { /* Classify exit status and both fully drained streams below. */ }
                        await process.WaitForExitAsync();
                        cancellationToken.ThrowIfCancellationRequested();
                        var error = run.Interrupted ? null : protocolError is not null
                            ? protocolError with { Details = CliErrorClassifier.EvidenceTail(output, stderr) }
                            : errors.Classify(process.ExitCode, output, stderr, eventFailure || (operation != "probe" && registered is null));
                        return new WorkerCompletion(process.ExitCode, run.Interrupted, error,
                            output.AsReadOnly(), stderr.AsReadOnly());
                    }
                    finally
                    {
                        if (registered is not null) active.TryRemove(new KeyValuePair<string, Run>(registered, run));
                        // ProcessX owns the raw process through its stdout enumerator.
                        // Keep it alive until exit status and both streams have been collected.
                        await stdoutEnumerator.DisposeAsync();
                        process.Dispose();
                        if (cancellationToken.IsCancellationRequested) captured.TrySetCanceled(cancellationToken);
                        else captured.TrySetResult(null);
                    }
                }
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Failure to launch is an operational failure, not an uncaught spawn exception.
                run = new Run(new Process());
                run.Process.Dispose();
                var failure = ErrorMapper.FromException(ex);
                run.Completion = Task.FromResult(new WorkerCompletion(null, false, failure, [], [failure.Message]));
                captured.TrySetResult(null);
            }
            pending.Add(run);
            _ = run.Completion.ContinueWith(task => { lock (lifecycle) pending.Remove(run); },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return (run, output, capture, captured);
        }
    }

    public async Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!active.TryGetValue(sessionRef, out var run))
            return new(false, ProtocolError("session_not_running", "No running process for this session."));
        return await InterruptRun(run, cancellationToken);
    }

    private static async Task<InterruptResult> InterruptRun(Run run, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (run.Completion.IsCompleted) return new(true, null);
        run.Interrupted = true;
        Kill(run);
        await run.Completion.WaitAsync(cancellationToken);
        return new(true, null);
    }

    private static JsonDocument? ParseEvent(string line)
    {
        try { return JsonDocument.Parse(line); }
        catch (JsonException) { return null; }
    }

    private static void Kill(Run run)
    {
        try { run.Process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { /* Already exited/disposed. */ }
    }

    private static AdapterError ProtocolError(string code, string message) => new(code, ErrorKind.unknown, message);

    public async ValueTask DisposeAsync()
    {
        Task[] tasks;
        lock (lifecycle)
        {
            disposed = true;
            foreach (var run in pending) { run.Interrupted = true; Kill(run); }
            tasks = pending.Select(run => run.Completion).ToArray();
        }
        try { await Task.WhenAll(tasks); }
        catch (OperationCanceledException) { }
    }
}
