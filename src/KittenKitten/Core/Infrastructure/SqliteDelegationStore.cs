using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed class SqliteDelegationStore(SqliteTicketingDatabase database) : IDelegationStore
{
    public IReadOnlyList<Delegation> List() => database.Run(() =>
    {
        using var command = database.Command("SELECT authorization_id,scope_json,granted_by,granted_at,expires_at,note,revoked_at FROM force_authorizations WHERE kind='delegation' ORDER BY rowid");
        using var reader = command.ExecuteReader();
        var result = new List<Delegation>();
        while (reader.Read()) result.Add(new(reader.GetString(0), JsonSerializer.Deserialize<DelegationScope>(reader.GetString(1))!,
            new(reader.GetString(2)), Time(reader.GetString(3)), Optional(reader, 4) is { } end ? Time(end) : null,
            reader.GetString(5), Optional(reader, 6) is { } revoked ? Time(revoked) : null));
        return (IReadOnlyList<Delegation>)result;
    });
    public void Save(Delegation delegation) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO force_authorizations(authorization_id,kind,scope_json,granted_by,granted_at,expires_at,note,revoked_at)
            VALUES($id,'delegation',$scope,$actor,$at,$end,$note,$revoked)
            ON CONFLICT(authorization_id) DO UPDATE SET revoked_at=excluded.revoked_at
            """, ("$id", delegation.Id), ("$scope", JsonSerializer.Serialize(delegation.Scope)),
            ("$actor", delegation.GrantedBy.Value), ("$at", Utc(delegation.GrantedAt)),
            ("$end", delegation.ExpiresAt is { } end ? Utc(end) : null), ("$note", delegation.Reason),
            ("$revoked", delegation.RevokedAt is { } revoked ? Utc(revoked) : null));
        return true;
    });
    public void SaveFailureLesson(string id, string body, string source, DateTimeOffset now) => database.Run(() =>
    {
        database.Execute("INSERT INTO memory_items(item_id,importance,kind,body,source_ref,created_at) VALUES($id,'high','note',$body,$source,$now)",
            ("$id", id), ("$body", body), ("$source", source), ("$now", Utc(now)));
        return true;
    });
}
