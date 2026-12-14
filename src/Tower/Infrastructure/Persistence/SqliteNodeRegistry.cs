using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MeOwVERsE.Tower.Domain.Auth;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Infrastructure.Persistence;

/// <summary>
/// The SQLite implementation of the registry of the nodes (spec 5.3).
/// The registry holds the scope of every node and the instant the node was seen last. The last
/// seen instant is the survival signal of the tower: there is no dedicated heartbeat traffic
/// (spec 5.4).
/// </summary>
public sealed class SqliteNodeRegistry : INodeRegistry
{
    private readonly TowerDatabase _database;

    /// <summary>Creates the registry.</summary>
    public SqliteNodeRegistry(TowerDatabase database)
    {
        _database = database;
    }

    /// <summary>The node with the given identity, or null when it is not registered.</summary>
    public Node? Find(string nodeId)
    {
        using var command = Command("""
            SELECT * FROM nodes WHERE node_id = @node
            """);
        command.Parameters.AddWithValue("@node", nodeId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ToNode(reader) : null;
    }

    /// <summary>The node that speaks for the given actor, or null when it is not registered.</summary>
    public Node? FindByActor(string actorId)
    {
        using var command = Command("""
            SELECT * FROM nodes WHERE actor_id = @actor ORDER BY node_id LIMIT 1
            """);
        command.Parameters.AddWithValue("@actor", actorId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ToNode(reader) : null;
    }

    /// <summary>Registers a node.</summary>
    public Node Register(string nodeId, string actorId, string machine,
        IReadOnlyList<string> scopeDomainIds, DateTimeOffset now)
    {
        using (var command = Command("""
            INSERT INTO nodes (node_id, actor_id, machine, scope_domain_ids, state, last_seen)
            VALUES (@node, @actor, @machine, @scope, @state, @last_seen)
            ON CONFLICT (node_id) DO UPDATE SET
                actor_id = excluded.actor_id,
                machine = excluded.machine,
                scope_domain_ids = excluded.scope_domain_ids,
                state = excluded.state
            """))
        {
            command.Parameters.AddWithValue("@node", nodeId);
            command.Parameters.AddWithValue("@actor", actorId);
            command.Parameters.AddWithValue("@machine", machine);
            command.Parameters.AddWithValue("@scope", JsonSerializer.Serialize(scopeDomainIds));
            command.Parameters.AddWithValue("@state", Node.StateActive);
            command.Parameters.AddWithValue("@last_seen", Timestamps.Format(now));
            command.ExecuteNonQuery();
        }

        var node = Find(nodeId);
        if (node is null)
            throw new InvalidOperationException($"The node {nodeId} could not be registered.");
        return node;
    }

    /// <summary>Revokes a node. The revocation takes effect at once.</summary>
    public void Revoke(string nodeId, DateTimeOffset now)
    {
        using var command = Command("""
            UPDATE nodes SET state = @state WHERE node_id = @node
            """);
        command.Parameters.AddWithValue("@state", Node.StateRevoked);
        command.Parameters.AddWithValue("@node", nodeId);
        command.ExecuteNonQuery();
    }

    /// <summary>Records that the node was seen at the given instant.</summary>
    public void Touch(string nodeId, DateTimeOffset now)
    {
        using var command = Command("""
            UPDATE nodes SET last_seen = @last_seen WHERE node_id = @node
            """);
        command.Parameters.AddWithValue("@last_seen", Timestamps.Format(now));
        command.Parameters.AddWithValue("@node", nodeId);
        command.ExecuteNonQuery();
    }

    /// <summary>Every node the registry holds.</summary>
    public IReadOnlyList<Node> All()
    {
        using var command = Command("""
            SELECT * FROM nodes ORDER BY node_id
            """);
        var nodes = new List<Node>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) nodes.Add(ToNode(reader));
        return nodes;
    }

    /// <summary>Creates a command on the connection of the tower.</summary>
    private SqliteCommand Command(string sql)
    {
        var command = _database.Connection().CreateCommand();
        command.CommandText = sql;
        return command;
    }

    /// <summary>Reads a node from a row of the nodes table.</summary>
    private static Node ToNode(SqliteDataReader reader)
    {
        var scope = SqliteLedgerRepository.DecodeList(reader.GetString(reader.GetOrdinal("scope_domain_ids")));
        var lastSeen = reader.IsDBNull(reader.GetOrdinal("last_seen"))
            ? (DateTimeOffset?)null
            : Timestamps.Parse(reader.GetString(reader.GetOrdinal("last_seen")));
        return new Node(
            reader.GetString(reader.GetOrdinal("node_id")),
            reader.GetString(reader.GetOrdinal("actor_id")),
            reader.GetString(reader.GetOrdinal("machine")),
            scope,
            reader.GetString(reader.GetOrdinal("state")),
            lastSeen);
    }
}
