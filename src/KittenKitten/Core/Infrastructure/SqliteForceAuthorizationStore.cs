using MeOwVERsE.KittenKitten.Core.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed class SqliteForceAuthorizationStore(SqliteTicketingDatabase database) : IForceAuthorizationStore
{
    public void Add(ForceAuthorization authorization) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO force_authorizations(authorization_id,kind,scope_json,granted_by,granted_at,note)
            VALUES($id,'force','{"single_use":true}',$actor,$time,$reason)
            """, ("$id", authorization.AuthorizationId), ("$actor", authorization.GrantedBy.Value),
            ("$time", Utc(authorization.GrantedAt)), ("$reason", authorization.Reason));
        return true;
    });

    public IReadOnlyList<ForceAuthorization> ListAvailable() => database.Run(() =>
    {
        using var command = database.Command("SELECT authorization_id FROM force_authorizations ORDER BY granted_at");
        using var reader = command.ExecuteReader();
        var ids = new List<string>();
        while (reader.Read()) ids.Add(reader.GetString(0));
        reader.Close();
        return (IReadOnlyList<ForceAuthorization>)ids.Select(GetAvailable).OfType<ForceAuthorization>().ToArray();
    });

    public ForceAuthorization? GetAvailable(string id) => database.Run(() =>
    {
        using var command = database.Command("""
            SELECT authorization_id,granted_by,note,granted_at FROM force_authorizations a
            WHERE authorization_id=$id AND kind='force' AND json_extract(scope_json,'$.single_use')=1 AND revoked_at IS NULL
            AND (expires_at IS NULL OR julianday(expires_at)>julianday('now'))
            AND NOT EXISTS(SELECT 1 FROM force_operations o WHERE o.authorization_id=a.authorization_id)
            """, ("$id", id));
        using var reader = command.ExecuteReader();
        return reader.Read() ? new ForceAuthorization(reader.GetString(0), new(reader.GetString(1)),
            reader.GetString(2), Time(reader.GetString(3))) : null;
    });
}
