using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Verification.Domain;

namespace MeOwVERsE.KittenKitten.Verification.Application;

public sealed class VerificationService(ITicketRepository tickets, IReportRepository reports,
    ITicketEventStore events, IEnumerable<IClaimVerifier> verifiers, IClock clock,
    ITicketingTransaction transactions, TicketingService ticketing, DocumentVersionStore documents,
    IManualSessionCompletion? manualSessions = null)
{
    private readonly IReadOnlyDictionary<ClaimKind, IClaimVerifier> verifiers = verifiers.ToDictionary(v => v.Kind);

    public async Task<Report> RegisterReport(TicketId ticketId, ActorId submittedBy, string bodyRef,
        IReadOnlyList<Claim> claims, string workspaceRoot, CancellationToken cancellationToken = default, bool markProcessed = false, string? mewMewRoot = null)
    {
        _ = new ActorId(submittedBy.Value);
        DocumentSnapshotStore.ValidateRef(bodyRef);
        ArgumentNullException.ThrowIfNull(claims);
        // JSON roundtrip freezes caller-owned arrays (including set expectations) before verification.
        var frozen = ClaimsJson.Deserialize(ClaimsJson.Serialize(claims));
        ValidateTicket(ticketId, frozen.Count);
        if (!Directory.Exists(workspaceRoot)) throw new ArgumentException("Workspace must exist.", nameof(workspaceRoot));
        var results = new List<VerificationResult>();
        for (var i = 0; i < frozen.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var claim = frozen[i];
            var actual = verifiers.TryGetValue(claim.Kind, out var verifier)
                ? await verifier.Verify(claim, workspaceRoot, cancellationToken)
                : ClaimMeasurement.From(false, new { Error = "No verifier registered." });
            results.Add(new(Guid.NewGuid(), i, actual.Matches, actual.ActualValue, clock.UtcNow));
        }
        cancellationToken.ThrowIfCancellationRequested();
        // No await inside the shared synchronous SQLite transaction. Recheck status after command execution.
        Report? report = null;
        void Save()
        {
            ValidateTicket(ticketId, frozen.Count);
            documents.Capture(bodyRef, mewMewRoot ?? Path.Combine(workspaceRoot, "MewMew"), submittedBy, "report");
            var now = clock.UtcNow;
            report = reports.Save(new(Guid.NewGuid(), ticketId, 0, bodyRef, frozen, submittedBy, now), results);
            events.Append(new(Guid.NewGuid(), now, submittedBy, ticketId, TicketEventKind.ReportRegistered, ReportId: report.ReportId));
            events.Append(new(Guid.NewGuid(), now, submittedBy, ticketId, TicketEventKind.VerificationCompleted, ReportId: report.ReportId));
            // A manual session ends with the report that completes its work, in the same transaction.
            manualSessions?.CompleteManualSession(ticketId, report.ReportId, now);
        }
        if (markProcessed)
        {
            var changed = ticketing.TransitionWithPersistence(ticketId, TicketStatus.Processed, submittedBy, Save);
            if (!changed.Success) throw new InvalidOperationException(changed.Error);
        }
        else
        {
            using var transaction = transactions.Begin();
            Save();
            transaction.Commit();
        }
        return report!;
    }

    /// <summary>Completion and agreement are separate: mismatches are reviewable; unverified reports are not.</summary>
    public bool HasCompletedVerification(Guid reportId)
    {
        var report = reports.Get(reportId);
        if (report is null) return false;
        var results = reports.GetResults(reportId);
        return results.Count == report.Claims.Count && results.Select(r => r.ClaimIndex).Order().SequenceEqual(Enumerable.Range(0, report.Claims.Count))
            && events.GetAll().Any(e => e.ReportId == reportId && e.EventKind == TicketEventKind.VerificationCompleted);
    }

    public bool IsVerified(Guid reportId) => HasCompletedVerification(reportId) && reports.GetResults(reportId).All(r => r.Matches);

    private void ValidateTicket(TicketId id, int count)
    {
        var ticket = tickets.Get(id) ?? throw new InvalidOperationException("Ticket does not exist.");
        if (ticket.Status != TicketStatus.InProgress) throw new InvalidOperationException("Report requires an in_progress ticket.");
        if (count == 0 && ticket.Kind is not (TicketKind.Survey or TicketKind.Question))
            throw new ArgumentException("A report requires claims except for survey/question tickets.");
    }
}
