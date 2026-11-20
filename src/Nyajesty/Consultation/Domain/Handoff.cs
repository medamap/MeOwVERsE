using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Domain;

public sealed record HandoffInputs(string InstructionPath, string ArchivePath, string? LastEventId,
    long LastEventSequence, string[] UnconfirmedManualEventIds);
public interface IHandoffSource
{
    HandoffInputs Read(TicketId ticket);
    IReadOnlySet<Guid> EventsAfter(long sequence);
}
public sealed record HandoffManifest(Guid HandoffId, string TicketId, ContextStamp Stamp,
    string ArchiveReference, string[] UnconfirmedManualEventIds, IReadOnlyDictionary<string, string> FileHashes);
public sealed record GeneratedHandoff(string Directory, HandoffManifest Manifest);
public sealed record HandoffStatus(bool Confirmed, bool AuditReady, Guid? ConfirmationEventId, string[] UnconfirmedManualEventIds,
    string[] ManualEventsSinceHandoff, Guid[] AuditEventsWithoutConfirmation)
{
    public bool HasHandoff { get; init; } = true;
    public Guid[] MaterialEventsSinceHandoff { get; init; } = [];
    public string State => !HasHandoff ? "no_handoff" : !Confirmed ? "not_confirmed" : !AuditReady ? "stale" : "audit_ready";
}

public sealed class HandoffNotReadyException(string message) : InvalidOperationException(message);
