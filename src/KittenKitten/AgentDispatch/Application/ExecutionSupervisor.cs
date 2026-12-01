using System.Text.Json;
using System.Collections.Concurrent;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Application;

/// <summary>One singleton per project. Serializes admission, interruption and completion handling.</summary>
public sealed class ExecutionSupervisor(IWorkerAdapterResolver adapters, IExecutionRegistry registry,
    TicketingService ticketing, ITicketRepository tickets, ISessionRepository sessions,
    IBaselineCapture baselines, IClock clock, IExecutionIntentStore intents, IExecutionObserver? observer = null) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<Guid, SpawnResult> workers = [];
    private readonly ConcurrentDictionary<Guid, IDisposable> ownership = new();
    private readonly ConcurrentBag<IDisposable> unresolvedOwnership = [];
    private sealed class ExistingExternalSessionException : Exception;
    private sealed record Provenance(string Operation, string Capture, SpawnRequest Request);

    /// <summary>Recorded CLI kind of a manual session; the actors table never holds it.</summary>
    private const string ManualCliKind = "manual";

    /// <summary>How old a stored probe snapshot may be before the spawn path probes again.</summary>
    private static readonly TimeSpan ProbeFreshnessWindow = TimeSpan.FromHours(24);

    /// <summary>External session id of a manual session: unique and self-describing.</summary>
    internal static string ManualExternalSessionId(Guid sessionId) => "manual:" + sessionId.ToString("D");

    /// <summary>Prepares the run's staging area. The directory is never removed: it holds the
    /// worker's deliverables, and the project owns its cleanup.</summary>
    private static void PrepareStaging(string? stagingDirectory)
    {
        if (string.IsNullOrWhiteSpace(stagingDirectory)) return;
        Directory.CreateDirectory(stagingDirectory);
    }

    public async Task<ExecutionResult> StartExecution(TicketId ticketId, ActorId actorId, SpawnRequest request,
        CancellationToken cancellationToken = default, string? intentId = null)
    {
        request = request with { WorkingDirectory = intents.ResolveWorkspace(request.WorkingDirectory) };
        await gate.WaitAsync(cancellationToken);
        IDisposable? owner = null; ExecutionIntent? intent = null;
        try
        {
            var replay = Replay(intentId, ticketId, actorId, "spawn", request);
            if (replay is not null) return replay;
            owner = intents.TryAcquire();
            if (owner is null) return Failure("supervisor_busy", "Another supervisor owns this project.");
            replay = Replay(intentId, ticketId, actorId, "spawn", request);
            if (replay is not null) return replay;
            if (intents.Recover(clock.UtcNow)) return Failure("recovery_required", "Resolve execution uncertainty before launching.");
            var stale = await EnsureFreshAuth(actorId, cancellationToken);
            if (stale is not null) return stale;
            var rejected = CheckAdmission(ticketId, actorId, TicketStatus.Ready, out var actor, out var adapter);
            if (rejected is not null) return rejected;
            if (request.TicketId != ticketId.Value) return Failure("ticket_mismatch", "Request ticket ID differs.");
            // The staging area is prepared for every dispatch, the manual one included: the worker
            // writes its deliverables there, so the place must exist before the run starts.
            PrepareStaging(request.StagingDirectory);
            intent = Reserve(intentId, ticketId, actorId, actor!, "spawn", request, null);
            if (observer is not null) await observer.Observe("reserved", intent);
            // A manual actor opens a session without starting a process: no adapter, no git baseline.
            if (actor!.WorkerClass == WorkerClass.Manual)
            {
                var manual = await AcceptManual(ticketId, actorId, request, "spawn", intent);
                if (manual.Succeeded)
                {
                    // No worker owns the session in this process: the records carry it across CLI invocations.
                    owner.Dispose();
                    owner = null;
                }
                return manual;
            }
            var baseline = await baselines.CaptureAsync(request.WorkingDirectory, cancellationToken);
            if (baseline is null)
            {
                intent = intents.Change(intent, "abandoned", clock.UtcNow, "baseline_unavailable_never_launched");
                return Failure("baseline_unavailable", "Git baseline could not be captured.");
            }
            intents.PrepareBaseline(intent, baseline);
            intent = intents.Change(intent, "launching", clock.UtcNow, "launch_authorized");
            if (observer is not null) await observer.Observe("launching", intent);
            var spawned = await adapter!.SpawnAsync(request, cancellationToken);
            var result = await AcceptSpawn(ticketId, actorId, actor!.CliKind!.Value, request, spawned, "spawn", intent, owner, baseline);
            if (result.Succeeded) owner = null;
            return result;
        }
        catch { PreserveUncertainty(intent); throw; }
        finally { try { RetainOrRelease(owner, intent); } finally { gate.Release(); } }
    }

    public async Task<ExecutionResult> ResumeExecution(TicketId ticketId, ActorId actorId,
        CancellationToken cancellationToken = default, string? promptReference = null, string? intentId = null,
        string? modelOverride = null, string? stagingDirectory = null)
    {
        await gate.WaitAsync(cancellationToken);
        IDisposable? owner = null; ExecutionIntent? intent = null;
        try
        {
            // The effective model is the override when given, and the recorded session's model
            // otherwise. It is read up front so the replay identity carries it from the start.
            var effectiveModel = modelOverride ?? sessions.GetByTicket(ticketId).LastOrDefault()?.Model;
            var replay = Replay(intentId, ticketId, actorId, "resume", null, promptReference, effectiveModel);
            if (replay is not null) return replay;
            owner = intents.TryAcquire();
            if (owner is null) return Failure("supervisor_busy", "Another supervisor owns this project.");
            replay = Replay(intentId, ticketId, actorId, "resume", null, promptReference, effectiveModel);
            if (replay is not null) return replay;
            if (intents.Recover(clock.UtcNow)) return Failure("recovery_required", "Resolve execution uncertainty before launching.");
            var stale = await EnsureFreshAuth(actorId, cancellationToken);
            if (stale is not null) return stale;
            var rejected = CheckAdmission(ticketId, actorId, TicketStatus.Interrupted, out var actor, out var adapter);
            if (rejected is not null) return rejected;
            var previous = sessions.GetByTicket(ticketId).LastOrDefault();
            if (previous is null) return Failure("session_missing", "No recorded session to resume.");
            var manual = actor!.WorkerClass == WorkerClass.Manual;
            // A manual actor has no CLI kind of its own: manual sessions only resume manual sessions.
            if (previous.WorkerActorId != actorId || (manual ? previous.CliKind != CliKind.Manual : previous.CliKind != actor.CliKind))
                return Failure("session_owner_mismatch", "Recorded session belongs to another actor or CLI.");
            // A model override is validated against the same allowed models spawn uses.
            if (modelOverride is not null)
            {
                var allowed = actor.ProbeSnapshot?.Models ?? [];
                if (!allowed.Contains(modelOverride, StringComparer.Ordinal))
                    return Failure("resume_model_not_allowed",
                        $"Model '{modelOverride}' is not among the models allowed for actor '{actorId.Value}'.");
            }
            Provenance? provenance;
            try { provenance = JsonSerializer.Deserialize<Provenance>(previous.CaptureProvenance); }
            catch (JsonException) { return Failure("resume_context_missing", "Recorded invocation context is invalid."); }
            if (provenance?.Request is null || provenance.Request.TicketId != ticketId.Value)
                return Failure("resume_context_missing", "Recorded invocation context is missing or belongs to another ticket.");
            var request = promptReference is null ? provenance.Request : provenance.Request with { PromptReference = promptReference };
            // The effective model is the override when given, and the recorded model otherwise.
            effectiveModel ??= previous.Model;
            request = request with { Model = effectiveModel };
            request = request with { WorkingDirectory = intents.ResolveWorkspace(request.WorkingDirectory) };
            // The staging area of this run is the one the caller named, or the one the spawn recorded.
            if (stagingDirectory is not null) request = request with { StagingDirectory = stagingDirectory };
            // The staging area is prepared for every dispatch, the manual one included: the worker
            // writes its deliverables there, so the place must exist before the run starts.
            PrepareStaging(request.StagingDirectory);
            // Auditor-approved §8.5: durable execution control history precedes existence verification.
            intent = Reserve(intentId, ticketId, actorId, actor!, "resume", request, previous);
            if (manual)
            {
                var manualResult = await AcceptManual(ticketId, actorId, request, "resume", intent);
                if (manualResult.Succeeded)
                {
                    // No worker owns the session in this process: the records carry it across CLI invocations.
                    owner.Dispose();
                    owner = null;
                }
                return manualResult;
            }
            intent = intents.Change(intent, "launching", clock.UtcNow, "launch_authorized");
            if (observer is not null) await observer.Observe("launching", intent);
            var resumed = await adapter!.ResumeAsync(new(previous.ExternalSessionId, request.WorkingDirectory,
                request.Sandbox, effectiveModel, request.PromptReference, ResumePrompt(request.PromptReference),
                request.StagingDirectory),
                cancellationToken);
            var result = await AcceptSpawn(ticketId, actorId, previous.CliKind, request, resumed, "resume", intent, owner,
                expectedId: previous.ExternalSessionId, bodyId: previous.ExternalSessionPk);
            if (result.Succeeded) owner = null;
            return result;
        }
        catch { PreserveUncertainty(intent); throw; }
        finally { try { RetainOrRelease(owner, intent); } finally { gate.Release(); } }
    }

    /// <summary>The readable prompt delivered to a resumed worker. The context file is the payload
    /// of record, so its content is what the worker reads; the instructions it carries are also
    /// repeated verbatim, so the worker sees them as text and not only as JSON fields.</summary>
    private static string? ResumePrompt(string? promptReference)
    {
        if (string.IsNullOrWhiteSpace(promptReference)) return null;
        try
        {
            if (!File.Exists(promptReference)) return null;
            var content = File.ReadAllText(promptReference);
            if (string.IsNullOrWhiteSpace(content)) return null;
            var instruction = OperatorInstruction(content);
            var verdict = VerdictInstruction(content);
            var heading = string.Empty;
            if (instruction is not null) heading += $"{InstructionHeading}{Environment.NewLine}{instruction}{Environment.NewLine}";
            if (verdict is not null) heading += $"{VerdictHeading}{Environment.NewLine}{verdict}{Environment.NewLine}";
            return heading.Length == 0 ? content : heading + content;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return null; }
    }

    /// <summary>The heading that introduces the operator instruction in the delivered prompt.</summary>
    private const string InstructionHeading = "# Operator instruction";

    /// <summary>The heading that introduces the instruction stored with a rejection.</summary>
    private const string VerdictHeading = "# Verdict instruction";

    /// <summary>The operator instruction recorded in a context file, read back verbatim.</summary>
    private static string? OperatorInstruction(string context)
    {
        try
        {
            using var document = JsonDocument.Parse(context);
            if (!document.RootElement.TryGetProperty("operator_instruction", out var field)) return null;
            return field.ValueKind == JsonValueKind.String ? field.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The instruction stored with a rejection, read back verbatim from the context file.</summary>
    private static string? VerdictInstruction(string context)
    {
        try
        {
            using var document = JsonDocument.Parse(context);
            if (!document.RootElement.TryGetProperty("verdict_instruction", out var field)) return null;
            if (field.ValueKind != JsonValueKind.Object) return null;
            return field.TryGetProperty("prompt", out var prompt) && prompt.ValueKind == JsonValueKind.String
                ? prompt.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Returns the recorded attempt of an intent bound to this exact request, or null.</summary>
    /// <param name="requestedModel">The effective model of this call; null leaves it uncompared.</param>
    private ExecutionResult? Replay(string? id, TicketId ticket, ActorId actor, string operation, SpawnRequest? request,
        string? promptReference = null, string? requestedModel = null)
    {
        if (id is null || intents.Get(id) is not { } existing) return null;
        var provenance = JsonSerializer.Deserialize<Provenance>(existing.RequestJson);
        if (existing.TicketId != ticket.Value || existing.ActorId != actor.Value || provenance?.Operation != operation ||
            (request is not null && provenance.Request != request) ||
            (promptReference is not null && provenance?.Request.PromptReference != promptReference) ||
            // Another model is another request: the intent stays bound to the recorded one.
            (requestedModel is not null && provenance?.Request.Model != requestedModel))
            return Failure("intent_request_mismatch", "Intent ID is bound to another request.");
        var recorded = existing.AttemptId is { } attempt ? sessions.Get(attempt) : null;
        return recorded is not null && existing.State is "accepted" or "finished"
            ? new(true, recorded, null, Intent: existing)
            : Failure("execution_intent_" + existing.State, "Existing intent returned without redispatch.") with { Session = recorded, Intent = existing };
    }

    private ExecutionIntent Reserve(string? id, TicketId ticket, ActorId actor, ExecutionActor worker,
        string operation, SpawnRequest request, ExecutionSession? previous) => intents.Atomic(() =>
    {
        var rejected = CheckAdmission(ticket, actor, operation == "spawn" ? TicketStatus.Ready : TicketStatus.Interrupted, out _, out _);
        if (rejected is not null) throw new InvalidOperationException(rejected.Error!.Code);
        // A manual actor has no CLI kind; the intent records the manual dispatch class instead.
        var manual = worker.WorkerClass == WorkerClass.Manual;
        var cli = manual
            ? ManualCliKind
            : JsonNamingPolicy.SnakeCaseLower.ConvertName(worker.CliKind!.Value.ToString());
        // A manual attempt owns its own body: it never continues a recorded process session.
        return intents.Reserve(id ?? Guid.NewGuid().ToString(), ticket, actor, cli, operation,
            request.WorkingDirectory, JsonSerializer.Serialize(new Provenance(operation, "request.v1", request)),
            tickets.Get(ticket)!.UpdatedAt.ToString("O"), manual ? null : previous?.ExternalSessionPk,
            manual ? null : previous?.ExternalSessionId, clock.UtcNow);
    });

    private void PreserveUncertainty(ExecutionIntent? intent)
    {
        if (intent is null) return;
        var current = intents.Get(intent.IntentId)!;
        if (current.State == "reserved") intents.Change(current, "abandoned", clock.UtcNow, "preparation_failed_never_launched");
        else if (current.State is "launching" or "accepted" or "stopping")
            intents.Change(current, "uncertain", clock.UtcNow, "execution_or_persistence_failed");
    }

    public async Task<ExecutionResult> InterruptExecution(TicketId ticketId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var session = sessions.GetByTicket(ticketId).SingleOrDefault(s => s.EndedAt is null);
            if (session is null) return Failure("session_not_running", "No unfinished session for this ticket.");
            // A manual session has no process to stop: the interruption is recorded.
            if (session.CliKind == CliKind.Manual) return await InterruptManual(ticketId, session);
            if (!workers.TryGetValue(session.SessionId, out var worker) || worker.InterruptOwnedRun is null)
                return Failure("run_not_owned", "This supervisor does not own the recorded attempt's Run.");
            var intent = intents.ForAttempt(session.SessionId)!;
            // An intent already in "stopping" (a wedge left by an older build) is not changed
            // again: the retry drives the rest of the interruption to completion instead.
            if (intent.State != "stopping")
            {
                intent = intents.Change(intent, "stopping", clock.UtcNow, "interrupt_requested");
                if (observer is not null) await observer.Observe("stopping", intent);
            }
            var result = await worker.InterruptOwnedRun(cancellationToken);
            if (!result.Succeeded) return new(false, null, result.Error);
            var completion = await worker.Completion!;
            if (observer is not null) await observer.Observe("stop_observed", intent);
            var transition = ticketing.TransitionWithPersistence(ticketId, TicketStatus.Interrupted,
                session.WorkerActorId, () =>
                {
                    sessions.End(session.SessionId, clock.UtcNow, completion.ExitCode, completion.Error?.Kind, "interrupted");
                    intents.Change(intent, "finished", clock.UtcNow, "owned_stop_observed", evidence: JsonSerializer.Serialize(completion), exitObservedAt: clock.UtcNow);
                },
                reason: "interrupt_requested");
            return transition.Success ? new(true, sessions.Get(session.SessionId), null)
                : Failure("transition_failed", transition.Error!);
        }
        finally { gate.Release(); }
    }

    public ExecutionIntent? GetIntent(string id) => intents.Get(id);

    /// <summary>The ticket's unfinished session, if any. Manual sessions have no supervising process.</summary>
    public ExecutionSession? GetOpenSession(TicketId ticketId) =>
        sessions.GetByTicket(ticketId).SingleOrDefault(s => s.EndedAt is null);

    /// <summary>Records the interruption of a manual session: no process exists to stop.</summary>
    private async Task<ExecutionResult> InterruptManual(TicketId ticketId, ExecutionSession session)
    {
        var intent = intents.ForAttempt(session.SessionId);
        var evidence = JsonSerializer.Serialize(new
        {
            Kind = "manual.interrupt",
            SessionId = session.SessionId,
            ExternalSessionId = session.ExternalSessionId,
            ExitCode = (int?)null,
            InterruptedAt = clock.UtcNow
        });
        // The intent reaches "stopping" inside the persistence callback: a failed ticket
        // transition must leave the intent exactly as it was, never stranded in "stopping".
        ExecutionIntent? stopping = null;
        var transition = ticketing.TransitionWithPersistence(ticketId, TicketStatus.Interrupted,
            session.WorkerActorId, () =>
            {
                if (intent is null) { sessions.End(session.SessionId, clock.UtcNow, exitCode: null, errorKind: null, outcome: "interrupted"); return; }
                // An intent already in "stopping" (a wedge left by an older build) skips the
                // change: "stopping" to "stopping" is no legal transition.
                if (intent.State != "stopping")
                    stopping = intents.Change(intent, "stopping", clock.UtcNow, "interrupt_requested");
                sessions.End(session.SessionId, clock.UtcNow, exitCode: null, errorKind: null, outcome: "interrupted");
                intents.Change(stopping ?? intent, "finished", clock.UtcNow, "manual_interrupt_observed", evidence: evidence, exitObservedAt: clock.UtcNow);
            },
            reason: "manual_interrupt_requested");
        // The observer contract holds: exactly one "stopping" observation for a successful
        // interrupt, carrying the intent in the stopping state.
        if (transition.Success && stopping is not null && observer is not null)
            await observer.Observe("stopping", stopping);
        return transition.Success ? new(true, sessions.Get(session.SessionId), null)
            : Failure("transition_failed", transition.Error!);
    }

    /// <summary>Opens a manual session. No adapter is resolved and no git baseline is captured.</summary>
    private async Task<ExecutionResult> AcceptManual(TicketId ticketId, ActorId actorId, SpawnRequest request,
        string operation, ExecutionIntent intent)
    {
        intent = intents.Change(intent, "launching", clock.UtcNow, "launch_authorized");
        if (observer is not null) await observer.Observe("launching", intent);
        var sessionId = intent.ProposedAttemptId;
        var session = new ExecutionSession(sessionId, ManualExternalSessionId(sessionId), ticketId, actorId,
            CliKind.Manual, string.IsNullOrWhiteSpace(request.Model) ? "manual" : request.Model, clock.UtcNow,
            JsonSerializer.Serialize(new Provenance(operation, "manual.v1", request)), Operation: operation);
        try
        {
            var transitioned = ticketing.TransitionWithPersistence(ticketId, TicketStatus.InProgress, actorId,
                () =>
                {
                    if (sessions.ExternalSessionExists(session.ExternalSessionId))
                        throw new ExistingExternalSessionException();
                    var admission = CheckAdmission(ticketId, actorId, operation == "spawn" ? TicketStatus.Ready : TicketStatus.Interrupted, out _, out _);
                    if (admission is not null) throw new InvalidOperationException(admission.Error!.Code);
                    if (tickets.Get(ticketId)!.UpdatedAt.ToString("O") != intent.TicketVersion)
                        throw new InvalidOperationException("ticket_changed_since_reservation");
                    sessions.Create(session);
                    intents.Change(intent, "accepted", clock.UtcNow, "attempt_accepted", attempt: session.SessionId);
                }, sessionRef: session.ExternalSessionId);
            if (!transitioned.Success) return Failure("transition_failed", transitioned.Error!);
        }
        catch (ExistingExternalSessionException)
        {
            return Failure("external_session_exists", "A new spawn returned an already recorded external session ID. Use explicit resume.");
        }
        if (observer is not null) await observer.Observe("accepted", intents.Get(intent.IntentId)!);
        // A manual session has no completion task: it stays open until a report or an interrupt closes it.
        return new(true, sessions.Get(session.SessionId), null, null, intents.Get(intent.IntentId));
    }

    public ExecutionIntent ResolveExecution(string id, int version, ActorId actor, ExecutionResolution resolution)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resolution.Reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(resolution.Evidence);
        var registered = registry.GetExecutionActor(actor.Value);
        if (registered is null || registered.IsSystem) throw new InvalidOperationException("A registered non-system actor is required.");
        if (!resolution.ExecutionAbsent) throw new InvalidOperationException("Execution absence must be verified; force release is unavailable.");
        if (resolution.Kind is not ("not_started" or "stopped_before_accept" or "result_unknown" or "completed_with_evidence"))
            throw new ArgumentException("Unknown execution resolution kind.");
        using var owner = intents.TryAcquire() ?? throw new InvalidOperationException("supervisor_busy");
        var intent = intents.Get(id) ?? throw new ArgumentException("Intent not found.");
        var session = intent.AttemptId is { } attempt ? sessions.Get(attempt) : null;
        // A manual intent stranded in "stopping" (a wedge left by an older build) has no
        // other exit: it is admitted here so the disposal path can close it.
        var stoppingManual = intent.State == "stopping" && intent.AttemptId is not null &&
            session is not null && session.CliKind == CliKind.Manual;
        if (intent.Version != version || (intent.State != "uncertain" && !stoppingManual))
            throw new InvalidOperationException("execution_intent_conflict: reconcile and inspect current version first.");
        if (intent.AttemptId is not null && (session is null || session.EndedAt is not null || session.TicketId.Value != intent.TicketId || session.WorkerActorId.Value != intent.ActorId))
            throw new InvalidOperationException("Execution intent/attempt is inconsistent.");
        if ((session is null && resolution.Kind is "result_unknown" or "completed_with_evidence") ||
            (session is not null && resolution.Kind is "not_started" or "stopped_before_accept"))
            throw new InvalidOperationException("Resolution does not match acceptance state.");
        // A manual session has no process exit to evidence: only the absent result qualifies.
        if (stoppingManual && resolution.Kind != "result_unknown")
            throw new InvalidOperationException("Resolution does not match acceptance state.");
        if (resolution.Kind == "not_started" && intent.ObservedExternalId is not null)
            throw new InvalidOperationException("Observed external execution requires stopped_before_accept evidence.");
        if (resolution.Kind == "completed_with_evidence" && (resolution.ExitCode is null || resolution.ProcessExitObservedAt is null || resolution.ProcessExitObservedAt > clock.UtcNow || resolution.ProcessExitObservedAt < session!.StartedAt))
            throw new ArgumentException("Completed resolution requires an exit code and a valid process exit observation time.");
        var evidence = JsonSerializer.Serialize(resolution);
        ExecutionIntent? resolved = null;
        void Persist()
        {
            var current = intents.Get(id)!;
            // The re-check mirrors the admission: an uncertain intent, or a manual intent
            // stranded in "stopping", is the only thing this path may close.
            var stoppingManualNow = current.State == "stopping" && current.AttemptId is not null &&
                session is not null && session.CliKind == CliKind.Manual;
            if (current.Version != version || (current.State != "uncertain" && !stoppingManualNow))
                throw new InvalidOperationException("execution_intent_conflict");
            if (session is not null && sessions.Get(session.SessionId) != session)
                throw new InvalidOperationException("Attempt changed during resolution.");
            if (registry.GetExecutionActor(actor.Value) is not { IsSystem: false })
                throw new InvalidOperationException("Resolution actor changed.");
            // A ticket that already reached a terminal state cannot be transitioned any more:
            // its ledger closure is the only legitimate way to close the stale intent.
            if (session is not null && tickets.Get(session.TicketId)?.Status is not (TicketStatus.InProgress or TicketStatus.Accepted or TicketStatus.Cancelled))
                throw new InvalidOperationException("Ticket state changed; reconcile explicitly before resolving.");
            if (session is not null)
                sessions.End(session.SessionId, clock.UtcNow,
                    resolution.Kind == "result_unknown" ? null : resolution.ExitCode,
                    null, resolution.Kind == "result_unknown" ? "unknown" : resolution.ExitCode == 0 ? "succeeded" : "failed");
            resolved = intents.Change(current, session is null ? "abandoned" : "finished", clock.UtcNow,
                resolution.Kind == "result_unknown" ? "recovery_execution_absent_result_unknown" : resolution.Kind,
                actor: actor.Value, evidence: evidence, exitObservedAt: resolution.ProcessExitObservedAt);
        }
        // A terminal ticket is closed already: it must not be touched, so the ledger closure runs alone.
        var terminal = session is not null && tickets.Get(session.TicketId)?.Status is (TicketStatus.Accepted or TicketStatus.Cancelled);
        if (session is not null && !terminal && !(resolution.Kind == "completed_with_evidence" && resolution.ExitCode == 0))
        {
            var result = ticketing.TransitionWithPersistence(session.TicketId, TicketStatus.Interrupted, actor, Persist,
                reason: (resolution.Kind == "result_unknown" ? "recovery_execution_absent_result_unknown" : "completed_with_evidence") + ": " + resolution.Reason);
            if (!result.Success) throw new InvalidOperationException(result.Error);
        }
        else intents.Atomic(() => { Persist(); return true; });
        return resolved!;
    }

    public ExecutionSession ResolveLegacyExecution(Guid attempt, ActorId actor, ExecutionResolution resolution)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resolution.Reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(resolution.Evidence);
        var registered = registry.GetExecutionActor(actor.Value);
        if (registered is null || registered.IsSystem) throw new InvalidOperationException("A registered non-system actor is required.");
        if (!resolution.ExecutionAbsent || resolution.Kind is not ("result_unknown" or "completed_with_evidence"))
            throw new InvalidOperationException("Legacy accepted attempts require verified absence and result_unknown or completed_with_evidence.");
        using var owner = intents.TryAcquire() ?? throw new InvalidOperationException("supervisor_busy");
        var session = sessions.Get(attempt) ?? throw new ArgumentException("Attempt not found.");
        if (resolution.Kind == "completed_with_evidence" && (resolution.ExitCode is null || resolution.ProcessExitObservedAt is null || resolution.ProcessExitObservedAt < session.StartedAt || resolution.ProcessExitObservedAt > clock.UtcNow))
            throw new ArgumentException("Completion requires exit code and valid process exit observation time.");
        void Persist()
        {
            if (sessions.Get(attempt) != session || session.EndedAt is not null || intents.ForAttempt(attempt) is not null)
                throw new InvalidOperationException("Legacy attempt changed or has intent ownership.");
            // A terminal ticket cannot be transitioned any more: only its ledger closure remains.
            if (tickets.Get(session.TicketId)?.Status is not (TicketStatus.InProgress or TicketStatus.Accepted or TicketStatus.Cancelled))
                throw new InvalidOperationException("Legacy ticket state changed; reconcile explicitly before resolving.");
            if (registry.GetExecutionActor(actor.Value) is not { IsSystem: false })
                throw new InvalidOperationException("Resolution actor changed.");
            sessions.End(attempt, clock.UtcNow, resolution.Kind == "result_unknown" ? null : resolution.ExitCode, null,
                resolution.Kind == "result_unknown" ? "unknown" : resolution.ExitCode == 0 ? "succeeded" : "failed");
            intents.RecordLegacyResolution(attempt, clock.UtcNow, actor.Value,
                resolution.Kind == "result_unknown" ? "recovery_execution_absent_result_unknown" : "completed_with_evidence", JsonSerializer.Serialize(resolution));
        }
        // A terminal ticket is closed already: it must not be touched, so the ledger closure runs alone.
        var terminal = tickets.Get(session.TicketId)?.Status is (TicketStatus.Accepted or TicketStatus.Cancelled);
        if (!terminal && !(resolution.Kind == "completed_with_evidence" && resolution.ExitCode == 0))
        {
            var result = ticketing.TransitionWithPersistence(session.TicketId, TicketStatus.Interrupted, actor, Persist,
                reason: "legacy_recovery: " + resolution.Reason);
            if (!result.Success) throw new InvalidOperationException(result.Error);
        }
        else intents.Atomic(() => { Persist(); return true; });
        return sessions.Get(attempt)!;
    }

    public bool ReconcileExecution()
    {
        using var owner = intents.TryAcquire() ?? throw new InvalidOperationException("supervisor_busy");
        return intents.Recover(clock.UtcNow);
    }

    public async Task<ProbeResult> ProbeActor(ActorId actorId, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var actor = registry.GetExecutionActor(actorId.Value)
                ?? throw new KeyNotFoundException("Actor is not registered.");
            var adapter = adapters.Resolve(actor);
            if (adapter is null) throw new InvalidOperationException("No adapter is registered for this actor.");
            var probe = await adapter.ProbeAsync(cancellationToken);
            registry.UpdateProbe(actorId.Value, probe);
            return probe;
        }
        finally { gate.Release(); }
    }

    /// <summary>Pre-step for the spawn and resume entry points: an AGY actor must hold a fresh
    /// authenticated probe snapshot before admission decides anything.</summary>
    /// <remarks>The caller already holds the supervisor gate, so the probe runs inline instead of
    /// through <see cref="ProbeActor"/>: that path takes the same non-reentrant gate and would
    /// deadlock. A probe that throws does not fall through: the snapshot was already untrusted,
    /// so the same verdict admission gives it applies.</remarks>
    private async Task<ExecutionResult?> EnsureFreshAuth(ActorId actorId, CancellationToken cancellationToken)
    {
        var actor = registry.GetExecutionActor(actorId.Value);
        // Only an AGY process worker has a sign-in that can expire unnoticed.
        if (actor is not { WorkerClass: WorkerClass.Process, CliKind: CliKind.Antigravity }) return null;
        var snapshot = actor.ProbeSnapshot;
        // The stored snapshot is acceptable only when it is authenticated and still fresh.
        if (snapshot is { IsAuthenticated: true } && snapshot.ProbedAt >= clock.UtcNow - ProbeFreshnessWindow)
            return null;
        var adapter = adapters.Resolve(actor);
        if (adapter is null) return null;
        ProbeResult probe;
        try { probe = await adapter.ProbeAsync(cancellationToken); }
        catch (OperationCanceledException) { throw; }
        // The stored snapshot was already untrusted, so there is no fresh evidence to admit on:
        // a failed probe keeps the verdict admission itself gives for such a snapshot.
        catch { return new(false, null, new("probe_required", ErrorKind.unknown,
            $"A fresh authenticated probe could not be completed for actor '{actorId.Value}'. Probe again.")); }
        registry.UpdateProbe(actorId.Value, probe);
        if (probe.IsAuthenticated) return null;
        return new(false, null, new("auth_required", ErrorKind.auth,
            $"Actor '{actorId.Value}' requires sign-in. Sign in with 'agy acp --login' (the boss's step), then probe again."));
    }

    private ExecutionResult? CheckAdmission(TicketId ticketId, ActorId actorId, TicketStatus expected,
        out ExecutionActor? actor, out IWorkerAdapter? adapter)
    {
        actor = registry.GetExecutionActor(actorId.Value);
        // A manual actor needs no adapter; only process actors resolve one.
        adapter = actor is null || actor.WorkerClass != WorkerClass.Process ? null : adapters.Resolve(actor);
        if (actor?.CanAssign != true) return Failure("actor_unavailable", "Actor is not assignable.");
        if (actor.WorkerClass == WorkerClass.NonWorker)
            return Failure("actor_not_worker", $"Actor '{actorId.Value}' cannot be dispatched as a worker.");
        // Manual dispatch explicitly waives the probe gate and needs no adapter.
        if (actor.WorkerClass == WorkerClass.Process)
        {
            if (actor.ProbeSnapshot is not { IsAuthenticated: true, Error: null })
                return Failure("probe_required", $"An authenticated probe snapshot is required for actor '{actorId.Value}'.");
            if (adapter is null) return Failure("adapter_missing", "No adapter is registered for this CLI.");
        }
        var status = tickets.Get(ticketId)?.Status;
        if (status != expected && !(expected == TicketStatus.Interrupted && status == TicketStatus.Rejected)) return Failure("invalid_status", $"Ticket must be {expected}.");
        if (sessions.GetByTicket(ticketId).Any(s => s.EndedAt is null))
            return Failure("ticket_already_running", "Ticket already has an unfinished session.");
        if (sessions.GetUnfinishedByActor(actorId).Count >= actor.MaxConcurrency)
            return Failure("max_concurrency", "Actor concurrency limit reached.");
        if (tickets.GetAll().Any(t => t.Id != ticketId && t.Status == TicketStatus.InProgress))
            return Failure("workspace_busy", "The project workspace already has an in-progress ticket.");
        return null;
    }

    private async Task<ExecutionResult> AcceptSpawn(TicketId ticketId, ActorId actorId, CliKind cli,
        SpawnRequest request, SpawnResult spawned, string operation, ExecutionIntent intent, IDisposable owner,
        string? baseline = null, string? expectedId = null, string? bodyId = null)
    {
        if (observer is not null) await observer.Observe("adapter_returned", intent);
        if (!spawned.Succeeded)
        {
            // Adapter failure alone does not prove that no external work was launched.
            intents.Change(intent, "uncertain", clock.UtcNow, "adapter_rejected_launch_status_unknown", evidence: JsonSerializer.Serialize(spawned.Error));
            return new(false, null, spawned.Error);
        }
        intent = intents.Change(intent, "launching", clock.UtcNow, "capture_observed", observedId: spawned.SessionId);
        if (string.IsNullOrWhiteSpace(spawned.SessionId) || spawned.StartedAt is null || spawned.Completion is null || spawned.InterruptOwnedRun is null ||
            (expectedId is not null && expectedId != spawned.SessionId))
        {
            await RejectOwnedRun(intent, spawned);
            return Failure("invalid_session_capture", "Adapter returned an incomplete or different session capture.");
        }
        if (observer is not null) await observer.Observe("id_observed", intent);
        var session = new ExecutionSession(intent.ProposedAttemptId, spawned.SessionId, ticketId, actorId, cli,
            request.Model, spawned.StartedAt.Value,
            JsonSerializer.Serialize(new Provenance(operation,
                cli == CliKind.Antigravity || (cli == CliKind.OpenCode && request.Model.StartsWith("opencode/", StringComparison.Ordinal))
                    ? "adapter.confirmed_session_event+unmetered" : "adapter.confirmed_session_event", request)),
            ExternalSessionPk: bodyId, Operation: operation, WorkerPid: spawned.ProcessId);
        try
        {
            var transitioned = ticketing.TransitionWithPersistence(ticketId, TicketStatus.InProgress, actorId,
                () =>
                {
                    if (operation == "spawn" && sessions.ExternalSessionExists(spawned.SessionId))
                        throw new ExistingExternalSessionException();
                    var admission = CheckAdmission(ticketId, actorId, operation == "spawn" ? TicketStatus.Ready : TicketStatus.Interrupted, out _, out _);
                    if (admission is not null) throw new InvalidOperationException(admission.Error!.Code);
                    if (tickets.Get(ticketId)!.UpdatedAt.ToString("O") != intent.TicketVersion)
                        throw new InvalidOperationException("ticket_changed_since_reservation");
                    sessions.Create(session);
                    intents.Change(intent, "accepted", clock.UtcNow, "attempt_accepted", attempt: session.SessionId);
                }, sessionRef: spawned.SessionId, baselineJson: baseline);
            if (!transitioned.Success)
            {
                await RejectOwnedRun(intent, spawned);
                return Failure("transition_failed", transitioned.Error!);
            }
        }
        catch (ExistingExternalSessionException)
        {
            await RejectOwnedRun(intent, spawned);
            return Failure("external_session_exists", "A new spawn returned an already recorded external session ID. Use explicit resume.");
        }
        catch
        {
            // Inspect only after unwinding/rollback, never in an exception filter inside the transaction.
            // A notification may throw after commit: durable acceptance wins over the lost response.
            if (intents.Get(intent.IntentId)?.AttemptId != session.SessionId)
            {
                await RejectOwnedRun(intent, spawned);
                throw;
            }
        }
        if (observer is not null) await observer.Observe("accepted", intents.Get(intent.IntentId)!);
        // Gate prevents a fast completion from racing session insertion or interruption.
        session = sessions.Get(session.SessionId)!;
        workers.Add(session.SessionId, spawned);
        ownership.TryAdd(session.SessionId, owner);
        var completion = ObserveCompletion(session, spawned.Completion);
        return new(true, session, null, completion, intents.Get(intent.IntentId));
    }

    private async Task ObserveCompletion(ExecutionSession session, Task<WorkerCompletion> completionTask)
    {
        WorkerCompletion completion;
        try { completion = await completionTask; }
        catch (Exception ex)
        {
            await gate.WaitAsync();
            try { PreserveUncertainty(intents.ForAttempt(session.SessionId)); }
            finally
            {
                workers.Remove(session.SessionId);
                if (ownership.TryRemove(session.SessionId, out var owner)) RetainOrRelease(owner, intents.ForAttempt(session.SessionId));
                gate.Release();
            }
            throw new InvalidOperationException("Completion observation failed; execution remains uncertain.", ex);
        }
        if (observer is not null) await observer.Observe("completion_observed", intents.ForAttempt(session.SessionId)!);
        await gate.WaitAsync();
        try
        {
            if (sessions.Get(session.SessionId)?.EndedAt is not null) return;
            var error = completion.Error?.Kind ??
                (completion.ExitCode is not 0 && !completion.Interrupted ? ErrorKind.unknown : (ErrorKind?)null);
            void End()
            {
                sessions.End(session.SessionId, clock.UtcNow, completion.ExitCode, error,
                    completion.Interrupted ? "interrupted" : error is null ? "succeeded" : "failed");
                intents.Change(intents.ForAttempt(session.SessionId)!, "finished", clock.UtcNow,
                    "completion_observed", evidence: JsonSerializer.Serialize(completion), exitObservedAt: clock.UtcNow);
            }
            if (!completion.Interrupted && error is null)
            {
                intents.Atomic(() => { End(); return true; });
                if (observer is not null) await observer.Observe("finished", intents.ForAttempt(session.SessionId)!);
                return;
            }
            var target = error == ErrorKind.quota ? TicketStatus.OnHold : TicketStatus.Interrupted;
            var changed = ticketing.TransitionWithPersistence(session.TicketId, target, session.WorkerActorId, End,
                reason: error?.ToString() ?? "worker_interrupted");
            if (!changed.Success) throw new InvalidOperationException(changed.Error);
        }
        catch { PreserveUncertainty(intents.ForAttempt(session.SessionId)); throw; }
        finally
        {
            workers.Remove(session.SessionId);
            if (ownership.TryRemove(session.SessionId, out var owner)) RetainOrRelease(owner, intents.ForAttempt(session.SessionId));
            gate.Release();
        }
    }

    private async Task RejectOwnedRun(ExecutionIntent intent, SpawnResult spawned)
    {
        try
        {
            if (spawned.InterruptOwnedRun is null || spawned.Completion is null)
            { PreserveUncertainty(intent); return; }
            var stop = await spawned.InterruptOwnedRun(CancellationToken.None);
            if (!stop.Succeeded) { PreserveUncertainty(intent); return; }
            await spawned.Completion;
            intents.Change(intents.Get(intent.IntentId)!, "abandoned", clock.UtcNow, "stopped_before_accept");
        }
        catch { PreserveUncertainty(intent); throw; }
    }

    private void RetainOrRelease(IDisposable? owner, ExecutionIntent? intent)
    {
        if (owner is null) return;
        // An unresolved owner cannot silently hand its project ownership to another launch.
        // The durable intent continues fencing after process/service shutdown releases OS handles.
        if (intent is not null)
        {
            bool terminal;
            try { terminal = intents.Get(intent.IntentId)?.State is "finished" or "abandoned"; }
            catch { terminal = false; } // An unavailable ledger cannot prove safe release.
            if (!terminal) { unresolvedOwnership.Add(owner); return; }
        }
        owner.Dispose();
    }

    public void Dispose()
    {
        foreach (var pair in ownership)
            if (ownership.TryRemove(pair.Key, out var owner)) owner.Dispose();
        while (unresolvedOwnership.TryTake(out var owner)) owner.Dispose();
        GC.SuppressFinalize(this);
    }

    private static ExecutionResult Failure(string code, string message) =>
        new(false, null, new(code, ErrorKind.unknown, message));
}
