using MeOwVERsE.KittenKitten.Common.Domain;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Cysharp.Diagnostics;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Codex CLI transport. Session identity comes exclusively from thread.started JSONL.</summary>
public sealed class CodexWorkerAdapter(string executable = "codex",
    CliErrorClassifier? classifier = null) : IWorkerAdapter, IAsyncDisposable
{
    private readonly CliErrorClassifier errors = classifier ?? new CliErrorClassifier(
        Path.Combine(AppContext.BaseDirectory, "Infrastructure", "error-patterns.codex.json"));
    private readonly ConcurrentDictionary<string, Run> active = new(StringComparer.Ordinal);
    private readonly HashSet<Run> pending = [];
    private readonly object lifecycle = new();
    private bool disposed;

    private sealed class Run(Process process)
    {
        public Process Process { get; } = process;
        // The process id is read once at launch: the raw process is disposed when the
        // run completes, so a later read would race with that disposal. A launch that
        // never produced a process has no id.
        public int? ProcessId { get; } = TryId(process);
        public volatile bool Interrupted;
        public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
        public Task<WorkerCompletion> Completion { get; set; } = null!;
        private static int? TryId(Process process)
        {
            try { return process.Id; }
            catch (InvalidOperationException) { return null; }
        }
    }

    public Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default) =>
        StartAsync("spawn", request.WorkingDirectory,
            ["exec", "--json", "--skip-git-repo-check", "-s", request.Sandbox,
             "-c", "sandbox_workspace_write.network_access=true", "-m", request.Model,
             "--", request.PromptReference], null, cancellationToken);

    public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default)
    {
        if (!CodexSessionIdCapture.IsValid(request.RecordedSessionId))
            return Task.FromResult(SpawnResult.Failed(ProtocolError("invalid_session_id", "Invalid recorded session ID.")));
        // This CLI does not inherit configuration on resume; explicitly reapply the recorded settings.
        // The requested model is passed exactly as spawn passes its own, so a resume model override
        // reaches the session instead of the recorded one.
        // Sandbox belongs to exec, before the resume subcommand. Never use --last.
        return StartAsync("resume", request.WorkingDirectory,
            ["exec", "--json", "--skip-git-repo-check", "-s", request.Sandbox,
             "-c", "sandbox_workspace_write.network_access=true", "-m", request.Model,
             "resume", "--", request.RecordedSessionId, request.Prompt],
            request.RecordedSessionId, cancellationToken);
    }

    public async Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        var version = await Command(["--version"]);
        var auth = await Command(["login", "status"]);
        var models = await Command(["debug", "models"]);
        var summary = string.Join('\n', new[] { version, auth, models }.SelectMany(c => c.StandardOutput.Concat(c.StandardError)));
        var versionText = version.StandardOutput.FirstOrDefault(line => line.StartsWith("codex-cli ", StringComparison.Ordinal));
        var authenticated = auth.ExitCode == 0 && auth.StandardOutput.Concat(auth.StandardError)
            .Any(line => line.StartsWith("Logged in using ChatGPT", StringComparison.Ordinal));
        var slugs = new List<string>();
        AdapterError? parseError = null;
        try
        {
            using var document = JsonDocument.Parse(string.Join('\n', models.StandardOutput));
            foreach (var model in document.RootElement.GetProperty("models").EnumerateArray())
            {
                var slug = model.GetProperty("slug").GetString();
                if (string.IsNullOrWhiteSpace(slug)) throw new JsonException("Missing model slug.");
                slugs.Add(slug);
            }
            if (slugs.Count == 0) throw new JsonException("Empty model catalog.");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        { parseError = ProtocolError("invalid_probe", "Invalid Codex model catalog."); }
        var error = version.Error ?? (!authenticated
            ? auth.Error ?? new AdapterError("auth_required", ErrorKind.auth, "ChatGPT login is required.", CliErrorClassifier.EvidenceTail(auth.StandardOutput, auth.StandardError))
            : auth.Error ?? models.Error ?? parseError ??
                (versionText is null ? ProtocolError("invalid_probe", "Missing Codex version.") : null));
        return new ProbeResult(CliKind.Codex, versionText ?? "", authenticated ? "valid" : "unknown",
            slugs.Distinct(StringComparer.Ordinal).ToArray(), DateTimeOffset.UtcNow, summary) { Error = error };

        async Task<WorkerCompletion> Command(string[] arguments)
        {
            var (run, _, _, _) = Launch("probe", Environment.CurrentDirectory, arguments, null, cancellationToken);
            return await run.Completion;
        }
    }

    private async Task<SpawnResult> StartAsync(string operation, string directory,
        string[] arguments, string? expectedId, CancellationToken cancellationToken)
    {
        var (run, _, _, captured) = Launch(operation, directory, arguments, expectedId, cancellationToken);
        var id = await captured.Task;
        if (id is not null)
            return new SpawnResult(id, run.StartedAt, null, run.Completion)
            { InterruptOwnedRun = token => InterruptRun(run, token), ProcessId = run.ProcessId };
        var completion = await run.Completion;
        return SpawnResult.Failed(completion.Error ?? ProtocolError("missing_session_id", "No confirmed session ID was received."));
    }

    private (Run Run, List<string> Output, CodexSessionIdCapture Capture, TaskCompletionSource<string?> Captured)
        Launch(string operation, string directory, string[] arguments,
            string? expectedId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var output = new List<string>();
            var stderr = new BoundedLineBuffer();
            var capture = new CodexSessionIdCapture();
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
                            ? protocolError with { Details = CliErrorClassifier.EvidenceTail(output, stderr.Lines) }
                            : errors.Classify(process.ExitCode, output, stderr.Lines, operation != "probe" && registered is null);
                        // A quota exhaustion and an authentication failure each get their own completion code.
                        if (error is not null && protocolError is null)
                            error = error with { Code = DedicatedCode(error.Kind) };
                        // The classification evidence is recorded for every failed run, whichever completion code won.
                        if (error is not null)
                        {
                            var evidence = errors.Match(process.ExitCode, output, stderr.Lines, operation != "probe" && registered is null);
                            if (evidence is not null)
                                output.Add(JsonSerializer.Serialize(new { error_facts = new { kind = evidence.Kind.ToString(), pattern = evidence.Pattern, surface = evidence.Surface } }));
                        }
                        return new WorkerCompletion(process.ExitCode, run.Interrupted, error,
                            output.AsReadOnly(), stderr.Lines);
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

    private static void Kill(Run run)
    {
        try { run.Process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { /* Already exited/disposed. */ }
    }

    private static AdapterError ProtocolError(string code, string message) => new(code, ErrorKind.unknown, message);

    /// <summary>The completion code a classified failure carries; every other kind stays generic.</summary>
    internal static string DedicatedCode(ErrorKind kind) => kind switch
    {
        ErrorKind.quota => "worker_stopped_after_quota",
        ErrorKind.auth => "auth_required",
        _ => "cli_failed"
    };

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
