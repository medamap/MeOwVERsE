using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Archive.Application;

public sealed class ZipDeKure(IArchiveRepository archives, IZipDeKureStorage storage,
    ITicketRepository tickets, ITicketEventStore events, ITicketingTransaction transactions, IClock clock)
{
    public ArchiveRecord BuildArchive(TicketId ticketId, string actionKind, IEnumerable<ArchiveSourceFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        // Action names are portable filename tokens; callers never supply the zip filename or sequence.
        if (string.IsNullOrEmpty(actionKind) || actionKind.Length > 64 ||
            !actionKind.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_'))
            throw new ArgumentException("Action must be a lowercase ASCII token (a-z, 0-9, _), at most 64 characters.", nameof(actionKind));
        var sources = files.ToArray();
        using var transaction = transactions.Begin();
        if (tickets.Get(ticketId) is null) throw new InvalidOperationException("Ticket does not exist.");
        var seq = archives.NextSequence(ticketId);
        var created = clock.UtcNow.ToUniversalTime();
        using var staged = storage.Stage(ticketId, seq, actionKind, created, sources);
        var record = new ArchiveRecord(Guid.NewGuid(), ticketId, seq, actionKind,
            staged.ZipPath, staged.ZipHash, staged.ManifestRef, created);
        staged.Publish();
        archives.Save(record);
        events.Append(new(Guid.NewGuid(), created, new ActorId("system:zipdekure"), ticketId,
            TicketEventKind.ArchiveBuilt, ArchiveId: record.ArchiveId));
        transaction.Commit();
        staged.Accept();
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
