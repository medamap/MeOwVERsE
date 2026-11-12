using System.Globalization;
using Microsoft.Data.Sqlite;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Infrastructure;

/// <summary>One SQLite snapshot, including optional future MV4 tables, without migrations.</summary>
internal sealed class SqliteContextSource(string connectionString, string workspace, string mewMew) : IContextSource
{
    public ContextSnapshot Read()
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        List<string[]> Rows(string sql)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            var rows = new List<string[]>();
            while (reader.Read()) rows.Add(Enumerable.Range(0, reader.FieldCount)
                .Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)!).ToArray());
            return rows;
        }
        bool Has(string table) => Rows($"SELECT name FROM sqlite_master WHERE type='table' AND name='{table}'").Count > 0;
        string Ref(string reference) => Path.GetFullPath(reference, mewMew);
        string Excerpt(string reference)
        {
            var path = Ref(reference);
            if (!File.Exists(path)) return $"{path} (missing)";
            using var reader = File.OpenText(path);
            var buffer = new char[1000];
            var count = reader.ReadBlock(buffer, 0, buffer.Length);
            return $"{path}; excerpt={new string(buffer, 0, count).Replace('\r', ' ').Replace('\n', ' ')}";
        }
        var reportRows = Rows("SELECT ticket_id,body_ref FROM reports ORDER BY seq DESC");
        var archiveRows = Rows("SELECT ticket_id,zip_path FROM archives ORDER BY seq DESC");
        string Latest(string ticket)
        {
            var reports = reportRows.FirstOrDefault(r => r[0] == ticket);
            var archive = archiveRows.FirstOrDefault(r => r[0] == ticket);
            return $"report={(reports is null ? "none" : Excerpt(reports[1]))}; archive={(archive is null ? "none" : Ref(archive[1]))}";
        }
        var stamp = Rows("SELECT MAX(event_id),COALESCE(MAX(rowid),0) FROM events")[0];
        var tickets = Rows("SELECT ticket_id,title,status,previous_status,instruction_ref FROM tickets ORDER BY ticket_id");
        var open = tickets.Where(t => t[2] is not ("accepted" or "cancelled")).ToArray();
        var manual = Rows(Has("manual_operation_notes")
            ? "SELECT e.event_id,e.ticket_id,e.payload_json FROM events e WHERE e.is_manual=1 AND NOT EXISTS (SELECT 1 FROM manual_operation_notes n WHERE n.event_id=e.event_id AND n.acknowledged_by IS NOT NULL AND n.acknowledged_at IS NOT NULL) ORDER BY e.rowid"
            : "SELECT event_id,ticket_id,payload_json FROM events WHERE is_manual=1 ORDER BY rowid");
        var decisions = Rows("SELECT ticket_id,stage,decision,reason,judge_actor_id,model,session_ref,decided_at,entry_hash,verdict_id,prev_hash,reason_code,reason_location,reverses_verdict_id FROM verdicts ORDER BY decided_at DESC,rowid DESC")
            .Select(v => $"- {v[7]} {v[0]} {v[1]}/{v[2]}: {v[3]} (judge={v[4]}; model={v[5]}; session={v[6]}; entry_hash={v[8]}; verdict={v[9]}; prev_hash={v[10]}; reason_code={v[11]}; location={v[12]}; reverses={v[13]})").ToArray();
        var memoryAvailable = Has("memory_items");
        var memory = memoryAvailable ? Rows("SELECT item_id,importance,kind,body,source_ref,created_at,superseded_by FROM memory_items")
            .Select(m => new MemoryItem(m[0], Enum.Parse<MemoryImportance>(m[1], true), m[2], m[3], m[4],
                DateTimeOffset.Parse(m[5], CultureInfo.InvariantCulture), m[6].Length == 0 ? null : m[6])).ToArray() : [];
        var result = new ContextSnapshot(stamp[0].Length == 0 ? null : stamp[0], long.Parse(stamp[1], CultureInfo.InvariantCulture),
            tickets.Select(t => $"- {t[0]} [{t[2]}] {t[1]}").ToArray(), decisions,
            open.Select(t => $"- {t[0]} [{t[2]}] {t[1]}; resume_status={t[3]}; instruction={(t[4].Length == 0 ? "none" : Ref(t[4]))}; {Latest(t[0])}")
                .Concat(manual.Select(m => $"- 未確認の手動操作: event={m[0]}; ticket={m[1]}; payload={m[2]}" )).ToArray(),
            open.Where(t => t[2] == "ready").Select(t => $"- {t[0]} {t[1]}; instruction={(t[4].Length == 0 ? "none" : Ref(t[4]))}; workspace={workspace}").ToArray(),
            memory, manual.Count > 0, memoryAvailable);
        transaction.Commit();
        return result;
    }
}
