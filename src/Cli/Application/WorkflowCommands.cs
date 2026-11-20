using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Common.Application;
using MeOwVERsE.Cli.Infrastructure;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.KittenKitten.Verification.Domain;

namespace MeOwVERsE.Cli.Application;

public sealed record WorkflowPaths(string Workspace, string MewMew, string ExecutionScope);

/// <summary>Composition-level use cases. State rules, verification and ledgers belong to their services.</summary>
public sealed class WorkflowCommands(ExecutionSupervisor execution, VerificationService verification,
    JudgmentService judgment, ZipDeKure archives, RegistryService registry, ITicketRepository tickets,
    IReportRepository reports, IVerdictLedger verdicts, WorkflowPaths paths, IClock clock, DelegationService? delegations = null, ContextService? contextFiles = null, IProgressWindStore? progressWindStore = null, UserLanguageService? languages = null)
{
    public async Task<ExecutionSession> Spawn(TicketId id, ActorId actor, string? model, string sandbox, string? prompt, string? progressWind = null)
    {
        var wind = ProgressService.ValidateWind(progressWind ?? progressWindStore?.Get() ?? "calm");
        var ticket = Required(id);
        model ??= registry.GetActor(actor)?.AllowedModels.FirstOrDefault()
            ?? throw new ArgumentException("Actor has no probed model; specify --model.");
        if (contextFiles is not null)
        {
            var generated = await contextFiles.RegenerateAsync();
            var lessons = generated.Files["30_open_items.md"];
            if (lessons.Contains("失敗経験:", StringComparison.Ordinal))
                prompt = (prompt ?? ticket.InstructionRef) + "\n\n# 委任と失敗経験\n" + lessons;
        }
        if (wind != "calm")
            prompt = (prompt ?? ticket.InstructionRef) + ProgressSection(id, actor, wind);
        var language = languages?.Refresh();
        if (language?.Language is not null) prompt = (prompt ?? ticket.InstructionRef) + language.WorkerSection;
        var result = await execution.StartExecution(id, actor, new(id.Value,
            ticket.InstructionRef ?? throw new ArgumentException("Ticket requires an instruction reference."),
            paths.Workspace, sandbox, model, prompt ?? ticket.InstructionRef));
        return await Complete(id, result);
    }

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

    public async Task<ExecutionSession> Resume(TicketId id, ActorId actor)
    {
        Required(id);
        // Persist the exact rejection and report references passed to the recorded session.
        var context = new
        {
            ticket = id.Value,
            instruction_ref = Required(id).InstructionRef,
            reports = reports.GetByTicket(id).Select(r => new { r.ReportId, r.BodyRef }),
            failure_context = contextFiles is null ? null : (await contextFiles.RegenerateAsync()).Files["30_open_items.md"],
            rejections = verdicts.GetByTicket(id).Where(v => v.Decision == VerdictDecision.Reject)
                .Select(v => new { v.VerdictId, v.ReasonCode, v.Reason, v.ReasonLocation })
        };
        var directory = Path.Combine(paths.MewMew, "Context", id.Value);
        Directory.CreateDirectory(directory);
        var reference = Path.Combine(directory, $"resume-{Guid.NewGuid():N}.json");
        File.WriteAllText(reference, JsonSerializer.Serialize(context));
        return await Complete(id, await execution.ResumeExecution(id, actor, promptReference: reference));
    }

    public Task<ExecutionSession> Interrupt(TicketId id) => ExecutionCommandChannel.Interrupt(paths.ExecutionScope, id);

    private async Task<ExecutionSession> Complete(TicketId id, ExecutionResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException($"{result.Error?.Code}: {result.Error?.Message}");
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
        try
        {
            var report = await verification.RegisterReport(id, actor, relative, parsed, paths.Workspace, markProcessed: true, mewMewRoot: paths.MewMew);
            return new { report, verifications = reports.GetResults(report.ReportId), verified = verification.IsVerified(report.ReportId) };
        }
        catch { File.Delete(target); throw; }
    }

    public RecordedVerdict Review(TicketId id, ActorId actor, string model, string session, string reason)
    {
        var report = reports.GetByTicket(id).LastOrDefault() ?? throw new InvalidOperationException("Review requires a report.");
        if (!verification.HasCompletedVerification(report.ReportId))
            throw new InvalidOperationException("Review requires completed verification.");
        return judgment.Submit(new(Guid.NewGuid(), id, VerdictStage.Stage1, VerdictDecision.Accept,
            null, reason, actor, model, session, clock.UtcNow));
    }

    public RecordedVerdict Verdict(TicketId id, ActorId actor, VerdictDecision result, string reason,
        string model, string session, string? code, string? location, Guid? reverses) =>
        judgment.Submit(new(Guid.NewGuid(), id, VerdictStage.FinalAudit, result, code, reason,
            actor, model, session, clock.UtcNow, reverses, location));

    public RecordedVerdict Accept(TicketId id, ActorId actor, string reason, string session, string? authorization = null)
    {
        return new BossAcceptanceService(registry, judgment, verdicts, clock, delegations).Accept(id, actor, reason, session, authorization, paths.Workspace);
    }

    public ArchiveRecord RestoreArchive(Guid id, ActorId actor) => archives.RestoreArchive(id, actor);
    public ArchiveRecord PreserveArchive(Guid id, ActorId actor) => archives.PreserveArchive(id, actor);

    public ArchiveRecord Archive(TicketId id, string action, string[] files)
    {
        if (files.Length == 0) throw new ArgumentException("Archive requires files.");
        var sources = files.SelectMany(input =>
        {
            var path = Path.GetFullPath(input, paths.Workspace);
            return Directory.Exists(path) ? Directory.GetFiles(path, "*", SearchOption.AllDirectories) : new[] { path };
        }).Select(path => new ArchiveSourceFile(Path.GetRelativePath(paths.Workspace, path).Replace('\\', '/'), path)).ToArray();
        return archives.BuildArchive(id, action, sources);
    }

    private Ticket Required(TicketId id) => tickets.Get(id) ?? throw new ArgumentException("Ticket not found.");
}
