using MeOwVERsE.KittenKitten.Common.Domain;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Cysharp.Diagnostics;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Infrastructure-only controls, selectable for each invocation without changing the worker contract.</summary>
public sealed record FakeCliInvocation(string ScriptPath, string Scenario = "success");

public sealed class FakeWorkerAdapter(FakeCliInvocation defaultInvocation,
    CliErrorClassifier? classifier = null) : IWorkerAdapter, IAsyncDisposable
{
    private readonly CliErrorClassifier errors = classifier ?? new CliErrorClassifier();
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
        SpawnAsync(request, defaultInvocation, cancellationToken);

    public Task<SpawnResult> SpawnAsync(SpawnRequest request, FakeCliInvocation invocation,
        CancellationToken cancellationToken = default) => StartAsync(invocation, "spawn", request.WorkingDirectory,
            ["--ticket-id", request.TicketId, "--instruction", request.InstructionReference,
             "--sandbox", request.Sandbox, "--model", request.Model, "--prompt", request.PromptReference],
            null, cancellationToken);

    public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default) =>
        ResumeAsync(request, defaultInvocation, cancellationToken);

    public Task<SpawnResult> ResumeAsync(ResumeRequest request, FakeCliInvocation invocation,
        CancellationToken cancellationToken = default)
    {
        if (!CodexSessionIdCapture.IsValid(request.RecordedSessionId))
            return Task.FromResult(SpawnResult.Failed(ProtocolError("invalid_session_id", "Invalid recorded session ID.")));
        // The recorded model and the delivered prompt reach the scenario output, so a test can
        // assert which model the resumed session ran on and what the worker actually read.
        return StartAsync(invocation, "resume", request.WorkingDirectory,
            ["--session-id", request.RecordedSessionId, "--sandbox", request.Sandbox,
             "--model", request.Model, "--prompt", request.Prompt], request.RecordedSessionId, cancellationToken);
    }

    public Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
        ProbeAsync(defaultInvocation, cancellationToken);

    public async Task<ProbeResult> ProbeAsync(FakeCliInvocation invocation, CancellationToken cancellationToken = default)
    {
        var (run, output, _, _) = Launch(invocation, "probe", Environment.CurrentDirectory, [], null, cancellationToken);
        var completion = await run.Completion;
        if (completion.Error is null)
        {
            foreach (var line in output)
            {
                try
                {
                    using var document = JsonDocument.Parse(line);
                    var root = document.RootElement;
                    if (root.GetProperty("type").GetString() != "probe.completed") continue;
                    var result = root.GetProperty("result").Deserialize<ProbeResult>();
                    if (result is not null && result.CliKind == CliKind.Fake && !string.IsNullOrWhiteSpace(result.Version) &&
                        !string.IsNullOrWhiteSpace(result.AuthStatus) && result.Models is not null &&
                        !result.Models.Any(string.IsNullOrWhiteSpace) && result.ProbedAt != default && result.RawSummary is not null)
                        return result;
                }
                catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) { }
            }
        }
        return new ProbeResult(CliKind.Fake, "", "unknown", [], DateTimeOffset.UtcNow, string.Join('\n', output))
        { Error = completion.Error ?? ProtocolError("invalid_probe", "No valid probe event was received.") };
    }

    private async Task<SpawnResult> StartAsync(FakeCliInvocation invocation, string operation, string directory,
        string[] arguments, string? expectedId, CancellationToken cancellationToken)
    {
        var (run, _, _, captured) = Launch(invocation, operation, directory, arguments, expectedId, cancellationToken);
        var id = await captured.Task;
        if (id is not null)
            return new SpawnResult(id, run.StartedAt, null, run.Completion)
            { InterruptOwnedRun = token => InterruptRun(run, token), ProcessId = run.ProcessId };
        var completion = await run.Completion;
        return SpawnResult.Failed(completion.Error ?? ProtocolError("missing_session_id", "No confirmed session ID was received."));
    }

    private (Run Run, List<string> Output, CodexSessionIdCapture Capture, TaskCompletionSource<string?> Captured)
        Launch(FakeCliInvocation invocation, string operation, string directory, string[] arguments,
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
                var info = new ProcessStartInfo(Path.GetFullPath(invocation.ScriptPath))
                {
                    WorkingDirectory = directory, UseShellExecute = false,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                foreach (var arg in new[] { operation, "--scenario", invocation.Scenario }.Concat(arguments))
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
