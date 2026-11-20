using MeOwVERsE.KittenKitten.Core.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed class SqliteGuidanceStore(SqliteTicketingDatabase database) : IGuidanceStore
{
    public void RequireActor(ActorId actor, bool boss = false) => database.Run(() =>
    {
        using var command = database.Command("SELECT COUNT(*) FROM actors WHERE actor_id=$id AND state='active' AND actor_kind<>'system'" +
            (boss ? " AND is_boss=1 AND actor_kind='human'" : ""), ("$id", actor.Value));
        if ((long)command.ExecuteScalar()! != 1) throw new InvalidOperationException("An active registered actor (boss for decisions) is required.");
        return true;
    });
    public BranchStrategy? GetStrategy() => database.Run(() =>
    {
        using var command = database.Command("SELECT main_branch,develop_branch,milestone_pattern,ticket_pattern FROM branch_strategy");
        using var reader = command.ExecuteReader();
        return reader.Read() ? new BranchStrategy(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)) : null;
    });
    public void SaveStrategy(BranchStrategy strategy) => database.Run(() =>
    {
        database.Execute("INSERT OR REPLACE INTO branch_strategy VALUES(1,$main,$develop,$milestone,$ticket)",
            ("$main", strategy.Main), ("$develop", strategy.Develop), ("$milestone", strategy.MilestonePattern), ("$ticket", strategy.TicketPattern));
        return true;
    });
    public IReadOnlyList<DevelopmentMilestone> Milestones() => database.Run(() =>
    {
        using var command = database.Command("SELECT milestone_id,name,repo_ref,branch_name,state,created_at,closed_at,progress_note,progress_note_at,progress_note_by FROM dev_milestones ORDER BY rowid");
        using var reader = command.ExecuteReader();
        List<DevelopmentMilestone> result = [];
        while (reader.Read()) result.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), Time(reader.GetString(5)), Optional(reader, 6) is { } at ? Time(at) : null,
            Optional(reader, 7), Optional(reader, 8) is { } noteAt ? Time(noteAt) : null, Optional(reader, 9)));
        return result;
    });
    public void SaveMilestone(DevelopmentMilestone milestone) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO dev_milestones VALUES($id,$name,$repo,$branch,$state,$created,$closed,$note,$note_at,$note_by)
            ON CONFLICT(milestone_id) DO UPDATE SET state=excluded.state,closed_at=excluded.closed_at,
                progress_note=excluded.progress_note,progress_note_at=excluded.progress_note_at,progress_note_by=excluded.progress_note_by
            """, ("$id", milestone.Id), ("$name", milestone.Name), ("$repo", milestone.Repository), ("$branch", milestone.Branch),
            ("$state", milestone.State), ("$created", Utc(milestone.CreatedAt)), ("$closed", milestone.ClosedAt is { } at ? Utc(at) : null),
            ("$note", milestone.ProgressNote), ("$note_at", milestone.ProgressNoteAt is { } noteAt ? Utc(noteAt) : null),
            ("$note_by", milestone.ProgressNoteBy));
        return true;
    });
    public PromptTemplate? GetTemplate(JunctureKind kind) => database.Run(() =>
    {
        using var command = database.Command("""
            SELECT t.template_id,t.version,t.body FROM prompt_templates t JOIN active_prompt_templates a
            ON a.template_id=t.template_id AND a.version=t.version WHERE a.juncture_kind=$kind
            """, ("$kind", Name(kind)));
        using var reader = command.ExecuteReader();
        return reader.Read() ? new PromptTemplate(reader.GetString(0), kind, reader.GetString(1), reader.GetString(2)) : null;
    });
    public void SaveTemplate(PromptTemplate template, DateTimeOffset now) => database.Run(() =>
    {
        using (var command = database.Command("SELECT juncture_kind,body FROM prompt_templates WHERE template_id=$id AND version=$version",
            ("$id", template.Id), ("$version", template.Version)))
        using (var reader = command.ExecuteReader())
            if (reader.Read() && (reader.GetString(0) != Name(template.Kind) || reader.GetString(1) != template.Body))
                throw new InvalidOperationException("A template version is immutable; use a new version.");
        database.Execute("INSERT OR IGNORE INTO prompt_templates VALUES($id,$kind,$version,$body,$at)",
            ("$id", template.Id), ("$kind", Name(template.Kind)), ("$version", template.Version), ("$body", template.Body), ("$at", Utc(now)));
        database.Execute("INSERT OR REPLACE INTO active_prompt_templates VALUES($kind,$id,$version)",
            ("$kind", Name(template.Kind)), ("$id", template.Id), ("$version", template.Version));
        return true;
    });
}
