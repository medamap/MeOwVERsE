using System.Globalization;
using System.Text;
using System.Text.Json;
using MeOwVERsE.Common.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Doctor.Application;
using MeOwVERsE.KittenKitten.Doctor.Domain;
using MeOwVERsE.KittenKitten.Doctor.Infrastructure;
using Microsoft.Data.Sqlite;

namespace MeOwVERsE.Cli.Infrastructure;

/// <summary>
/// Read-only, atomic viewer projection, format 2 (all format-1 fields retained).
/// Tickets add instruction (current instruction_ref text, nullable), instruction_truncated,
/// and timeline; milestones add timeline. Timeline entries are sequence/at/kind/actor/summary,
/// in ascending event rowid order, with persisted event names and UTC times.
/// Summaries are capped at 300 UTF-16 characters; instructions at 1,048,576 characters.
/// No service registration, migrations or background work.
/// </summary>
public sealed partial class SnapshotExporter(string connectionString, string workspace, string mewMew,
    ProjectInitialization? project = null, Func<IReadOnlyList<Diagnostic>>? diagnose = null)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static SqliteConnection Open(string connectionString)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString)
            { Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    public static (ProjectInitialization Project, string DatastorePath) SelectedProject(string registryDb)
    {
        using var connection = Open(new SqliteConnectionStringBuilder { DataSource = registryDb }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT i.run_json,p.datastore_path FROM project_selection s JOIN project_initializations i ON i.project_id=s.project_id JOIN projects p ON p.project_id=s.project_id";
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("Select a project with project switch first, or pass --db.");
        return (JsonSerializer.Deserialize<ProjectInitialization>(reader.GetString(0))!, reader.GetString(1));
    }

    private IReadOnlyList<Diagnostic> Diagnose()
    {
        using var database = new SqliteTicketingDatabase(connectionString, readOnly: true);
        var events = new SqliteTicketEventStore(database);
        return new DoctorService(new SqliteDoctorSource(connectionString, workspace, mewMew),
            new SqliteManualOperationStore(database, events), events, new SystemClock()).Diagnose();
    }

    private string Summary(string? reference, string title)
    {
        try
        {
            if (reference is null) return title;
            var text = string.Join(" ", File.ReadLines(DocumentSnapshotStore.FilePath(mewMew, reference))
                .Select(line => line.Trim()).Where(line => line.Length > 0).Take(200));
            return text.Length == 0 ? title : text[..Math.Min(text.Length, 200)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return title; }
    }

    public object Export(string outPath, bool full = false)
    {
        outPath = Path.GetFullPath(outPath);
        // Publication must never overwrite the datastore or project artifacts.
        var dbPath = Path.GetFullPath(new SqliteConnectionStringBuilder(connectionString).DataSource);
        static string PhysicalDirectory(string path)
        {
            var directory = new DirectoryInfo(Path.GetFullPath(path));
            if (directory.LinkTarget is not null) return PhysicalDirectory(directory.ResolveLinkTarget(true)!.FullName);
            return directory.Parent is null ? directory.FullName : Path.Combine(PhysicalDirectory(directory.Parent.FullName), directory.Name);
        }
        var publicationPath = Path.Combine(PhysicalDirectory(Path.GetDirectoryName(outPath)!), Path.GetFileName(outPath));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var protectedRoot in new[] { PhysicalDirectory(Path.GetDirectoryName(dbPath)!), PhysicalDirectory(mewMew) })
            if (publicationPath.Equals(protectedRoot, comparison) || publicationPath.StartsWith(Path.TrimEndingDirectorySeparator(protectedRoot) + Path.DirectorySeparatorChar, comparison))
                throw new ArgumentException("--out must be outside the project datastore and MewMew directories.");
        using var connection = Open(connectionString);
        using var transaction = connection.BeginTransaction(deferred: true);
        List<string?[]> Rows(string sql)
        {
            using var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql;
            using var reader = command.ExecuteReader(); var rows = new List<string?[]>();
            while (reader.Read()) rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? null :
                Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)).ToArray());
            return rows;
        }
        var watermark = long.Parse(Rows("SELECT COALESCE(MAX(rowid),0) FROM events")[0][0]!, CultureInfo.InvariantCulture);
        if (!full && File.Exists(outPath))
        {
            try
            {
                using var previous = JsonDocument.Parse(File.ReadAllText(outPath));
                if (previous.RootElement.TryGetProperty("watermark", out var stamp) && stamp.ValueKind == JsonValueKind.Object &&
                    stamp.TryGetProperty("max_event_sequence", out var sequence) && sequence.ValueKind == JsonValueKind.Number && sequence.TryGetInt64(out var value) && value == watermark)
                    return new { result = "unchanged", watermark };
            }
            catch (JsonException) { /* An invalid previous snapshot is replaced. */ }
        }
        var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var tickets = Rows("SELECT ticket_id,title,kind,status,assignee_actor_id,milestone_id,instruction_ref,created_at,updated_at FROM tickets ORDER BY ticket_id");
        var relations = Rows("SELECT from_ticket_id,to_ticket_id,relation_kind FROM ticket_relations ORDER BY rowid");
        var verdicts = Rows("SELECT ticket_id,decision FROM verdicts ORDER BY rowid DESC");
        var attempts = Rows("SELECT ticket_id,cli_kind FROM session_attempts ORDER BY recorded_order DESC");
        var events = Rows("SELECT rowid,event_id,occurred_at,event_kind,actor_id,ticket_id,payload_json FROM events ORDER BY rowid DESC");
        // Verdict payloads retain the ledger ID, not the decision itself.
        var decisions = Rows("SELECT verdict_id,decision FROM verdicts").ToDictionary(v => v[0]!, v => v[1]!);
        object[] Timeline(IEnumerable<string?[]> history) => history.Reverse().Select(e => (object)new
        {
            sequence = long.Parse(e[0]!, CultureInfo.InvariantCulture),
            at = DateTimeOffset.Parse(e[2]!, CultureInfo.InvariantCulture).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            kind = e[3], actor = e[4], summary = EventSummary(e[3]!, Payload(e), decisions)
        }).ToArray();
        static JsonElement Payload(string?[] e)
        {
            try { return JsonSerializer.Deserialize<JsonElement>(e[6] ?? "null"); }
            catch (JsonException) { return default; }
        }
        static string? Evidence(JsonElement payload, string field) => payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("Guidance", out var g) && g.ValueKind == JsonValueKind.Object &&
            g.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        static TicketStatus Status(string?[] t) => Enum.Parse<TicketStatus>(t[3]!.Replace("_", ""), true);
        // Viewer completion means accepted work; failure is a separate terminal outcome.
        static bool Completed(string?[] t) => Status(t) == TicketStatus.Accepted;
        static bool Failed(string?[] t) => Status(t) == TicketStatus.Failed;
        static bool Cancelled(string?[] t) => Status(t) == TicketStatus.Cancelled;
        string? CancelReason(string?[] t)
        {
            if (!Cancelled(t)) return null;
            // Events are in descending recorded order, matching the snapshot watermark.
            foreach (var e in events.Where(e => e[5] == t[0] && e[3] is "status_changed" or "force_applied"))
            {
                var payload = Payload(e);
                if (payload.TryGetProperty("To", out var to) && to.ValueKind == JsonValueKind.Number &&
                    to.GetInt32() == (int)TicketStatus.Cancelled)
                    return payload.TryGetProperty("Reason", out var reason) && reason.ValueKind == JsonValueKind.String
                        ? reason.GetString() : null;
            }
            return null;
        }
        object? LatestProgress(string?[] t)
        {
            var e = events.FirstOrDefault(e => e[5] == t[0] && e[3] == "progress_reported");
            if (e is null) return null;
            var payload = Payload(e);
            if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("Progress", out var progress) ||
                progress.ValueKind != JsonValueKind.Object || !progress.TryGetProperty("Percent", out var percent) ||
                percent.ValueKind != JsonValueKind.Number || !percent.TryGetInt32(out var value) ||
                !progress.TryGetProperty("Note", out var note) || note.ValueKind != JsonValueKind.String)
                return null;
            return new { percent = value, note = note.GetString(), at = e[2], by = e[4] };
        }
        var completedPresentations = events.Where(e => e[3] == "wizard_completed").Select(e => Evidence(Payload(e), "PresentationId")).ToHashSet();
        var ticketViews = tickets.Select(t =>
        {
            var instruction = Instruction(t[6]);
            return new
            {
                id = t[0], title = t[1], kind = t[2], status = Status(t).ToWireName(), is_completed = Completed(t), is_cancelled = Cancelled(t), is_failed = Failed(t),
                cancel_reason = CancelReason(t), latest_progress = LatestProgress(t),
                timeline = Timeline(events.Where(e => e[5] == t[0])),
                instruction = instruction.Text, instruction_truncated = instruction.Truncated,
                assignee = t[4], milestone = t[5], summary = Summary(t[6], t[1]!), created_at = t[7], updated_at = t[8],
                reject_count = verdicts.Count(v => v[0] == t[0] && v[1] == "reject"),
                blocks = relations.Where(r => r[0] == t[0] && r[2] == "blocks").Select(r => r[1]).ToArray(),
                requires_info = relations.Where(r => r[0] == t[0] && r[2] == "requires_info").Select(r => r[1]).ToArray(),
                relates = relations.Where(r => r[0] == t[0] && r[2] == "relates").Select(r => r[1]).ToArray(),
                blocked_by_open = relations.Where(r => r[0] == t[0] && r[2] == "blocks" &&
                    tickets.Any(other => other[0] == r[1] && !Completed(other) && !Cancelled(other))).Select(r => r[1]).ToArray(),
                last_operator = attempts.FirstOrDefault(a => a[0] == t[0])?[1], last_verdict = verdicts.FirstOrDefault(v => v[0] == t[0])?[1]
            };
        }).ToArray();
        var milestoneColumns = Rows("PRAGMA table_info(dev_milestones)").Select(column => column[1]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var progressColumns = string.Join(",", new[] { "progress_note", "progress_note_at", "progress_note_by" }
            .Select(column => milestoneColumns.Contains(column) ? column : "NULL"));
        var milestones = Rows("SELECT milestone_id,name,state,created_at,closed_at," + progressColumns + " FROM dev_milestones ORDER BY rowid")
            .Select(m => new
            {
                id = m[0], name = m[1], state = m[2], created_at = m[3], closed_at = m[4], progress_note = m[5], progress_note_at = m[6], progress_note_by = m[7],
                timeline = Timeline(events.Where(e => Evidence(Payload(e), "MilestoneId") == m[0])),
                ticket_counts = new { total = tickets.Count(t => t[5] == m[0]), completed = tickets.Count(t => t[5] == m[0] && Completed(t)), cancelled = tickets.Count(t => t[5] == m[0] && Cancelled(t)), failed = tickets.Count(t => t[5] == m[0] && Failed(t)) }
            }).ToArray();
        var prefix = project?.Plan.TicketPrefix ?? Rows("SELECT substr(key,15) FROM meta WHERE key LIKE 'ticket_number:%' ORDER BY key").FirstOrDefault()?[0]
            ?? (tickets.FirstOrDefault()?[0] is { } id ? id[..(id.LastIndexOf('-') + 1)] : "KKT-");
        var snapshot = new Dictionary<string, object?>
        {
            ["format"] = 2, ["generated_at"] = now,
            ["project"] = new { id = project?.Id, name = project?.Plan.Name ?? new DirectoryInfo(workspace).Name,
                summary = project?.Plan.Prompt ?? (File.Exists(Path.Combine(mewMew, "project-plan.md")) ? File.ReadAllText(Path.Combine(mewMew, "project-plan.md")) : ""),
                ticket_prefix = prefix, db_schema_version = int.Parse(Rows("SELECT value FROM meta WHERE key='schema_version'")[0][0]!, CultureInfo.InvariantCulture) },
            ["watermark"] = new { max_event_sequence = watermark }, ["milestones"] = milestones, ["tickets"] = ticketViews,
            ["pending_presentations"] = events.Count(e => e[3] == "wizard_presented" && !completedPresentations.Contains(e[1])),
            ["recent_events"] = events.Take(50).Select(e => new { sequence = long.Parse(e[0]!, CultureInfo.InvariantCulture), at = e[2],
                kind = Enum.Parse<TicketEventKind>(e[3]!.Replace("_", ""), true).ToString(), actor = e[4], ticket = e[5], milestone = Evidence(Payload(e), "MilestoneId") ?? tickets.FirstOrDefault(t => t[0] == e[5])?[5] }).ToArray()
        };
        transaction.Commit();
        try
        {
            var findings = (diagnose ?? Diagnose)();
            snapshot["doctor"] = new { errors = findings.Count(d => d.Severity == DiagnosticSeverity.Error), warnings = findings.Count(d => d.Severity == DiagnosticSeverity.Warning), checked_at = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) };
        }
        catch (Exception ex) { snapshot["doctor"] = null; snapshot["doctor_error"] = ex.Message; }
        var temporary = Path.Combine(Path.GetDirectoryName(outPath)!, ".snapshot-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(snapshot, Json), new UTF8Encoding(false));
            File.Move(temporary, outPath, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return new { result = "written", watermark, tickets = ticketViews.Length, milestones = milestones.Length };
    }
}

public sealed class SnapshotCommands(Func<string, bool, object> export, Action<object> emit)
{
    /// <param name="outPath">--out, Destination snapshot path.</param>
    /// <param name="full">Regenerate even when the event watermark is unchanged.</param>
    public void Export(string outPath, bool full = false) => emit(export(outPath, full));
}
