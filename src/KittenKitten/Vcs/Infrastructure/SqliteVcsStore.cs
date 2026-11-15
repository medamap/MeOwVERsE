using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Vcs.Infrastructure;

public sealed class SqliteVcsStore(SqliteTicketingDatabase database) : IVcsStore
{
    public void Save(VcsLink link) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO vcs_links(link_id,ticket_id,host_kind,branch_name,base_branch,pr_url,pr_state,merged_at)
            VALUES($id,$ticket,$host,$branch,$base,$url,$state,$merged)
            ON CONFLICT(link_id) DO UPDATE SET pr_url=excluded.pr_url,pr_state=excluded.pr_state,merged_at=excluded.merged_at
            """, ("$id", link.LinkId.ToString()), ("$ticket", link.TicketId.Value), ("$host", Name(link.HostKind)),
            ("$branch", link.BranchName), ("$base", link.BaseBranch), ("$url", link.PrUrl), ("$state", link.PrState),
            ("$merged", link.MergedAt is { } at ? Utc(at) : null));
        return true;
    });
    public VcsLink? Get(Guid id) => database.Run(() => Read("link_id=$id", id.ToString()).SingleOrDefault());
    public IReadOnlyList<VcsLink> GetByTicket(TicketId id) => database.Run(() => Read("ticket_id=$id", id.Value));
    private IReadOnlyList<VcsLink> Read(string predicate, string value)
    {
        using var command = database.Command("SELECT link_id,ticket_id,host_kind,branch_name,base_branch,pr_url,pr_state,merged_at FROM vcs_links WHERE " + predicate + " ORDER BY rowid", ("$id", value));
        using var reader = command.ExecuteReader();
        List<VcsLink> result = [];
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), new(reader.GetString(1)),
            EnumValue<VcsHost>(reader.GetString(2)), reader.GetString(3), reader.GetString(4), Optional(reader, 5),
            Optional(reader, 6), Optional(reader, 7) is { } at ? Time(at) : null));
        return result;
    }
    public void RequireActor(ActorId actor, bool boss = false) => database.Run(() =>
    {
        using var command = database.Command("SELECT COUNT(*) FROM actors WHERE actor_id=$id AND state='active' AND actor_kind<>'system'" +
            (boss ? " AND is_boss=1 AND actor_kind='human'" : ""), ("$id", actor.Value));
        if ((long)command.ExecuteScalar()! != 1) throw new InvalidOperationException(boss ? "An active boss must approve VCS operations." : "An active registered actor is required.");
        return true;
    });
    public void AddApproval(VcsApproval approval) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO vcs_authorizations(authorization_id,link_id,operation,granted_by,granted_at,reason,repository_path)
            VALUES($id,$link,$operation,$actor,$at,$reason,$path)
            """, ("$id", approval.AuthorizationId), ("$link", approval.LinkId.ToString()), ("$operation", Name(approval.Operation)),
            ("$actor", approval.GrantedBy.Value), ("$at", Utc(approval.GrantedAt)), ("$reason", approval.Reason), ("$path", approval.RepositoryPath));
        return true;
    });
    public VcsApproval? GetApproval(string id) => database.Run(() =>
    {
        using var command = database.Command("""
            SELECT authorization_id,link_id,operation,granted_by,granted_at,reason,repository_path
            FROM vcs_authorizations WHERE authorization_id=$id AND consumed_at IS NULL AND revoked_at IS NULL
            AND (expires_at IS NULL OR julianday(expires_at)>julianday('now'))
            """, ("$id", id));
        using var reader = command.ExecuteReader();
        return reader.Read() ? new VcsApproval(reader.GetString(0), Guid.Parse(reader.GetString(1)), EnumValue<VcsOperation>(reader.GetString(2)),
            new(reader.GetString(3)), Time(reader.GetString(4)), reader.GetString(5), reader.GetString(6)) : null;
    });
    public void ConsumeApproval(string id, DateTimeOffset now) => database.Run(() =>
    {
        using var command = database.Command("UPDATE vcs_authorizations SET consumed_at=$at WHERE authorization_id=$id AND consumed_at IS NULL AND revoked_at IS NULL", ("$id", id), ("$at", Utc(now)));
        if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("Approval has already been consumed.");
        return true;
    });
}
