using System.Text.Json.Serialization;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Archive.Domain;

public sealed record ArchiveRecord(Guid ArchiveId, TicketId TicketId, int Seq, string ActionKind,
    string ZipPath, string ZipHash, string ManifestRef, DateTimeOffset CreatedAt);

public sealed record ArchiveManifest(
    [property: JsonPropertyName("ticket")] string Ticket,
    [property: JsonPropertyName("seq")] int Seq,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("created")] DateTimeOffset Created,
    [property: JsonPropertyName("files")] IReadOnlyList<ArchiveManifestFile> Files,
    [property: JsonPropertyName("generator")] string Generator);

public sealed record ArchiveManifestFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("size")] long Size);

public sealed record ArchiveSourceFile(string Path, string SourcePath);
public sealed record ArchiveMismatch(string Kind, string? Path, string Detail);
public sealed record ArchiveVerificationResult(IReadOnlyList<ArchiveMismatch> Mismatches)
{
    public bool IsMatch => Mismatches.Count == 0;
}

public interface IArchiveRepository
{
    void Save(ArchiveRecord record);
    bool HasSnapshot(Guid archiveId);
    void Preserve(ArchiveRecord record, Stream zip, Func<string, Stream>? staged = null);
    void ValidateSnapshot(ArchiveRecord record);
    void CopyZip(ArchiveRecord record, Stream destination);
    ArchiveRecord? Get(Guid archiveId);
    IReadOnlyList<ArchiveRecord> GetByTicket(TicketId ticketId);
    int NextSequence(TicketId ticketId);
}

public interface IZipDeKureStorage
{
    IZipDeKureStaging Stage(TicketId ticketId, int seq, string actionKind, DateTimeOffset createdAt,
        IReadOnlyList<ArchiveSourceFile> files);
    ArchiveVerificationResult Verify(ArchiveRecord record);
    Stream OpenZip(ArchiveRecord record);
    void Restore(ArchiveRecord record, Action<Stream> write);
}

// Disposing an unaccepted staging operation removes its output, including a published zip.
public interface IZipDeKureStaging : IDisposable
{
    string ZipPath { get; }
    string ZipHash { get; }
    string ManifestRef { get; }
    Stream OpenStaged(string path);
    void Publish();
    void Accept();
}
