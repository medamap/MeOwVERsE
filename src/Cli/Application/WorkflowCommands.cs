using MeOwVERsE.KittenKitten.Common.Domain;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Common.Application;
using MeOwVERsE.Cli.Infrastructure;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.KittenKitten.Verification.Domain;

namespace MeOwVERsE.Cli.Application;

public sealed record ArchiveWarning(string Message, string ActionToken, string[] Files);
public sealed record WorkflowCorrectionResult(Correction Correction, bool EscalationWarning);
public sealed record WorkflowVerdictResult(Verdict Verdict, int RejectCount, bool EscalationWarning,
    string ActionToken, ArchiveRecord? Archive, ArchiveWarning? ArchiveWarning);

public sealed record WorkflowPaths(string Workspace, string MewMew, string ExecutionScope);

/// <summary>Composition-level use cases. State rules, verification and ledgers belong to their services.</summary>
public sealed class WorkflowCommands(ExecutionSupervisor execution, VerificationService verification,
    JudgmentService judgment, ZipDeKure archives, RegistryService registry, ITicketRepository tickets,
    IReportRepository reports, IVerdictLedger verdicts, WorkflowPaths paths, IClock clock, HandoffService handoff,
    IArchiveRepository archiveIndex, DelegationService? delegations = null, ContextService? contextFiles = null,
    IProgressWindStore? progressWindStore = null, UserLanguageService? languages = null,
    ICorrectionStore? corrections = null, IParticipantRepository? participants = null)
{
    /// <summary>Model recorded for a manual session when the caller omits one.</summary>
    private const string ManualModel = "manual";

    public async Task<ExecutionSession> Spawn(TicketId id, ActorId actor, string? model, string sandbox, string? prompt, string? progressWind = null)
    {
        var wind = ProgressService.ValidateWind(progressWind ?? progressWindStore?.Get() ?? "calm");
        var ticket = Required(id);
        // A manual actor has no probed model; its session records the manual dispatch model.
        // A non-worker actor is refused by the supervisor with an explicit code, so it needs no model.
        model ??= registry.GetActor(actor) is { } registered ? registered.ActorKind switch
        {
            ActorKind.Manual => ManualModel,
            ActorKind.Cli or ActorKind.Api => registered.AllowedModels.FirstOrDefault()
                ?? throw new ArgumentException("Actor has no probed model; specify --model."),
            _ => string.Empty
        } : throw new ArgumentException("Actor has no probed model; specify --model.");
        // CORRECT-1 D-3 fixes the entrance composition: (1) the ticket's own instruction,
        // (2) the operator's explicit prompt as its own section, (3) every pending correction
        // in registration order, (4) the failure lessons, (5) the progress wind, (6) the
        // language section, (7) the staging section. An explicit prompt no longer supersedes
        // a stored correction: corrections are always delivered (design 5.2).
        var pending = PendingCorrections(id);
        var composed = ticket.InstructionRef
            ?? throw new ArgumentException("Ticket requires an instruction reference.");
        if (prompt is not null)
            composed += "\n\n# Operator instruction\n" + prompt;
        for (var i = 0; i < pending.Count; i++)
            composed += CorrectionSection(pending[i], i + 1);
        if (contextFiles is not null)
        {
            var generated = await contextFiles.RegenerateAsync();
            var lessons = generated.Files["30_open_items.md"];
            if (lessons.Contains("失敗経験:", StringComparison.Ordinal))
                composed += "\n\n# 委任と失敗経験\n" + lessons;
        }
        if (wind != "calm")
            composed += ProgressSection(id, actor, wind);
        var language = languages?.Refresh();
        if (language?.Language is not null) composed += language.WorkerSection;
        // The staging area is the place the worker writes its deliverables. It rides in its own
        // section, so the worker never has to guess where to put them.
        var staging = WorkerStagingDirectory.For(paths.Workspace, id.Value);
        composed += StagingSection(staging);
        var result = await execution.StartExecution(id, actor, new(id.Value,
            ticket.InstructionRef, paths.Workspace, sandbox, model, composed, staging));
        // The consumption is fixed at acceptance: a launch that failed before it leaves them pending.
        var session = await Complete(id, result);
        foreach (var correction in pending)
            corrections!.MarkConsumed(correction.CorrectionId, CorrectionState.Delivered,
                session.SessionId.ToString("D"), clock.UtcNow);
        return session;
    }

    /// <summary>The section that names the staging area the worker writes its deliverables into.</summary>
    private static string StagingSection(string staging) =>
        "\n\n# Staging directory\n" + staging +
        "\nWrite your deliverables under this directory. It is prepared for this run and is the only place outside the working directory you may write to.";

    /// <summary>One pending correction as its own entrance section, numbered in registration
    /// order (design 5.1 step 3).</summary>
    private static string CorrectionSection(Correction correction, int number)
    {
        var origin = correction.Source == CorrectionSource.Verdict
            ? "verdict " + (correction.VerdictId ?? correction.CorrectionId).ToString("D")
            : "manual by " + correction.Author;
        return $"\n\n# Correction {number} (id: {correction.CorrectionId:D}, origin: {origin})\n" +
            correction.Prompt + "\nThis correction is delivered to this run.";
    }

    /// <summary>The pending corrections of a ticket, in registration order.</summary>
    private List<Correction> PendingCorrections(TicketId id) =>
        corrections is null ? [] :
            corrections.GetByTicket(id).Where(c => c.State == CorrectionState.Pending).ToList();

    /// <summary>Closes the corrections still pending on a ticket that reached a terminal state
    /// (accepted or cancelled): they have nowhere left to be delivered (design 5.4 path 3).</summary>
    public void ClosePendingCorrections(TicketId id) =>
        corrections?.SupersedePending(id, clock.UtcNow);

    private static string ProgressSection(TicketId id, ActorId actor, string wind)
    {
        // Actor IDs are free text; quote unusual values as one shell argument.
        var actorArgument = actor.Value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
            ? actor.Value : "'" + actor.Value.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
        return $"""


            # In-flight progress reporting ({wind})
            Run from your working directory, replacing <n> and <one line>:
            kk progress {id.Value} --actor {actorArgument} --percent <n> --note "<one line>"

            Classify your own ticket's size and use this cadence:
            | Ticket size | Report cadence |
            | --- | --- |
            | Small | Every 50% (or only at completion) |
            | Medium | Every 25% |
            | Large | Every 10% or 5% |

            Write one line on what you are building now, in the form `[42%] …`.
            """ + (wind == "gout" ? "\nAlso include problems encountered, impressions, and current state." : "") +
            "\nProgress is self-reported: recorded and displayed, never verified or gated. Report while the ticket is InProgress; keep notes within 1–500 characters.";
    }

    public async Task<ExecutionSession> Resume(TicketId id, ActorId actor, string? prompt = null,
        string? promptFile = null, string? model = null)
    {
        Required(id);
        // The prompt and the prompt file are mutually exclusive: an operator gives one instruction.
        if (prompt is not null && promptFile is not null)
            throw new ArgumentException("Supply exactly one of --prompt or --prompt-file.");
        // A prompt file is read before anything is written: an unreadable file changes no state.
        string? instruction = prompt;
        if (promptFile is not null)
        {
            try { instruction = await File.ReadAllTextAsync(promptFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { throw new ArgumentException($"Prompt file could not be read: {promptFile} ({ex.Message})", ex); }
        }
        // A whitespace-only instruction is an operator mistake, not a silent no-op.
        if (instruction is not null && string.IsNullOrWhiteSpace(instruction))
            throw new ArgumentException("The operator instruction must not be blank.");
        // Every pending correction rides in the context, in registration order, whether or
        // not the operator also gave an instruction (design 5.5).
        var pending = PendingCorrections(id);
        var firstVerdict = pending.FirstOrDefault(c => c.Source == CorrectionSource.Verdict);
        // The staging area is the place the worker writes its deliverables. The context names it,
        // so the worker never has to guess where to put them.
        var staging = WorkerStagingDirectory.For(paths.Workspace, id.Value);
        // Persist the exact rejection and report references passed to the recorded session.
        var context = new
        {
            ticket = id.Value,
            instruction_ref = Required(id).InstructionRef,
            staging_dir = staging,
            reports = reports.GetByTicket(id).Select(r => new { r.ReportId, r.BodyRef }),
            failure_context = contextFiles is null ? null : (await contextFiles.RegenerateAsync()).Files["30_open_items.md"],
            rejections = verdicts.GetByTicket(id).Where(v => v.Decision == VerdictDecision.Reject)
                .Select(v => new { v.VerdictId, v.ReasonCode, v.Reason, v.ReasonLocation }),
            operator_instruction = instruction,
            // Compat for one release: the first verdict-born correction, as before.
            verdict_instruction = firstVerdict is null ? null : new
            {
                verdict_id = (firstVerdict.VerdictId ?? firstVerdict.CorrectionId).ToString("D"),
                prompt = firstVerdict.Prompt
            },
            corrections = pending.Select(c => new
            {
                correction_id = c.CorrectionId.ToString("D"),
                source = c.Source == CorrectionSource.Verdict ? "verdict" : "manual",
                author = c.Author,
                prompt = c.Prompt
            }).ToArray()
        };
        var directory = Path.Combine(paths.MewMew, "Context", id.Value);
        Directory.CreateDirectory(directory);
        var reference = Path.Combine(directory, $"resume-{Guid.NewGuid():N}.json");
        File.WriteAllText(reference, JsonSerializer.Serialize(context));
        var result = await execution.ResumeExecution(id, actor, promptReference: reference, modelOverride: model,
            stagingDirectory: staging);
        // The consumption is fixed at acceptance: a launch that failed before it leaves the prompt pending.
        var session = await Complete(id, result);
        foreach (var correction in pending)
            corrections!.MarkConsumed(correction.CorrectionId, CorrectionState.Delivered,
                session.SessionId.ToString("D"), clock.UtcNow);
        return session;
    }

    public async Task<ExecutionSession> Interrupt(TicketId id)
    {
        // A manual session has no supervising process: the interruption is recorded directly.
        // Process sessions keep the named-pipe path to the foreground execution owner.
        if (execution.GetOpenSession(id) is { CliKind: CliKind.Manual })
        {
            var recorded = await execution.InterruptExecution(id);
            if (!recorded.Succeeded)
                throw new FrameworkErrorException(recorded.Error ?? ErrorMapper.UnexpectedError,
                    $"{recorded.Error?.Code}: {recorded.Error?.Message}");
            return recorded.Session!;
        }
        return await ExecutionCommandChannel.Interrupt(paths.ExecutionScope, id);
    }

    private async Task<ExecutionSession> Complete(TicketId id, ExecutionResult result)
    {
        if (!result.Succeeded) throw new FrameworkErrorException(result.Error ?? ErrorMapper.UnexpectedError,
            $"{result.Error?.Code}: {result.Error?.Message}");
        // Own the worker until completion; a second CLI can request interruption through this channel.
        using var finished = new CancellationTokenSource();
        var channel = ExecutionCommandChannel.Serve(paths.ExecutionScope, id, () => execution.InterruptExecution(id), finished.Token);
        try { if (result.Completion is not null) await result.Completion; }
        finally { finished.Cancel(); await channel; }
        return result.Session!;
    }

    public async Task<object> Report(TicketId id, ActorId actor, string file, string? claims)
    {
        Required(id);
        var parsed = claims is null ? Array.Empty<Claim>() : ClaimsJson.Deserialize(File.ReadAllText(claims));
        var relative = $"Reports/{id.Value}/{Guid.NewGuid():N}.md";
        var target = Path.Combine(paths.MewMew, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target, overwrite: false);
        Report report;
        try
        {
            report = await verification.RegisterReport(id, actor, relative, parsed, paths.Workspace, markProcessed: true, mewMewRoot: paths.MewMew);
        }
        catch { File.Delete(target); throw; }
        // Preservation starts only after the report, verification and state events have committed.
        var results = reports.GetResults(report.ReportId);
        var verified = verification.IsVerified(report.ReportId);
        var token = $"report_{report.ReportId:N}";
        var preservation = AutoArchive(id, token, new { report, verifications = results, verified }, target);
        return new { report, verifications = results, verified, action_token = token,
            archive = preservation.Archive, archive_warning = preservation.Warning };
    }

    public WorkflowVerdictResult Review(TicketId id, ActorId actor, string model, string session, string reason)
    {
        var report = reports.GetByTicket(id).LastOrDefault() ?? throw new InvalidOperationException("Review requires a report.");
        if (!verification.HasCompletedVerification(report.ReportId))
            throw new InvalidOperationException("Review requires completed verification.");
        var recorded = judgment.Submit(new(Guid.NewGuid(), id, VerdictStage.Stage1, VerdictDecision.Accept,
            null, reason, actor, model, session, clock.UtcNow));
        return ArchiveVerdict(id, "review", recorded, report);
    }

    public WorkflowVerdictResult Verdict(TicketId id, ActorId actor, VerdictDecision result, string reason,
        string model, string session, string? code, string? location, Guid? reverses,
        string? prompt = null, string? promptFile = null)
    {
        // The prompt is validated before anything is written: a wrong usage changes no state.
        var instruction = ReadPrompt(result, prompt, promptFile);
        handoff.RequireAuditReady(id, actor, session);
        // A newer verdict defines the ground to work from again, so the previous instruction is
        // superseded and the new one waits for the next execution of the ticket.
        var recorded = judgment.SubmitWithPrompt(new(Guid.NewGuid(), id, VerdictStage.FinalAudit, result, code, reason,
            actor, model, session, clock.UtcNow, reverses, location), instruction);
        return ArchiveVerdict(id, "verdict", recorded, reports.GetByTicket(id).LastOrDefault());
    }

    /// <summary>Reads the instruction written with a verdict. Only a rejection carries one, and the
    /// two forms are mutually exclusive. A wrong usage is an argument error, never a silent no-op.</summary>
    private static string? ReadPrompt(VerdictDecision result, string? prompt, string? promptFile)
    {
        if (prompt is null && promptFile is null) return null;
        if (result != VerdictDecision.Reject)
            throw new ArgumentException("Only a reject verdict accepts --prompt or --prompt-file.");
        if (prompt is not null && promptFile is not null)
            throw new ArgumentException("Supply exactly one of --prompt or --prompt-file.");
        string? instruction = prompt;
        if (promptFile is not null)
        {
            try { instruction = File.ReadAllText(promptFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { throw new ArgumentException($"Prompt file could not be read: {promptFile} ({ex.Message})", ex); }
        }
        // A whitespace-only instruction is an operator mistake, not a silent no-op.
        if (string.IsNullOrWhiteSpace(instruction))
            throw new ArgumentException("The verdict prompt must not be blank.");
        return instruction;
    }

    /// <summary>Registers a correction instruction outside a verdict (CORRECT-1): the auditor's
    /// instrument for steering work that is still running. The correction waits as pending and the
    /// next execution of the ticket receives it (the entrance rules are CORRECT-1-IMPL-3).</summary>
    public WorkflowCorrectionResult Correct(TicketId id, ActorId actor, string? prompt, string? promptFile,
        string? supersedes)
    {
        var text = ReadCorrectionPrompt(prompt, promptFile);
        var ticket = tickets.Get(id) ?? throw new KeyNotFoundException("Ticket does not exist.");
        if (ticket.Status is not (TicketStatus.InProgress or TicketStatus.Processed or TicketStatus.InReview
            or TicketStatus.Rejected or TicketStatus.Interrupted or TicketStatus.OnHold))
            throw new InvalidOperationException(
                $"A correction can only be registered while the ticket is in progress, processed, in review, rejected, interrupted or on hold; the ticket is {ticket.Status.ToWireName()}.");
        RequireCorrectionActor(ticket, actor);
        var store = corrections ?? throw new InvalidOperationException("Corrections are not configured for this host.");
        Correction? supersedeTarget = null;
        if (supersedes is not null)
        {
            if (!Guid.TryParse(supersedes, out var targetId))
                throw new ArgumentException("--supersedes must name a correction id.");
            supersedeTarget = store.GetByTicket(id).FirstOrDefault(c => c.CorrectionId == targetId)
                ?? throw new ArgumentException("The correction named by --supersedes does not belong to this ticket.");
            if (supersedeTarget.State != CorrectionState.Pending)
                throw new InvalidOperationException("Only a pending correction can be superseded.");
        }
        // The warning mirrors the verdict escalation warning: two delivered corrections that did
        // not land are a signal to change approach, not a gate on registering another one.
        var warning = store.CountByState(id).Delivered >= 2;
        var now = clock.UtcNow;
        var correction = new Correction(Guid.NewGuid(), id, CorrectionSource.Manual, null, actor.Value, null,
            text, CorrectionState.Pending, null, null, now, now);
        if (supersedeTarget is not null) store.SupersedeOne(supersedeTarget.CorrectionId, correction.CorrectionId, now);
        store.InsertPending(correction);
        return new(correction, warning);
    }

    /// <summary>The gate for registering a correction: the boss, a top-level auditor, or the actor
    /// bound to the ticket's auditor participant — the same people who may judge the ticket.</summary>
    private void RequireCorrectionActor(Ticket ticket, ActorId actor)
    {
        if (registry.IsBoss(actor)) return;
        var registered = registry.GetActor(actor);
        if (registered is { State: ActorState.Active } &&
            registered.SkillTags.Contains(ConsultService.TopLevelTag, StringComparer.Ordinal)) return;
        if (ticket.AuditorParticipant is { } auditor && participants is not null &&
            participants.GetActors(auditor).Contains(actor)) return;
        throw new UnauthorizedAccessException(
            "Only the ticket's auditor, a top-level auditor or the boss may register a correction.");
    }

    /// <summary>Reads the correction text. Exactly one of the two forms, never blank — the same
    /// discipline as the verdict prompt.</summary>
    private static string ReadCorrectionPrompt(string? prompt, string? promptFile)
    {
        if (prompt is null && promptFile is null)
            throw new ArgumentException("Supply --prompt or --prompt-file.");
        if (prompt is not null && promptFile is not null)
            throw new ArgumentException("Supply exactly one of --prompt or --prompt-file.");
        string? text = prompt;
        if (promptFile is not null)
        {
            try { text = File.ReadAllText(promptFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { throw new ArgumentException($"Prompt file could not be read: {promptFile} ({ex.Message})", ex); }
        }
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("The correction prompt must not be blank.");
        return text;
    }

    public WorkflowVerdictResult Accept(TicketId id, ActorId actor, string reason, string session, string? authorization = null)
    {
        var recorded = new BossAcceptanceService(registry, judgment, verdicts, clock, delegations).Accept(id, actor, reason, session, authorization, paths.Workspace);
        ClosePendingCorrections(id);
        return ArchiveVerdict(id, "accept", recorded, reports.GetByTicket(id).LastOrDefault());
    }

    private WorkflowVerdictResult ArchiveVerdict(TicketId id, string kind, RecordedVerdict recorded, Report? report)
    {
        var token = $"{kind}_{recorded.Verdict.VerdictId:N}";
        var preservation = AutoArchive(id, token, recorded,
            report is null ? [] : [Path.Combine(paths.MewMew, report.BodyRef)]);
        return new(recorded.Verdict, recorded.RejectCount, recorded.EscalationWarning,
            token, preservation.Archive, preservation.Warning);
    }

    private (ArchiveRecord? Archive, ArchiveWarning? Warning) AutoArchive(TicketId id, string token, object record, params string[] documents)
    {
        var recordPath = Path.Combine(paths.MewMew, "Actions", id.Value, token + ".json");
        var files = documents.Append(recordPath).ToArray();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(recordPath)!);
            // Keep the committed record available for the explicit archive retry path.
            using (var output = new FileStream(recordPath, FileMode.CreateNew, FileAccess.Write))
                JsonSerializer.Serialize(output, record);
            return (Archive(id, token, files), null);
        }
        catch (Exception ex)
        {
            return (null, new("Archive warning: action completed, but preservation failed: " + ex.Message, token, files));
        }
    }

    public ArchiveRecord RestoreArchive(Guid id, ActorId actor) => archives.RestoreArchive(id, actor);
    public ArchiveRecord PreserveArchive(Guid id, ActorId actor) => archives.PreserveArchive(id, actor);

    public ArchiveRecord Archive(TicketId id, string action, string[] files, string? summary = null)
    {
        if (files.Length == 0) throw new ArgumentException("Archive requires files.");
        var sources = files.SelectMany(input =>
        {
            var path = Path.GetFullPath(input, paths.Workspace);
            return Directory.Exists(path) ? Directory.GetFiles(path, "*", SearchOption.AllDirectories) : new[] { path };
        }).Select(path => new ArchiveSourceFile(Path.GetRelativePath(paths.Workspace, path).Replace('\\', '/'), path)).ToArray();
        // Preserve reusable explicit action kinds; UUID tokens name one workflow action.
        var separator = action.LastIndexOf('_');
        var workflowToken = separator > 0 && action[..separator] is "report" or "review" or "verdict" or "accept"
            && Guid.TryParseExact(action[(separator + 1)..], "N", out _);
        return workflowToken
            ? archives.BuildActionArchive(id, action, sources, summary)
            : archives.BuildArchive(id, action, sources, summary);
    }

    /// <summary>Searches the archive index. A null filter means "no filter on this field".</summary>
    public IReadOnlyList<ArchiveRecord> ListArchives(string? ticket = null, string? participant = null, string? summary = null)
    {
        var query = new ArchiveQuery(
            ticket is null ? null : new TicketId(ticket),
            participant is null ? null : new ParticipantId(participant),
            summary);
        return archiveIndex.Query(query);
    }

    private Ticket Required(TicketId id) => tickets.Get(id) ?? throw new ArgumentException("Ticket not found.");
}
