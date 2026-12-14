using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MeOwVERsE.Tower.Domain.Auth;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Infrastructure.Persistence;

/// <summary>
/// The SQLite implementation of the registry of the actor tokens (spec 5.2).
/// The tower keeps the SHA-256 hash of the token and never the value itself. The lookup hashes
/// the value the request carries and compares the hashes.
/// </summary>
public sealed class SqliteTokenRegistry : ITokenRegistry
{
    private readonly TowerDatabase _database;

    /// <summary>Creates the registry.</summary>
    public SqliteTokenRegistry(TowerDatabase database)
    {
        _database = database;
    }

    /// <summary>Finds the token record of a token value.</summary>
    public ActorToken? FindByValue(string value)
    {
        var hash = ActorToken.HashOf(value);
        using var command = Command("""
            SELECT * FROM actor_tokens WHERE token_hash = @hash
            """);
        command.Parameters.AddWithValue("@hash", hash);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ToToken(reader) : null;
    }

    /// <summary>Issues a token for an actor and a node.</summary>
    public (ActorToken Token, string Value) Issue(string actorId, string nodeId, DateTimeOffset now)
    {
        var issued = ActorToken.Issue(actorId, nodeId, now);
        using var command = Command("""
            INSERT INTO actor_tokens (token_hash, actor_id, node_id, expires_at, revoked)
            VALUES (@hash, @actor, @node, @expires, 0)
            """);
        command.Parameters.AddWithValue("@hash", issued.Token.TokenHash);
        command.Parameters.AddWithValue("@actor", actorId);
        command.Parameters.AddWithValue("@node", nodeId);
        command.Parameters.AddWithValue("@expires", Timestamps.Format(issued.Token.ExpiresAt));
        command.ExecuteNonQuery();
        return issued;
    }

    /// <summary>
    /// Stores the hash of a token value that is already known.
    /// The tower never issues a token value it knows in advance: the value is generated when the
    /// token is issued. The seeding of a test tower is the one exception, because the client of a
    /// seeded tower must know the value beforehand. The tower still keeps only the hash.
    /// </summary>
    public void Adopt(string value, string actorId, string nodeId, DateTimeOffset now)
    {
        using var command = Command("""
            INSERT INTO actor_tokens (token_hash, actor_id, node_id, expires_at, revoked)
            VALUES (@hash, @actor, @node, @expires, 0)
            ON CONFLICT (token_hash) DO UPDATE SET
                actor_id = excluded.actor_id,
                node_id = excluded.node_id,
                expires_at = excluded.expires_at,
                revoked = 0
            """);
        command.Parameters.AddWithValue("@hash", ActorToken.HashOf(value));
        command.Parameters.AddWithValue("@actor", actorId);
        command.Parameters.AddWithValue("@node", nodeId);
        command.Parameters.AddWithValue("@expires", Timestamps.Format(now.AddDays(ActorToken.ValidityDays)));
        command.ExecuteNonQuery();
    }

    /// <summary>Revokes the token of a node.</summary>
    public void RevokeNode(string nodeId, DateTimeOffset now)
    {
        using var command = Command("""
            UPDATE actor_tokens SET revoked = 1 WHERE node_id = @node
            """);
        command.Parameters.AddWithValue("@node", nodeId);
        command.ExecuteNonQuery();
    }

    /// <summary>Every token record the registry holds.</summary>
    public IReadOnlyList<ActorToken> All()
    {
        using var command = Command("""
            SELECT * FROM actor_tokens ORDER BY token_hash
            """);
        var tokens = new List<ActorToken>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) tokens.Add(ToToken(reader));
        return tokens;
    }

    /// <summary>Creates a command on the connection of the tower.</summary>
    private SqliteCommand Command(string sql)
    {
        var command = _database.Connection().CreateCommand();
        command.CommandText = sql;
        return command;
    }

    /// <summary>Reads a token from a row of the actor_tokens table.</summary>
    private static ActorToken ToToken(SqliteDataReader reader) => new(
        reader.GetString(reader.GetOrdinal("actor_id")),
        reader.GetString(reader.GetOrdinal("token_hash")),
        reader.GetString(reader.GetOrdinal("node_id")),
        Timestamps.Parse(reader.GetString(reader.GetOrdinal("expires_at"))),
        reader.GetInt64(reader.GetOrdinal("revoked")) == 1);
}
