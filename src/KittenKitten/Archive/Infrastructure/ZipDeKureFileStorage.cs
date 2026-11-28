using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Archive.Infrastructure;

public sealed class ZipDeKureFileStorage : IZipDeKureStorage
{
    private const string ManifestName = "manifest.json";
    private const string PendingName = ".zipdekure.pending";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string root;

    public ZipDeKureFileStorage(string mewMewRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mewMewRoot);
        root = Path.GetFullPath(mewMewRoot);
    }

    public IZipDeKureStaging Stage(TicketId ticketId, int seq, string actionKind, DateTimeOffset createdAt,
        IReadOnlyList<ArchiveSourceFile> files, string? summary = null,
        ParticipantId? implementerParticipant = null, ParticipantId? auditorParticipant = null)
    {
        // Validate before creating or copying anything; zip entry names are portable relative paths.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ManifestName, PendingName };
        foreach (var file in files)
            if (!SafeRelative(file.Path) || !names.Add(file.Path))
                throw new ArgumentException("Unsafe, reserved or duplicate archive path: " + file.Path, nameof(files));
        foreach (var name in names)
            for (var index = name.IndexOf('/'); index >= 0; index = name.IndexOf('/', index + 1))
                if (names.Contains(name[..index])) throw new ArgumentException("File/directory path collision: " + name, nameof(files));

        var stage = Resolve($".staging/{ticketId.Value}/{seq}");
        if (Directory.Exists(stage) || File.Exists(stage)) throw new IOException("Staging already exists; recovery is required: " + stage);
        var zipPath = $"Archive/{ticketId.Value}/{seq}_{actionKind}_{createdAt.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.zip";
        var operation = new Staging(this, stage, zipPath);
        try
        {
            Directory.CreateDirectory(stage);
            List<ArchiveManifestFile> entries = [];
            foreach (var file in files.OrderBy(f => f.Path, StringComparer.Ordinal))
            {
                var target = Path.Combine(stage, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file.SourcePath, target, overwrite: false);
                using var stream = File.OpenRead(target);
                entries.Add(new(file.Path, Hash(stream), stream.Length));
            }
            var generator = "ZipDeKure/" + typeof(ZipDeKureFileStorage).Assembly.GetName().Version;
            var participants = new ArchiveManifestParticipants(implementerParticipant?.Value, auditorParticipant?.Value);
            var manifest = new ArchiveManifest(ticketId.Value, seq, actionKind, createdAt.ToUniversalTime(), entries, generator,
                summary, participants);
            File.WriteAllText(Path.Combine(stage, ManifestName), JsonSerializer.Serialize(manifest, JsonOptions));
            var persisted = JsonSerializer.Deserialize<ArchiveManifest>(File.ReadAllText(Path.Combine(stage, ManifestName)))
                ?? throw new InvalidDataException("Missing staged manifest.");
            var content = Directory.GetFiles(stage, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetRelativePath(stage, path) != ManifestName)
                .ToDictionary(path => Path.GetRelativePath(stage, path).Replace(Path.DirectorySeparatorChar, '/'),
                    path => (Func<Stream>)(() => File.OpenRead(path)), StringComparer.Ordinal);
            List<ArchiveMismatch> mismatches = [];
            CheckContent(persisted, content, mismatches);
            if (persisted.Ticket != manifest.Ticket || persisted.Seq != seq || persisted.Action != actionKind ||
                persisted.Created != createdAt || persisted.Summary != manifest.Summary ||
                persisted.Participants != manifest.Participants || mismatches.Count != 0)
                throw new InvalidDataException("Staged manifest verification failed.");
            var pending = Path.Combine(stage, PendingName);
            using (var zip = ZipFile.Open(pending, ZipArchiveMode.Create))
            {
                foreach (var path in content.Keys.Append(ManifestName).Order(StringComparer.Ordinal))
                    zip.CreateEntryFromFile(Path.Combine(stage, path), path, CompressionLevel.Optimal);
            }
            using (var stream = File.OpenRead(pending)) operation.ZipHash = Hash(stream);
            // Check the actual zip as well as the staging files before making it visible.
            var candidate = new ArchiveRecord(Guid.Empty, ticketId, seq, actionKind, zipPath,
                operation.ZipHash, operation.ManifestRef, createdAt, summary, implementerParticipant, auditorParticipant);
            using (var stream = File.OpenRead(pending))
                if (!VerifyStream(stream, candidate).IsMatch) throw new InvalidDataException("Constructed zip verification failed.");
            return operation;
        }
        catch
        {
            operation.Dispose();
            throw;
        }
    }

    public Stream OpenZip(ArchiveRecord record) => File.OpenRead(Resolve(record.ZipPath));

    public void Restore(ArchiveRecord record, Action<Stream> write)
    {
        var destination = Resolve(record.ZipPath);
        if (File.Exists(destination))
        {
            using var existing = File.OpenRead(destination);
            if (Hash(existing) != record.ZipHash) throw new IOException("Existing ZIP differs; refusing overwrite: " + record.ZipPath);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + ".restore-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                write(output); output.Flush(true); output.Position = 0;
                if (!VerifyStream(output, record).IsMatch) throw new InvalidDataException("Restored ZIP verification failed.");
            }
            // Recheck links after writing; Move without overwrite is the publication boundary.
            destination = Resolve(record.ZipPath);
            try { File.Move(temporary, destination, overwrite: false); }
            catch (IOException) when (File.Exists(destination))
            {
                using var existing = File.OpenRead(destination);
                if (Hash(existing) != record.ZipHash) throw new IOException("Existing ZIP differs; refusing overwrite: " + record.ZipPath);
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public ArchiveVerificationResult Verify(ArchiveRecord record)
    {
        try
        {
            using var stream = File.OpenRead(Resolve(record.ZipPath));
            return VerifyStream(stream, record);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return new([new("ZipUnreadable", record.ZipPath, ex.Message)]);
        }
    }

    private static ArchiveVerificationResult VerifyStream(Stream stream, ArchiveRecord record)
    {
        List<ArchiveMismatch> mismatches = [];
        if (!string.Equals(Hash(stream), record.ZipHash, StringComparison.Ordinal))
            mismatches.Add(new("ZipHash", record.ZipPath, "Zip SHA-256 differs from the database."));
        stream.Position = 0;
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var entries = new Dictionary<string, Func<Stream>>(StringComparer.Ordinal);
            var portableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                if (!SafeRelative(entry.FullName))
                    mismatches.Add(new("UnsafePath", entry.FullName, "Zip contains a nonportable relative file path."));
                if (!portableNames.Add(entry.FullName))
                    mismatches.Add(new("DuplicatePath", entry.FullName, "Zip entry is duplicated or differs only by case."));
                entries.TryAdd(entry.FullName, entry.Open);
            }
            if (record.ManifestRef != record.ZipPath + "!/" + ManifestName)
                mismatches.Add(new("ManifestRef", record.ManifestRef, "Manifest reference differs from the expected zip entry."));
            if (!entries.Remove(ManifestName, out var openManifest))
                mismatches.Add(new("ManifestMissing", ManifestName, "Zip has no manifest.json."));
            else
            {
                using var manifestStream = openManifest();
                var manifest = JsonSerializer.Deserialize<ArchiveManifest>(manifestStream)
                    ?? throw new InvalidDataException("Manifest is null.");
                if (manifest.Ticket != record.TicketId.Value || manifest.Seq != record.Seq ||
                    manifest.Action != record.ActionKind || manifest.Created != record.CreatedAt)
                    mismatches.Add(new("ManifestMetadata", ManifestName, "Ticket, sequence, action or creation time differs from the database."));
                if (string.IsNullOrWhiteSpace(manifest.Generator))
                    mismatches.Add(new("ManifestMetadata", ManifestName, "Generator version is missing."));
                CheckDescription(manifest, record, mismatches);
                CheckContent(manifest, entries, mismatches);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or ArgumentException or NotSupportedException)
        {
            mismatches.Add(new("ZipOrManifestInvalid", ManifestName, ex.Message));
        }
        return new(mismatches.AsReadOnly());
    }

    // Archives built before PART-3 have no summary or participants in their manifest.
    // Those archives verify on the fields they have; a record that carries a summary or
    // participant slots must find them in the manifest.
    private static void CheckDescription(ArchiveManifest manifest, ArchiveRecord record, List<ArchiveMismatch> mismatches)
    {
        if (record.Summary is { } summary && !string.Equals(manifest.Summary, summary, StringComparison.Ordinal))
            mismatches.Add(new("ManifestSummary", ManifestName, "Manifest summary differs from the database."));
        var participants = manifest.Participants;
        if (record.ImplementerParticipant is { } implementer &&
            !string.Equals(participants?.Implementer, implementer.Value, StringComparison.Ordinal))
            mismatches.Add(new("ManifestParticipants", ManifestName, "Manifest implementer participant differs from the database."));
        if (record.AuditorParticipant is { } auditor &&
            !string.Equals(participants?.Auditor, auditor.Value, StringComparison.Ordinal))
            mismatches.Add(new("ManifestParticipants", ManifestName, "Manifest auditor participant differs from the database."));
    }

    private static void CheckContent(ArchiveManifest manifest, Dictionary<string, Func<Stream>> content,
        List<ArchiveMismatch> mismatches)
    {
        if (manifest.Files is null) throw new InvalidDataException("Manifest files are missing.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            if (file is null || !SafeRelative(file.Path) || file.Path.Equals(ManifestName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Manifest contains an invalid file path.");
            if (!names.Add(file.Path)) mismatches.Add(new("DuplicatePath", file.Path, "Manifest path is duplicated."));
            if (file.Size < 0 || file.Sha256 is null || file.Sha256.Length != 64 ||
                !file.Sha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                mismatches.Add(new("ManifestInvalid", file.Path, "Invalid SHA-256 or size."));
            if (!content.TryGetValue(file.Path, out var open))
            {
                mismatches.Add(new("FileMissing", file.Path, "Manifest file is missing from the archive."));
                continue;
            }
            using var stream = open();
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long size = 0;
            int read;
            while ((read = stream.Read(buffer)) > 0) { hasher.AppendData(buffer, 0, read); size += read; }
            if (Convert.ToHexStringLower(hasher.GetHashAndReset()) != file.Sha256)
                mismatches.Add(new("FileHash", file.Path, "File SHA-256 differs from the manifest."));
            if (size != file.Size) mismatches.Add(new("FileSize", file.Path, "File size differs from the manifest."));
        }
        var exactNames = manifest.Files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var name in content.Keys.Where(name => !exactNames.Contains(name)))
            mismatches.Add(new("UnexpectedFile", name, "File is not listed in the manifest."));
    }

    private static string Hash(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));

    private static bool SafeRelative(string? path) => !string.IsNullOrWhiteSpace(path) &&
        !path.Contains('\\') && !path.Any(c => char.IsControl(c) || ":*?\"<>|".Contains(c)) &&
        path.Split('/').All(part => part.Length > 0 && part is not "." and not ".." &&
            !part.EndsWith('.') && !part.EndsWith(' '));

    private string Resolve(string relative)
    {
        if (!SafeRelative(relative)) throw new InvalidDataException("Unsafe MewMew relative path.");
        var current = root;
        RejectLink(current);
        foreach (var part in relative.Split('/'))
        {
            current = Path.Combine(current, part);
            RejectLink(current);
        }
        return current;
    }

    private static void RejectLink(string path)
    {
        if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Symbolic links are not allowed in MewMew archive paths: " + path);
    }

    private sealed class Staging(ZipDeKureFileStorage owner, string stage, string zipPath) : IZipDeKureStaging
    {
        private bool published;
        private bool accepted;
        public string ZipPath => zipPath;
        public string ZipHash { get; set; } = "";
        public string ManifestRef => zipPath + "!/" + ManifestName;
        public Stream OpenStaged(string path)
        {
            if (!SafeRelative(path)) throw new InvalidDataException("Unsafe staged path.");
            return File.OpenRead(Path.Combine(stage, path));
        }
        public void Publish()
        {
            var destination = owner.Resolve(zipPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(Path.Combine(stage, PendingName), destination, overwrite: false);
            published = true;
        }
        public void Accept() => accepted = true;
        public void Dispose()
        {
            if (published && !accepted) File.Delete(owner.Resolve(zipPath));
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }
}
