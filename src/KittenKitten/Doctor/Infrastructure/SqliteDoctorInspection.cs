using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Doctor.Domain;

namespace MeOwVERsE.KittenKitten.Doctor.Infrastructure;

public sealed partial class SqliteDoctorSource
{
    private static string Hash(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));

    private void InspectArchives(SqliteConnection connection, SqliteTransaction transaction, List<Diagnostic> findings)
    {
        var records = Rows(connection, transaction, "SELECT archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at FROM archives");
        var tracked = records.Select(r => Path.GetFullPath(r[4], mewMew)).ToHashSet(StringComparer.Ordinal);
        if (Directory.Exists(mewMew))
            foreach (var path in Directory.EnumerateFiles(mewMew, "*", SearchOption.AllDirectories).Where(p => p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                if (!tracked.Contains(Path.GetFullPath(path))) findings.Add(new("orphan-zip", path, "Zip has no archive ledger record."));
        var snapshots = new ArchiveSnapshotStore(sql =>
        {
            var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql; return command;
        });
        // An old DB remains diagnosable without migration on this read-only connection.
        var available = Rows(connection, transaction, "SELECT name FROM sqlite_master WHERE type='table' AND name='archive_snapshots'").Count != 0;
        foreach (var row in records)
        {
            var preserved = false;
            if (!available || !snapshots.Exists(row[0]))
                findings.Add(new("archive-legacy", row[0], "Archive is not preserved (legacy); DB-only regeneration unavailable."));
            else
            {
                try
                {
                    snapshots.Validate(new(row[0], row[1], int.Parse(row[2], CultureInfo.InvariantCulture), row[3], row[4], row[5], row[6], DateTimeOffset.Parse(row[7], CultureInfo.InvariantCulture)));
                    preserved = true;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or SqliteException or ArgumentException or OverflowException or NotSupportedException)
                { findings.Add(new("archive-snapshot-invalid", row[0], "Snapshot BLOB/manifest/entry validation failed.", Evidence: ex.Message)); }
            }
            var path = Path.GetFullPath(row[4], mewMew);
            if (!File.Exists(path))
            {
                findings.Add(new("archive-missing", row[0], "Archive ledger zip is missing.", Evidence: path));
                if (preserved) findings.Add(new("archive-missing-recoverable", row[0], "ZIP missing; validated DB snapshot can restore it.", Evidence: path));
                continue;
            }
            try
            {
                using var stream = File.OpenRead(path);
                var actual = Hash(stream);
                if (actual != row[5]) findings.Add(new("archive-hash", row[0], "Zip SHA-256 differs from DB.", Evidence: $"{path}; expected={row[5]}; actual={actual}"));
                stream.Position = 0;
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                using var manifestStream = (zip.GetEntry("manifest.json") ?? throw new InvalidDataException("Missing manifest.json")).Open();
                using var manifest = JsonDocument.Parse(manifestStream);
                var m = manifest.RootElement;
                if (row[6] != row[4] + "!/manifest.json" || m.GetProperty("ticket").GetString() != row[1] ||
                    m.GetProperty("seq").GetInt32().ToString(CultureInfo.InvariantCulture) != row[2] || m.GetProperty("action").GetString() != row[3] ||
                    m.GetProperty("created").GetDateTimeOffset() != DateTimeOffset.Parse(row[7], CultureInfo.InvariantCulture) ||
                    string.IsNullOrWhiteSpace(m.GetProperty("generator").GetString()))
                    findings.Add(new("archive-manifest", row[0], "Manifest metadata differs from DB.", Evidence: path));
                var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "manifest.json" };
                foreach (var file in m.GetProperty("files").EnumerateArray())
                {
                    var name = file.GetProperty("path").GetString()!;
                    if (!expected.Add(name)) throw new InvalidDataException("Duplicate manifest path: " + name);
                    var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Missing archive entry: " + name);
                    using var content = entry.Open();
                    if (Hash(content) != file.GetProperty("sha256").GetString() || entry.Length != file.GetProperty("size").GetInt64())
                        findings.Add(new("archive-content", row[0], "Archive entry differs from manifest.", Evidence: path + "!/" + name));
                }
                if (zip.Entries.Count != expected.Count || zip.Entries.Any(e => !expected.Contains(e.FullName) ||
                    e.FullName.Contains('\\') || e.FullName.Split('/').Any(p => p is "" or "." or "..")))
                    findings.Add(new("archive-content", row[0], "Unexpected, duplicate or unsafe zip entries.", Evidence: path));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or UnauthorizedAccessException)
            { findings.Add(new("archive-invalid", row[0], "Cannot verify zip or manifest.", Evidence: path + ": " + ex.Message)); }
        }
    }

    private static void InspectVerdicts(SqliteConnection connection, SqliteTransaction transaction, List<Diagnostic> findings)
    {
        var previous = new Dictionary<string, string>();
        var seen = new Dictionary<string, string>();
        foreach (var r in Rows(connection, transaction, "SELECT verdict_id,ticket_id,stage,decision,json_quote(reason_code),reason,json_quote(reason_location),judge_actor_id,model,session_ref,decided_at,reverses_verdict_id,prev_hash,entry_hash FROM verdicts ORDER BY rowid"))
        {
            try
            {
                string? Optional(int index) => index is 4 or 6 ? JsonSerializer.Deserialize<string?>(r[index]) : r[index] == "" ? null : r[index];
                var stage = r[2] switch { "stage1" => "Stage1", "final_audit" => "FinalAudit", _ => throw new InvalidDataException("Unknown stage") };
                var decision = r[3] switch { "accept" => "Accept", "reject" => "Reject", "reverse" => "Reverse", "fail" => "Fail", _ => throw new InvalidDataException("Unknown decision") };
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new string?[] { "verdict-v1", Guid.Parse(r[0]).ToString("D"), r[1], stage, decision,
                    Optional(4), r[5], Optional(6), r[7], r[8], r[9], DateTimeOffset.Parse(r[10], CultureInfo.InvariantCulture).UtcDateTime.ToString("O", CultureInfo.InvariantCulture), Optional(11), r[12] });
                var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                if (r[12] != previous.GetValueOrDefault(r[1], "") || hash != r[13] ||
                    (r[11] != "" && (!seen.TryGetValue(r[11], out var ticket) || ticket != r[1])) || (decision == "Reverse" && r[11] == ""))
                    findings.Add(new("verdict-chain", r[0], "Verdict hash, predecessor or reversal target is invalid.", Evidence: $"ticket={r[1]}; expected_hash={hash}; stored_hash={r[13]}"));
            }
            catch (Exception ex) when (ex is FormatException or InvalidDataException)
            { findings.Add(new("verdict-chain", r[0], "Invalid stored verdict.", Evidence: ex.Message)); }
            previous[r[1]] = r[13]; seen[r[0]] = r[1];
        }
    }

    // Project-owned input: explicit terms and file roots. No project vocabulary is embedded in the tool.
    // .mewmew/doctor.json: { "forbiddenNames": ["..."], "scanRoots": ["src", "docs"] }
    private sealed record ProjectInspection(string[] ForbiddenNames, string[] ScanRoots);
    private void InspectProjectFiles(List<Diagnostic> findings)
    {
        var generations = Path.Combine(workspace, ".context-generations");
        var context = new DirectoryInfo(Path.Combine(workspace, "ContextFiles"));
        var current = context.Exists ? context.ResolveLinkTarget(true)?.FullName : null;
        if (Directory.Exists(generations))
            foreach (var directory in Directory.EnumerateDirectories(generations).Where(d => Path.GetFullPath(d) != current))
                findings.Add(Path.GetFileName(directory).StartsWith(".gc-trash-", StringComparison.Ordinal)
                    ? new("context-gc-trash-leftover", directory, "Interrupted context GC trash remains; explicit context gc can recover it.", DiagnosticSeverity.Warning)
                    : new("context-generation-remnant", directory, "Inactive ContextFiles generation remains; readers may still use it.", DiagnosticSeverity.Warning));
        var config = Path.Combine(workspace, ".mewmew", "doctor.json");
        if (!File.Exists(config)) return;
        try
        {
            var options = JsonSerializer.Deserialize<ProjectInspection>(File.ReadAllText(config), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException("Missing project inspection settings.");
            if (options.ForbiddenNames is null || options.ScanRoots is null || options.ForbiddenNames.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException("forbiddenNames and scanRoots are required; names must be nonempty.");
            var files = new HashSet<string>(StringComparer.Ordinal);
            foreach (var relative in options.ScanRoots)
            {
                var path = Path.GetFullPath(relative, workspace);
                if (!path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace)) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidDataException("Scan roots must be inside the project workspace.");
                if (File.Exists(path)) files.Add(path);
                else if (Directory.Exists(path))
                    foreach (var file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })) files.Add(file);
                else throw new InvalidDataException("Scan root does not exist: " + relative);
            }
            foreach (var path in files.Order(StringComparer.Ordinal))
            {
                var line = 0;
                foreach (var text in File.ReadLines(path))
                {
                    line++;
                    foreach (var term in options.ForbiddenNames.Distinct(StringComparer.Ordinal).Where(t => text.Contains(t, StringComparison.Ordinal)))
                        findings.Add(new("project-name-contamination", path, "Project-specific term occurs in a checked file.", Evidence: $"line={line}; term={term}; configuration={config}"));
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        { findings.Add(new("project-inspection-invalid", config, "Project-specific inspection could not complete.", Evidence: ex.Message)); }
    }
}
