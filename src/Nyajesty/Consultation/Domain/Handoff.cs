using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Domain;

public sealed record HandoffInputs(string InstructionPath, string ArchivePath, string? LastEventId,
    long LastEventSequence, string[] UnconfirmedManualEventIds);
public interface IHandoffSource { HandoffInputs Read(TicketId ticket); }
public sealed record HandoffManifest(Guid HandoffId, string TicketId, ContextStamp Stamp,
    string ArchiveReference, string[] UnconfirmedManualEventIds, IReadOnlyDictionary<string, string> FileHashes);
public sealed record GeneratedHandoff(string Directory, HandoffManifest Manifest);
public sealed record HandoffStatus(bool Confirmed, bool AuditReady, Guid? ConfirmationEventId, string[] UnconfirmedManualEventIds,
    string[] ManualEventsSinceHandoff, Guid[] AuditEventsWithoutConfirmation);
