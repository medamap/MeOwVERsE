using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

public sealed class SqliteExecutionIntentStore(SqliteTicketingDatabase database) : IExecutionIntentStore
{
    private readonly string nonce = Guid.NewGuid().ToString();
    private static string Canonical(string path)
    {
        var full = Path.GetFullPath(path);
        var parts = full.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var current = Path.GetPathRoot(full)!;
        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (entry.LinkTarget is not null) current = entry.ResolveLinkTarget(true)?.FullName
                ?? throw new IOException("Cannot resolve project binding.");
        }
        return current;
    }
    public string ResolveWorkspace(string path) => Canonical(path);
    private string Project => Canonical(database.DatabasePath);
    public IDisposable? TryAcquire()
    {
        // Persistent inode: never unlink this file, including during disposal or recovery.
        var path = Project + ".execution.lock";
        if (new FileInfo(path).LinkTarget is not null) throw new IOException("Execution lock cannot be a symbolic link.");
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }
    public T Atomic<T>(Func<T> action) => database.Run(action);
    public ExecutionIntent? Get(string id) => database.Run(() => Read("intent_id=$id", id).SingleOrDefault());
    public ExecutionIntent? ForAttempt(Guid id) => database.Run(() => Read("attempt_id=$id", id.ToString()).SingleOrDefault());
    private List<ExecutionIntent> Read(string predicate, string id)
    {
        using var cmd = database.Command("SELECT intent_id,state,version,proposed_attempt_id,attempt_id,ticket_id,actor_id,request_json,request_hash,owner_nonce,observed_external_id,ticket_version FROM execution_intents WHERE " + predicate, ("$id", id));
        using var r = cmd.ExecuteReader(); List<ExecutionIntent> values = [];
        while (r.Read()) values.Add(new(r.GetString(0), r.GetString(1), r.GetInt32(2), Guid.Parse(r.GetString(3)),
            r.IsDBNull(4) ? null : Guid.Parse(r.GetString(4)), r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8), r.GetString(9), Optional(r, 10), r.GetString(11)));
        return values;
    }
    public bool LegacyUnfinished => database.Run(() =>
    {
        using var cmd = database.Command("SELECT count(*) FROM session_attempts a WHERE ended_at IS NULL AND NOT EXISTS(SELECT 1 FROM execution_intents i WHERE i.attempt_id=a.attempt_id)");
        return (long)cmd.ExecuteScalar()! > 0;
    });
    public bool Recover(DateTimeOffset now) => database.Run(() =>
    {
        // A manual intent launches no external process: its open session is the record of truth,
        // so an absent owner process never makes it uncertain.
        var active = Read("state NOT IN ('finished','abandoned') AND cli_kind<>'manual' AND $id=$id", "all");
        foreach (var intent in active)
        {
            if (intent.State == "uncertain") continue;
            // A reserved request is releasable only with positive owner disappearance evidence.
            var gone = OwnerGone(intent.IntentId);
            Change(intent, intent.State == "reserved" && gone ? "abandoned" : "uncertain", now,
                intent.State == "reserved" && gone ? "owner_gone_never_launched" : "owner_lost_lookup_unsupported_liveness_unknown");
        }
        using var legacy = database.Command("SELECT a.attempt_id FROM session_attempts a WHERE a.ended_at IS NULL AND NOT EXISTS(SELECT 1 FROM execution_intents i WHERE i.attempt_id=a.attempt_id) AND NOT EXISTS(SELECT 1 FROM execution_intent_events e WHERE e.attempt_id=a.attempt_id AND e.reason='legacy_unowned')");
        List<string> ids = []; using (var r = legacy.ExecuteReader()) while (r.Read()) ids.Add(r.GetString(0));
        foreach (var id in ids) database.Execute("INSERT INTO execution_intent_events(attempt_id,occurred_at,reason,evidence) VALUES($id,$now,'legacy_unowned','Recovery blocked; no historical intent fabricated; lookup unsupported, liveness unknown')", ("$id", id), ("$now", Utc(now)));
        return LegacyUnfinished || Read("state NOT IN ('finished','abandoned') AND cli_kind<>'manual' AND $id=$id", "all").Count > 0;
    });
    private bool OwnerGone(string id)
    {
        using var cmd = database.Command("SELECT owner_host,owner_pid,owner_started_at FROM execution_intents WHERE intent_id=$id", ("$id", id));
        using var r = cmd.ExecuteReader(); r.Read();
        if (r.GetString(0) != Environment.MachineName) return false;
        try { using var process = Process.GetProcessById(r.GetInt32(1)); return process.HasExited || Utc(process.StartTime.ToUniversalTime()) != r.GetString(2); }
        catch (ArgumentException) { return true; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }
    public ExecutionIntent Reserve(string id, TicketId ticket, ActorId actor, string cli, string operation,
        string workspace, string requestJson, string ticketVersion, string? body, string? expectedId, DateTimeOffset now) => database.Run(() =>
    {
        if (LegacyUnfinished) throw new InvalidOperationException("recovery_required");
        // A manual intent launches no external process and therefore fences no new launch.
        using (var active = database.Command("SELECT count(*) FROM execution_intents WHERE state NOT IN ('finished','abandoned') AND cli_kind<>'manual'"))
            if ((long)active.ExecuteScalar()! != 0) throw new InvalidOperationException("recovery_required");
        using (var binding = database.Command("SELECT workspace FROM execution_intents WHERE workspace<>$workspace LIMIT 1", ("$workspace", Canonical(workspace))))
            if (binding.ExecuteScalar() is not null) throw new InvalidOperationException("project_workspace_binding_mismatch");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(requestJson)));
        var proposed = Guid.NewGuid();
        using var process = Process.GetCurrentProcess();
        database.Execute("""
            INSERT INTO execution_intents(intent_id,project_key,workspace,ticket_id,actor_id,cli_kind,operation,request_json,request_hash,ticket_version,
                external_session_pk,expected_external_id,state,version,proposed_attempt_id,owner_nonce,owner_host,owner_pid,owner_started_at,created_at,updated_at)
            VALUES($id,$project,$workspace,$ticket,$actor,$cli,$operation,$request,$hash,$ticketVersion,$body,$expected,'reserved',1,$proposed,$owner,$host,$pid,$started,$now,$now)
            """, ("$id", id), ("$project", Project), ("$workspace", Canonical(workspace)), ("$ticket", ticket.Value), ("$actor", actor.Value),
            ("$cli", cli), ("$operation", operation), ("$request", requestJson), ("$hash", hash), ("$ticketVersion", ticketVersion),
            ("$body", body), ("$expected", expectedId), ("$proposed", proposed.ToString()), ("$owner", nonce),
            ("$host", Environment.MachineName), ("$pid", Environment.ProcessId), ("$started", Utc(process.StartTime.ToUniversalTime())), ("$now", Utc(now)));
        database.Execute("INSERT INTO execution_intent_events(intent_id,occurred_at,to_state,to_version,reason) VALUES($id,$now,'reserved',1,'admission_reserved')", ("$id", id), ("$now", Utc(now)));
        return Get(id)!;
    });
    public ExecutionIntent Change(ExecutionIntent intent, string state, DateTimeOffset now, string reason,
        string? observedId = null, Guid? attempt = null, string? actor = null, string? evidence = null, DateTimeOffset? exitObservedAt = null) => database.Run(() =>
    {
        var allowed = intent.State switch
        {
            "reserved" => state is "launching" or "abandoned" or "uncertain",
            "launching" => state is "launching" or "accepted" or "abandoned" or "uncertain",
            "accepted" => state is "stopping" or "finished" or "uncertain",
            "stopping" => state is "finished" or "uncertain",
            "uncertain" => actor is not null && state is "finished" or "abandoned",
            _ => false
        };
        if (!allowed) throw new InvalidOperationException("Invalid execution intent transition.");
        using var cmd = database.Command("""
            UPDATE execution_intents SET state=$state,version=version+1,updated_at=$now,
                observed_external_id=COALESCE($external,observed_external_id),attempt_id=COALESCE($attempt,attempt_id),
                capture_evidence=CASE WHEN $external IS NOT NULL THEN 'adapter.confirmed_session_event' ELSE capture_evidence END,
                launching_at=CASE WHEN $state='launching' THEN COALESCE(launching_at,$now) ELSE launching_at END,
                id_observed_at=CASE WHEN $external IS NOT NULL THEN $now ELSE id_observed_at END,
                accepted_at=CASE WHEN $state='accepted' THEN $now ELSE accepted_at END,
                resolved_at=CASE WHEN $state IN ('finished','abandoned') THEN $now ELSE resolved_at END,
                resolution_kind=CASE WHEN $actor IS NOT NULL THEN $reason ELSE resolution_kind END,
                completion_evidence=COALESCE($evidence,completion_evidence), process_exit_observed_at=COALESCE($exitObserved,process_exit_observed_at)
            WHERE intent_id=$id AND version=$version AND owner_nonce=$owner AND state=$from
            """, ("$state", state), ("$now", Utc(now)), ("$external", observedId), ("$attempt", attempt?.ToString()),
            ("$actor", actor), ("$reason", reason), ("$evidence", evidence), ("$exitObserved", exitObservedAt is { } exited ? Utc(exited) : null), ("$id", intent.IntentId), ("$version", intent.Version), ("$owner", intent.OwnerNonce), ("$from", intent.State));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("execution_intent_conflict");
        database.Execute("""
            INSERT INTO execution_intent_events(intent_id,attempt_id,occurred_at,from_state,to_state,from_version,to_version,actor_id,reason,evidence)
            VALUES($id,$attempt,$now,$from,$to,$version,$next,$actor,$reason,$evidence)
            """, ("$id", intent.IntentId), ("$attempt", (attempt ?? intent.AttemptId)?.ToString()), ("$now", Utc(now)),
            ("$from", intent.State), ("$to", state), ("$version", intent.Version), ("$next", intent.Version + 1), ("$actor", actor), ("$reason", reason), ("$evidence", evidence));
        return Get(intent.IntentId)!;
    });
    public void RecordLegacyResolution(Guid attempt, DateTimeOffset now, string actor, string reason, string evidence) => database.Run(() =>
    {
        database.Execute("INSERT INTO execution_intent_events(attempt_id,occurred_at,actor_id,reason,evidence) VALUES($attempt,$now,$actor,$reason,$evidence)",
            ("$attempt", attempt.ToString()), ("$now", Utc(now)), ("$actor", actor), ("$reason", reason), ("$evidence", evidence));
        return true;
    });

    public void PrepareBaseline(ExecutionIntent intent, string baseline) => database.Run(() =>
    {
        database.Execute("UPDATE execution_intents SET baseline_json=$baseline WHERE intent_id=$id AND version=$version AND state='reserved'", ("$baseline", baseline), ("$id", intent.IntentId), ("$version", intent.Version)); return true;
    });
}
