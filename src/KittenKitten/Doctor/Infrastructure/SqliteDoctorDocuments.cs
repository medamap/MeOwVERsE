using Microsoft.Data.Sqlite;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Doctor.Domain;

namespace MeOwVERsE.KittenKitten.Doctor.Infrastructure;

public sealed partial class SqliteDoctorSource
{
    private void InspectDocuments(SqliteConnection connection, SqliteTransaction transaction, List<Diagnostic> findings)
    {
        var available = Rows(connection, transaction, "SELECT name FROM sqlite_master WHERE type='table' AND name='artifact_versions'").Count != 0;
        var store = new DocumentSnapshotStore(sql =>
        {
            var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql; return command;
        });
        foreach (var row in Rows(connection, transaction, "SELECT instruction_ref FROM tickets WHERE instruction_ref IS NOT NULL UNION SELECT body_ref FROM reports"))
        {
            var reference = row[0];
            DocumentVersion? latest;
            try
            {
                latest = available ? store.Versions(reference).LastOrDefault() : null;
                if (latest is null)
                {
                    findings.Add(new("document-uncaptured", reference, "Document has no captured content version.")); continue;
                }
                using var content = store.Open(latest);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or FormatException or SqliteException or OverflowException)
            {
                findings.Add(new("document-version-invalid", reference, "Latest document version failed BLOB size/hash validation.", Evidence: ex.Message)); continue;
            }
            try
            {
                var path = DocumentSnapshotStore.FilePath(mewMew, reference);
                if (!File.Exists(path)) continue;
                using var file = File.OpenRead(path);
                if (file.Length != latest.Size || Hash(file) != latest.Hash)
                    findings.Add(new("document-diverged", reference, "File differs from the latest captured document version.", DiagnosticSeverity.Warning, path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { findings.Add(new("document-file-invalid", reference, "Cannot inspect document file.", Evidence: ex.Message)); }
        }
    }
}
