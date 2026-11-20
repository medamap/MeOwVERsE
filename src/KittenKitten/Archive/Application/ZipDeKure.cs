using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Archive.Application;

public sealed class ZipDeKure(IArchiveRepository archives, IZipDeKureStorage storage,
    ITicketRepository tickets, ITicketEventStore events, ITicketingTransaction transactions, IClock clock)
{
    public ArchiveRecord BuildArchive(TicketId ticketId, string actionKind, IEnumerable<ArchiveSourceFile> files)
        => BuildArchive(ticketId, actionKind, files, reuseAction: false);

    // Workflow tokens identify a single committed action, unlike reusable manual action kinds.
    public ArchiveRecord BuildActionArchive(TicketId ticketId, string actionToken, IEnumerable<ArchiveSourceFile> files)
        => BuildArchive(ticketId, actionToken, files, reuseAction: true);

    private ArchiveRecord BuildArchive(TicketId ticketId, string actionKind, IEnumerable<ArchiveSourceFile> files, bool reuseAction)
    {
        ArgumentNullException.ThrowIfNull(files);
        // Action names are portable filename tokens; callers never supply the zip filename or sequence.
        if (string.IsNullOrEmpty(actionKind) || actionKind.Length > 64 ||
            !actionKind.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_'))
            throw new ArgumentException("Action must be a lowercase ASCII token (a-z, 0-9, _), at most 64 characters.", nameof(actionKind));
        var sources = files.ToArray();
        using var transaction = transactions.Begin();
        if (tickets.Get(ticketId) is null) throw new InvalidOperationException("Ticket does not exist.");
        if (reuseAction && archives.GetByTicket(ticketId).FirstOrDefault(a => a.ActionKind == actionKind) is { } existing)
        {
            transaction.Commit();
            return existing;
        }
        var seq = archives.NextSequence(ticketId);
        var created = clock.UtcNow.ToUniversalTime();
        using var staged = storage.Stage(ticketId, seq, actionKind, created, sources);
        var record = new ArchiveRecord(Guid.NewGuid(), ticketId, seq, actionKind,
            staged.ZipPath, staged.ZipHash, staged.ManifestRef, created);
        staged.Publish();
        archives.Save(record);
        using (var zip = storage.OpenZip(record)) archives.Preserve(record, zip, staged.OpenStaged);
        events.Append(new(Guid.NewGuid(), created, SystemActors.ZipDeKure, ticketId,
            TicketEventKind.ArchiveBuilt, ArchiveId: record.ArchiveId));
        transaction.Commit();
        staged.Accept();
        return record;
    }

    public ArchiveRecord RestoreArchive(Guid archiveId, ActorId actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor.Value);
        using var transaction = transactions.Begin();
        var record = archives.Get(archiveId) ?? throw new InvalidOperationException("Archive does not exist.");
        archives.ValidateSnapshot(record);
        storage.Restore(record, output => archives.CopyZip(record, output));
        events.Append(new(Guid.NewGuid(), clock.UtcNow, actor, record.TicketId,
            TicketEventKind.ArchiveRestored, ArchiveId: archiveId));
        transaction.Commit();
        return record;
    }

    public ArchiveRecord PreserveArchive(Guid archiveId, ActorId actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor.Value);
        using var transaction = transactions.Begin();
        var record = archives.Get(archiveId) ?? throw new InvalidOperationException("Archive does not exist.");
        var verified = storage.Verify(record);
        if (!verified.IsMatch) throw new InvalidDataException("Cannot preserve ZIP: " + string.Join("; ", verified.Mismatches.Select(m => m.Detail)));
        if (archives.HasSnapshot(archiveId)) archives.ValidateSnapshot(record);
        else
        {
            using var zip = storage.OpenZip(record);
            archives.Preserve(record, zip);
            events.Append(new(Guid.NewGuid(), clock.UtcNow, actor, record.TicketId,
                TicketEventKind.ArchivePreserved, ArchiveId: archiveId));
        }
        transaction.Commit();
        return record;
    }

    public ArchiveVerificationResult VerifyArchive(Guid archiveId)
    {
        var record = archives.Get(archiveId);
        return record is null
            ? new([new("ArchiveMissing", null, "Archive record does not exist.")])
            : storage.Verify(record);
    }
}
