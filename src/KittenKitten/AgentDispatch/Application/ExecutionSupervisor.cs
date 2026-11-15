using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Application;

/// <summary>One singleton per project. Serializes admission, interruption and completion handling.</summary>
public sealed class ExecutionSupervisor(IWorkerAdapterResolver adapters, IExecutionRegistry registry,
    TicketingService ticketing, ITicketRepository tickets, ISessionRepository sessions,
    IBaselineCapture baselines, IClock clock)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<Guid, SpawnResult> workers = [];
    private sealed class ExistingExternalSessionException : Exception;
    private sealed record Provenance(string Operation, string Capture, SpawnRequest Request);

    public async Task<ExecutionResult> StartExecution(TicketId ticketId, ActorId actorId, SpawnRequest request,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var rejected = CheckAdmission(ticketId, actorId, TicketStatus.Ready, out var actor, out var adapter);
            if (rejected is not null) return rejected;
            if (request.TicketId != ticketId.Value) return Failure("ticket_mismatch", "Request ticket ID differs.");
            var baseline = await baselines.CaptureAsync(request.WorkingDirectory, cancellationToken);
            if (baseline is null) return Failure("baseline_unavailable", "Git baseline could not be captured.");
            var recorded = ticketing.RecordBaseline(ticketId, baseline);
            if (!recorded.Success) return Failure("baseline_rejected", recorded.Error!);
            var spawned = await adapter!.SpawnAsync(request, cancellationToken);
            return await AcceptSpawn(ticketId, actorId, actor!.CliKind!.Value, request, spawned, "spawn");
        }
        finally { gate.Release(); }
    }

    public async Task<ExecutionResult> ResumeExecution(TicketId ticketId, ActorId actorId,
        CancellationToken cancellationToken = default, string? promptReference = null)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var rejected = CheckAdmission(ticketId, actorId, TicketStatus.Interrupted, out var actor, out var adapter);
            if (rejected is not null) return rejected;
            var previous = sessions.GetByTicket(ticketId).LastOrDefault();
            if (previous is null) return Failure("session_missing", "No recorded session to resume.");
            if (previous.WorkerActorId != actorId || previous.CliKind != actor!.CliKind)
                return Failure("session_owner_mismatch", "Recorded session belongs to another actor or CLI.");
            Provenance? provenance;
            try { provenance = JsonSerializer.Deserialize<Provenance>(previous.CaptureProvenance); }
            catch (JsonException) { return Failure("resume_context_missing", "Recorded invocation context is invalid."); }
            if (provenance?.Request is null || provenance.Request.TicketId != ticketId.Value)
                return Failure("resume_context_missing", "Recorded invocation context is missing or belongs to another ticket.");
            var request = promptReference is null ? provenance.Request : provenance.Request with { PromptReference = promptReference };
            // No writes, including baseline or events, precede adapter existence verification.
            var resumed = await adapter!.ResumeAsync(new(previous.ExternalSessionId, request.WorkingDirectory,
                request.Sandbox, previous.Model, request.PromptReference), cancellationToken);
            return await AcceptSpawn(ticketId, actorId, previous.CliKind, request, resumed, "resume",
                previous.ExternalSessionId, previous.ExternalSessionPk);
        }
        finally { gate.Release(); }
    }

    public async Task<ExecutionResult> InterruptExecution(TicketId ticketId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var session = sessions.GetByTicket(ticketId).SingleOrDefault(s => s.EndedAt is null);
            if (session is null) return Failure("session_not_running", "No unfinished session for this ticket.");
            if (!workers.TryGetValue(session.SessionId, out var worker) || worker.InterruptOwnedRun is null)
                return Failure("run_not_owned", "This supervisor does not own the recorded attempt's Run.");
            var result = await worker.InterruptOwnedRun(cancellationToken);
            if (!result.Succeeded) return new(false, null, result.Error);
            var completion = await worker.Completion!;
            var transition = ticketing.TransitionWithPersistence(ticketId, TicketStatus.Interrupted,
                session.WorkerActorId, () => sessions.End(session.SessionId, clock.UtcNow, completion.ExitCode, completion.Error?.Kind, "interrupted"),
                reason: "interrupt_requested");
            return transition.Success ? new(true, sessions.Get(session.SessionId), null)
                : Failure("transition_failed", transition.Error!);
        }
        finally { gate.Release(); }
    }

    public async Task<ProbeResult> ProbeActor(ActorId actorId, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var actor = registry.GetExecutionActor(actorId.Value)
                ?? throw new KeyNotFoundException("Actor is not registered.");
            var adapter = actor.CliKind is { } cli ? adapters.Resolve(cli) : null;
            if (adapter is null) throw new InvalidOperationException("No adapter is registered for this actor.");
            var probe = await adapter.ProbeAsync(cancellationToken);
            registry.UpdateProbe(actorId.Value, probe);
            return probe;
        }
        finally { gate.Release(); }
    }

    private ExecutionResult? CheckAdmission(TicketId ticketId, ActorId actorId, TicketStatus expected,
        out ExecutionActor? actor, out IWorkerAdapter? adapter)
    {
        actor = registry.GetExecutionActor(actorId.Value);
        adapter = actor?.CliKind is { } cli ? adapters.Resolve(cli) : null;
        if (actor?.CanAssign != true) return Failure("actor_unavailable", "Actor is not assignable.");
        if (actor.ProbeSnapshot is not { IsAuthenticated: true, Error: null })
            return Failure("probe_required", "An authenticated probe snapshot is required.");
        if (adapter is null) return Failure("adapter_missing", "No adapter is registered for this CLI.");
        var status = tickets.Get(ticketId)?.Status;
        if (status != expected && !(expected == TicketStatus.Interrupted && status == TicketStatus.Rejected)) return Failure("invalid_status", $"Ticket must be {expected}.");
        if (sessions.GetByTicket(ticketId).Any(s => s.EndedAt is null))
            return Failure("ticket_already_running", "Ticket already has an unfinished session.");
        if (sessions.GetUnfinishedByActor(actorId).Count >= actor.MaxConcurrency)
            return Failure("max_concurrency", "Actor concurrency limit reached.");
        if (tickets.GetAll().Any(t => t.Id != ticketId && t.Status == TicketStatus.InProgress))
            return Failure("workspace_busy", "The project workspace already has an in_progress ticket.");
        return null;
    }

    private async Task<ExecutionResult> AcceptSpawn(TicketId ticketId, ActorId actorId, CliKind cli,
        SpawnRequest request, SpawnResult spawned, string operation, string? expectedId = null, string? bodyId = null)
    {
        if (!spawned.Succeeded) return new(false, null, spawned.Error);
        if (string.IsNullOrWhiteSpace(spawned.SessionId) || spawned.StartedAt is null || spawned.Completion is null || spawned.InterruptOwnedRun is null ||
            (expectedId is not null && expectedId != spawned.SessionId))
        {
            await Cleanup(spawned);
            return Failure("invalid_session_capture", "Adapter returned an incomplete or different session capture.");
        }
        var session = new ExecutionSession(Guid.NewGuid(), spawned.SessionId, ticketId, actorId, cli,
            request.Model, spawned.StartedAt.Value,
            JsonSerializer.Serialize(new Provenance(operation, "adapter.confirmed_session_event", request)),
            ExternalSessionPk: bodyId, Operation: operation);
        try
        {
            var transitioned = ticketing.TransitionWithPersistence(ticketId, TicketStatus.InProgress, actorId,
                () =>
                {
                    if (operation == "spawn" && sessions.ExternalSessionExists(spawned.SessionId))
                        throw new ExistingExternalSessionException();
                    sessions.Create(session);
                }, sessionRef: spawned.SessionId);
            if (!transitioned.Success)
            {
                await Cleanup(spawned);
                return Failure("transition_failed", transitioned.Error!);
            }
        }
        catch (ExistingExternalSessionException)
        {
            await Cleanup(spawned);
            return Failure("external_session_exists", "A new spawn returned an already recorded external session ID. Use explicit resume.");
        }
        catch
        {
            await Cleanup(spawned);
            throw;
        }
        // Gate prevents a fast completion from racing session insertion or interruption.
        session = sessions.Get(session.SessionId)!;
        workers.Add(session.SessionId, spawned);
        var completion = ObserveCompletion(session, spawned.Completion);
        return new(true, session, null, completion);
    }

    private async Task ObserveCompletion(ExecutionSession session, Task<WorkerCompletion> completionTask)
    {
        WorkerCompletion completion;
        try { completion = await completionTask; }
        catch (Exception ex)
        {
            completion = new(null, true, new("completion_failed", ErrorKind.unknown, ex.Message, ""), [], []);
        }
        await gate.WaitAsync();
        try
        {
            if (sessions.Get(session.SessionId)?.EndedAt is not null) return;
            var error = completion.Error?.Kind ??
                (completion.ExitCode is not 0 && !completion.Interrupted ? ErrorKind.unknown : (ErrorKind?)null);
            void End() => sessions.End(session.SessionId, clock.UtcNow, completion.ExitCode, error,
                completion.Interrupted ? "interrupted" : error is null ? "succeeded" : "failed");
            if (!completion.Interrupted && error is null) { End(); return; }
            var target = error == ErrorKind.quota ? TicketStatus.OnHold : TicketStatus.Interrupted;
            var changed = ticketing.TransitionWithPersistence(session.TicketId, target, session.WorkerActorId, End,
                reason: error?.ToString() ?? "worker_interrupted");
            if (!changed.Success) throw new InvalidOperationException(changed.Error);
        }
        finally { workers.Remove(session.SessionId); gate.Release(); }
    }

    private static async Task Cleanup(SpawnResult spawned)
    {
        if (spawned.InterruptOwnedRun is { } interrupt) await interrupt(CancellationToken.None);
    }

    private static ExecutionResult Failure(string code, string message) =>
        new(false, null, new(code, ErrorKind.unknown, message, ""));
}
