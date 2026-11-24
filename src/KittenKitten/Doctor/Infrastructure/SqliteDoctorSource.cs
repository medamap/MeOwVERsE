using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Doctor.Domain;

namespace MeOwVERsE.KittenKitten.Doctor.Infrastructure;

// Read-only SQLite snapshot and filesystem inspection. Never repairs or regenerates context.
public sealed partial class SqliteDoctorSource(string connectionString, string workspace, string mewMew) : IDoctorSource
{
    private static readonly string[] Names = ["00_purpose.md", "10_status.md", "20_decisions.md", "30_open_items.md", "40_next.md", "50_memory.md"];
    private SqliteConnection Open()
    {
        var builder = new SqliteConnectionStringBuilder(connectionString) { Mode = SqliteOpenMode.ReadOnly };
        var connection = new SqliteConnection(builder.ToString()); connection.Open(); return connection;
    }
    private static List<string[]> Rows(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<string[]>();
        while (reader.Read()) rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" :
            Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)!).ToArray());
        return rows;
    }
    public IReadOnlyList<Diagnostic> Diagnose(DateTimeOffset now)
    {
        using var connection = Open(); using var transaction = connection.BeginTransaction(deferred: true);
        var findings = new List<Diagnostic>();
        var systemActor = Rows(connection, transaction, "SELECT actor_kind,is_boss,state FROM actors WHERE actor_id='" + SystemActors.ZipDeKure.Value + "'");
        if (systemActor.Count == 0)
            findings.Add(new("system-actor-missing", SystemActors.ZipDeKure.Value, "Required system actor is missing."));
        else if (systemActor[0][0] != "system" || systemActor[0][1] != "0" || systemActor[0][2] != "active")
            findings.Add(new("system-actor-invalid", SystemActors.ZipDeKure.Value, "System actor requires kind=system, is_boss=0 and state=active."));
        var stamp = Rows(connection, transaction, "SELECT COALESCE(MAX(event_id),'none'),COALESCE(MAX(rowid),0) FROM events")[0];
        var files = new Dictionary<string, string>();
        foreach (var name in Names)
        {
            var path = Path.Combine(workspace, "ContextFiles", name);
            if (!File.Exists(path)) { findings.Add(new("context-missing", name, "ContextFile is missing.")); continue; }
            files[name] = File.ReadAllText(path);
            if (!files[name].Split('\n')[0].Contains($"last_event_id: {stamp[0]}; last_event_sequence: {stamp[1]} -->", StringComparison.Ordinal))
                findings.Add(new("context-stale", name, "Context stamp differs from DB events."));
        }
        if (files.Values.Select(f => f.Split('\n')[0]).Distinct().Count() > 1)
            findings.Add(new("context-inconsistent", "ContextFiles", "Generation stamps do not agree."));
        foreach (var ticket in Rows(connection, transaction, "SELECT ticket_id,status FROM tickets"))
            if (files.TryGetValue("10_status.md", out var status) && !status.Contains($"- {ticket[0]} [{ticket[1]}] ", StringComparison.Ordinal))
                findings.Add(new("context-status", ticket[0], "Ticket state differs from ContextFiles."));
        var manual = Rows(connection, transaction, "SELECT e.event_id FROM events e WHERE " + ManualOperationQuery.Predicate());
        if (files.TryGetValue("30_open_items.md", out var open) &&
            (!open.Contains("未確認の手動操作の有無: " + (manual.Count > 0 ? "あり" : "なし"), StringComparison.Ordinal) ||
             manual.Any(m => !open.Contains($"event={m[0]};", StringComparison.Ordinal))))
            findings.Add(new("context-manual", "30_open_items.md", "Manual confirmation state differs from DB."));
        var references = Rows(connection, transaction, "SELECT instruction_ref FROM tickets WHERE instruction_ref IS NOT NULL UNION SELECT body_ref FROM reports UNION SELECT zip_path FROM archives")
            .Select(row => Path.GetFullPath(row[0], mewMew)).ToHashSet(StringComparer.Ordinal);
        foreach (var path in references.Where(p => !File.Exists(p))) findings.Add(new("artifact-missing", path, "DB artifact reference is missing."));
        if (Directory.Exists(mewMew))
            foreach (var path in Directory.EnumerateFiles(mewMew, "*.md", SearchOption.AllDirectories)
                .Where(p => !references.Contains(Path.GetFullPath(p)) &&
                    !Path.GetRelativePath(mewMew, p).StartsWith("Handoffs" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
                findings.Add(new("orphan-document", path, "Document has no ticket/report reference."));
        foreach (var actor in Rows(connection, transaction, "SELECT actor_id,probe_snapshot_json FROM actors WHERE actor_kind='cli' AND state='active'"))
        {
            try
            {
                using var probe = JsonDocument.Parse(actor[1]);
                var root = probe.RootElement;
                if (!root.TryGetProperty("version", out var version) || string.IsNullOrWhiteSpace(version.GetString()) ||
                    version.GetString()!.Equals("unknown", StringComparison.OrdinalIgnoreCase) ||
                    !root.TryGetProperty("probedAt", out var at) || !at.TryGetDateTimeOffset(out var probedAt) || now - probedAt > TimeSpan.FromDays(30))
                    findings.Add(new("cli-version-warning", actor[0], "CLI version is unknown or its probe is older than 30 days; re-probe before use.", DiagnosticSeverity.Warning));
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { findings.Add(new("cli-version-warning", actor[0], "CLI probe is absent or invalid.", DiagnosticSeverity.Warning)); }
        }
        InspectDocuments(connection, transaction, findings);
        InspectArchives(connection, transaction, findings);
        InspectVerdicts(connection, transaction, findings);
        InspectSessionIdentity(connection, transaction, findings);
        InspectExecution(connection, transaction, findings, now);
        InspectProjectFiles(findings);
        foreach (var anchor in new TrustAnchorStore(connectionString, workspace).Inspect())
            findings.Add(new(anchor.Code, anchor.Subject, "Trust anchor verification.",
                anchor.Warning ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error, anchor.Evidence));
        transaction.Commit(); return findings;
    }
    private static void InspectSessionIdentity(SqliteConnection connection, SqliteTransaction transaction, List<Diagnostic> findings)
    {
        if (Rows(connection, transaction, "SELECT name FROM sqlite_master WHERE type='table' AND name='session_attempts'").Count == 0) return;
        foreach (var row in Rows(connection, transaction, """
            SELECT a.attempt_id FROM session_attempts a LEFT JOIN external_sessions e ON e.external_session_pk=a.external_session_pk
            WHERE e.external_session_pk IS NULL OR a.ticket_id<>e.ticket_id OR a.worker_actor_id<>e.owner_actor_id OR a.cli_kind<>e.cli_kind
            """)) findings.Add(new("session-parent-mismatch", row[0], "Attempt body is missing or its ticket, owner or CLI differs."));
        foreach (var row in Rows(connection, transaction, """
            SELECT external_session_pk,attempt_no FROM session_attempts GROUP BY external_session_pk,attempt_no HAVING count(*)>1
            UNION SELECT external_session_pk,attempt_no FROM session_attempts WHERE attempt_no<1
            """)) findings.Add(new("session-attempt-number", row[0], "Attempt number is invalid or duplicated.", Evidence: row[1]));
        foreach (var row in Rows(connection, transaction, """
            SELECT external_session_pk FROM session_attempts WHERE ended_at IS NULL GROUP BY external_session_pk HAVING count(*)>1
            UNION SELECT ticket_id FROM session_attempts WHERE ended_at IS NULL GROUP BY ticket_id HAVING count(*)>1
            """)) findings.Add(new("session-active-duplicate", row[0], "Multiple unfinished attempts share a body or ticket."));
        // An open manual session waits for its report or an explicit interrupt.
        foreach (var row in Rows(connection, transaction, """
            SELECT ticket_id,attempt_id,started_at FROM session_attempts WHERE ended_at IS NULL AND cli_kind='manual' ORDER BY recorded_order
            """)) findings.Add(new("manual-session-open", row[0], "Manual execution session is open and awaits a report or an interrupt.",
            DiagnosticSeverity.Warning, $"attempt={row[1]}; started_at={row[2]}"));
    }

    public IReadOnlyList<StalledTicket> ListStalled(DateTimeOffset before)
    {
        using var connection = Open(); using var transaction = connection.BeginTransaction(deferred: true);
        var attempts = Rows(connection, transaction, "SELECT name FROM sqlite_master WHERE type='table' AND name='session_attempts'").Count == 0 ? "sessions" : "session_attempts";
        var result = Rows(connection, transaction, $"SELECT t.ticket_id,t.status,t.updated_at,EXISTS(SELECT 1 FROM {attempts} s WHERE s.ticket_id=t.ticket_id AND s.ended_at IS NULL) FROM tickets t WHERE status NOT IN ('accepted','cancelled')")
            .Select(t => new StalledTicket(t[0], t[1], DateTimeOffset.Parse(t[2], CultureInfo.InvariantCulture),
                t[1] == "in_progress" && t[3] == "0" ? "in_progress without a live session" : "unchanged for the configured age"))
            .Where(t => t.UpdatedAt < before || t.Reason.StartsWith("in_progress", StringComparison.Ordinal)).ToArray();
        transaction.Commit(); return result;
    }
}
