using System.Globalization;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

/// <summary>Only explicitly boss-authored fields, never whole serialized/generated payloads.</summary>
public sealed class SqliteUserLanguageStore(SqliteTicketingDatabase database) : IUserLanguageStore
{
    private string? Get(string key)
    {
        using var command = database.Command("SELECT value FROM meta WHERE key=$key", ("$key", key));
        return command.ExecuteScalar() as string;
    }
    private void Put(string key, string value) => database.Execute(
        "INSERT INTO meta(key,value) VALUES($key,$value) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$key", key), ("$value", value));
    public UserLanguage Read() => database.Run(() => new UserLanguage(
        Get("user_language") is { } code && code != "undetermined" ? code : null,
        Get("user_language_source") ?? "detected",
        double.TryParse(Get("user_language_confidence"), CultureInfo.InvariantCulture, out var confidence) ? confidence : 0,
        Get("user_language_detected_at") is { Length: > 0 } at ? DateTimeOffset.Parse(at, CultureInfo.InvariantCulture) : null));
    public string? Watermark => database.Run(() => Get("user_language_watermark"));
    public void Save(UserLanguage value, string? watermark) => database.Run(() =>
    {
        Put("user_language", value.Language ?? "undetermined"); Put("user_language_source", value.Source);
        Put("user_language_confidence", value.Confidence.ToString("R", CultureInfo.InvariantCulture));
        Put("user_language_detected_at", value.DetectedAt?.ToString("O", CultureInfo.InvariantCulture) ?? "");
        Put("user_language_watermark", watermark ?? ""); return true;
    });
    public void SetPlan(string prompt, ActorId boss) => database.Run(() =>
    {
        new SqliteGuidanceStore(database).RequireActor(boss, boss: true);
        Put("user_language_plan", prompt); return true;
    });
    public IReadOnlyList<LanguageSample> Samples() => database.Run(() =>
    {
        List<LanguageSample> result = [];
        if (Get("user_language_plan") is { } plan) result.Add(new("plan", plan));
        var bosses = new HashSet<string>(StringComparer.Ordinal);
        using (var command = database.Command("SELECT actor_id FROM actors WHERE actor_kind='human' AND is_boss=1"))
        using (var reader = command.ExecuteReader()) while (reader.Read()) bosses.Add(reader.GetString(0));
        var history = new SqliteTicketEventStore(database).GetAll();
        foreach (var e in history.Where(e => bosses.Contains(e.ActorId.Value)))
        {
            // WizardCompleted copies the agent/template Body. Only Result and BossDecision are human input.
            var text = e.EventKind switch
            {
                TicketEventKind.ProjectInitializationStarted => e.Reason is null ? null : JsonSerializer.Deserialize<ProjectInitialization>(e.Reason)?.Plan.Prompt,
                TicketEventKind.WizardCompleted => e.Guidance?.Result + "\n" + e.Guidance?.BossDecision,
                TicketEventKind.MilestoneProgressNoteUpdated or TicketEventKind.DeliveryPrepared => e.Guidance?.Body,
                TicketEventKind.ProgressReported => e.Progress?.Note,
                TicketEventKind.StatusChanged when e.IsManual => e.Reason,
                TicketEventKind.ForceApplied or TicketEventKind.VerdictRegistered or
                    TicketEventKind.VerdictReversed or TicketEventKind.VcsApprovalGranted => e.Reason,
                TicketEventKind.DelegationGranted => e.Delegation?.Grant.Reason,
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(text)) result.Add(new("event:" + e.EventId, text));
        }
        // Immutable instruction captures retain authorship even if live files are later edited by agents.
        var versions = new List<DocumentVersion>();
        using (var command = database.Command("""
            SELECT v.ref,v.version,v.blob_hash,v.size,v.captured_at,v.captured_by,v.source
            FROM artifact_versions v JOIN actors a ON a.actor_id=v.captured_by
            WHERE a.actor_kind='human' AND a.is_boss=1 AND v.source='instruction'
                AND NOT EXISTS (SELECT 1 FROM instruction_proposals p JOIN actors pa ON pa.actor_id=p.proposed_by
                    WHERE p.instruction_ref=v.ref AND NOT (pa.actor_kind='human' AND pa.is_boss=1))
            ORDER BY v.ref,v.version
            """))
        using (var reader = command.ExecuteReader())
            while (reader.Read()) versions.Add(new(reader.GetString(0), reader.GetInt32(1), reader.GetString(2), reader.GetInt64(3),
                SqliteTicketingDatabase.Time(reader.GetString(4)), reader.GetString(5), reader.GetString(6)));
        var snapshots = new DocumentSnapshotStore(sql => database.Command(sql));
        foreach (var version in versions)
        {
            using var content = snapshots.Open(version);
            using var reader = new StreamReader(content);
            result.Add(new($"instruction:{version.Ref}:{version.Version}", reader.ReadToEnd()));
        }
        using (var command = database.Command("""
            SELECT p.proposal_id,p.draft FROM instruction_proposals p JOIN actors a ON a.actor_id=p.proposed_by
            WHERE a.actor_kind='human' AND a.is_boss=1 AND p.state='registered'
            ORDER BY p.proposal_id
            """))
        using (var reader = command.ExecuteReader())
            while (reader.Read()) result.Add(new("proposal:" + reader.GetString(0), reader.GetString(1)));
        using (var command = database.Command("""
            SELECT f.authorization_id,f.note FROM force_authorizations f JOIN actors a ON a.actor_id=f.granted_by
            WHERE a.actor_kind='human' AND a.is_boss=1
            ORDER BY f.authorization_id
            """))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                if (!reader.IsDBNull(1)) result.Add(new("force:" + reader.GetString(0), reader.GetString(1)));
        return result;
    });
}
