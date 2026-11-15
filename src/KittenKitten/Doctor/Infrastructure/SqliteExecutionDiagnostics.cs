using System.Globalization;
using Microsoft.Data.Sqlite;
using MeOwVERsE.KittenKitten.Doctor.Domain;

namespace MeOwVERsE.KittenKitten.Doctor.Infrastructure;

public sealed partial class SqliteDoctorSource
{
    private static void InspectExecution(SqliteConnection connection, SqliteTransaction transaction, List<Diagnostic> findings, DateTimeOffset now)
    {
        if (Rows(connection, transaction, "SELECT name FROM sqlite_master WHERE type='table' AND name='execution_intents'").Count == 0) return;
        foreach (var row in Rows(connection, transaction, """
            SELECT intent_id,state,updated_at,owner_host,owner_pid,COALESCE(attempt_id,''),version
            FROM execution_intents WHERE state NOT IN ('finished','abandoned')
            """))
        {
            var evidence = $"phase={row[1]}; last_observed={row[2]}; owner={row[3]}/{row[4]}; attempt={row[5]}; version={row[6]}; lookup/attach unsupported; liveness unknown";
            findings.Add(new("execution-intent-pending", row[0], "Unresolved execution control intent.", DiagnosticSeverity.Warning, evidence));
            if (row[1] == "uncertain") findings.Add(new("execution-recovery-required", row[0], "Verify execution absence and evidence, then resolve manually.", Evidence: evidence));
            if (row[1] is "reserved" or "launching" && DateTimeOffset.TryParse(row[2], CultureInfo.InvariantCulture, out var observed) && now - observed > TimeSpan.FromMinutes(5))
                findings.Add(new("execution-intent-stale", row[0], "Last observation is older than five minutes; age does not release ownership.", DiagnosticSeverity.Warning, evidence));
        }
        foreach (var row in Rows(connection, transaction, """
            SELECT a.attempt_id FROM session_attempts a WHERE a.ended_at IS NULL
            AND NOT EXISTS(SELECT 1 FROM execution_intents i WHERE i.attempt_id=a.attempt_id)
            """))
        {
            findings.Add(new("execution-unowned-attempt", row[0], "Unfinished attempt has no intent ownership; process liveness is unknown."));
            findings.Add(new("execution-recovery-required", row[0], "Legacy unfinished attempt blocks launch; verify absence and resolve manually."));
        }
        foreach (var row in Rows(connection, transaction, """
            SELECT i.intent_id FROM execution_intents i LEFT JOIN session_attempts a ON a.attempt_id=i.attempt_id
            WHERE (i.state IN ('accepted','stopping','finished') AND a.attempt_id IS NULL)
                OR (i.attempt_id IS NOT NULL AND (a.ticket_id<>i.ticket_id OR a.worker_actor_id<>i.actor_id OR a.attempt_id<>i.proposed_attempt_id))
                OR (i.state IN ('accepted','stopping') AND a.ended_at IS NOT NULL)
                OR (i.state='finished' AND a.ended_at IS NULL)
                OR (i.state='abandoned' AND i.attempt_id IS NOT NULL)
            UNION SELECT project_key FROM execution_intents WHERE state NOT IN ('finished','abandoned') GROUP BY project_key HAVING count(*)>1
            """)) findings.Add(new("execution-intent-inconsistent", row[0], "Execution intent and attempt binding or terminal state disagree."));
        foreach (var row in Rows(connection, transaction, "SELECT intent_id FROM execution_intents WHERE state='finished' AND resolution_kind='recovery_execution_absent_result_unknown' UNION SELECT attempt_id FROM execution_intent_events WHERE intent_id IS NULL AND reason='recovery_execution_absent_result_unknown'"))
            findings.Add(new("execution-result-unknown", row[0], "Execution absence verified; outcome unknown. ended_at is the resolution time, not the actual process exit time.", DiagnosticSeverity.Warning));
    }
}
