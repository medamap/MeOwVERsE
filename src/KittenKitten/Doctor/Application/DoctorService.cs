using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Doctor.Domain;

namespace MeOwVERsE.KittenKitten.Doctor.Application;

public sealed class DoctorService(IDoctorSource source, IManualOperationStore manual, ITicketEventStore events, IClock clock,
    MessageWatchDoctorHook? messageWatch = null)
{
    public IReadOnlyList<Diagnostic> Diagnose()
    {
        var now = clock.UtcNow;
        var findings = source.Diagnose(now).ToList();
        if (messageWatch is not null)
        {
            var buffer = messageWatch.GetBufferState();
            var trace = messageWatch.GetTraceState();
            if (buffer.CapacityDrops + buffer.RetentionDrops > 0)
                findings.Add(new("gateway-buffer-drops", "message-watch", "Gateway buffer messages were dropped.",
                    DiagnosticSeverity.Warning, $"capacity_drops={buffer.CapacityDrops}; retention_drops={buffer.RetentionDrops}"));
            if (trace.CountEvictions + trace.AgeEvictions + trace.DroppedRecords > 0)
                findings.Add(new("boundary-trace-drops", "message-watch", "Boundary records were evicted or could not be recorded.",
                    DiagnosticSeverity.Warning, $"count_evictions={trace.CountEvictions}; age_evictions={trace.AgeEvictions}; dropped_records={trace.DroppedRecords}"));
        }
        var history = events.GetAll();
        foreach (var juncture in GuidanceService.Detect(history).Where(j => j.Kind.RequiresBossPresentation() && j.Passed && !j.Presented))
            findings.Add(new("juncture-unpresented", juncture.Id, "Passed juncture has no WizardPresented event.",
                Evidence: $"kind={juncture.Kind}; source_event={juncture.SourceEventId}"));
        foreach (var started in history.Where(e => e.EventKind == TicketEventKind.VcsOperationStarted))
            if (!history.Any(e => e.EventKind is TicketEventKind.VcsOperationCompleted or TicketEventKind.VcsOperationFailed &&
                started.Vcs is { } intent && e.Vcs?.OperationId == intent.OperationId))
                findings.Add(new("vcs-intent-pending", started.EventId.ToString(), "VCS intent has no terminal event; inspect before retrying.", Evidence: $"operation={started.Vcs?.OperationId}"));
        foreach (var started in history.Where(e => e.EventKind == TicketEventKind.RollbackStarted))
            if (!history.Any(e => e.EventKind is TicketEventKind.RollbackCompleted or TicketEventKind.RollbackFailed &&
                started.Delegation?.RollbackId is { } rollback && e.Delegation?.RollbackId == rollback))
                findings.Add(new("rollback-intent-pending", started.EventId.ToString(), "Rollback intent has no terminal event; inspect before retrying.", Evidence: $"rollback={started.Delegation?.RollbackId}"));
        var pendingManual = manual.ListUnacknowledged();
        foreach (var entry in history.Where(e => pendingManual.Contains(e.EventId)))
            findings.Add(new("manual-unacknowledged", entry.EventId.ToString(), "Manual operation has not been acknowledged.", DiagnosticSeverity.Warning, $"event_kind={entry.EventKind}"));
        foreach (var ticket in source.ListStalled(now - TimeSpan.FromDays(1)))
            findings.Add(new("ticket-stalled", ticket.TicketId, ticket.Reason, DiagnosticSeverity.Warning, $"status={ticket.Status}; updated_at={ticket.UpdatedAt:O}"));
        return findings.Select(d => d with { Evidence = d.Evidence ?? d.Message }).ToArray();
    }
    public IReadOnlyList<StalledTicket> ListStalled(TimeSpan? age = null)
    {
        var duration = age ?? TimeSpan.FromDays(1);
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(age));
        return source.ListStalled(clock.UtcNow - duration);
    }
    public IReadOnlyList<TicketEvent> ListUnacknowledgedManualOps()
    {
        var pending = manual.ListUnacknowledged();
        return events.GetAll().Where(e => pending.Contains(e.EventId)).ToArray();
    }
    public void AcknowledgeManualOp(Guid eventId, ActorId actor) => manual.Acknowledge(eventId, actor, clock.UtcNow);
}
