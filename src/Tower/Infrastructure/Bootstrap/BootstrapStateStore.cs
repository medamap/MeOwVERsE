using Microsoft.Data.Sqlite;
using MeOwVERsE.Tower.Domain.Bootstrap;
using MeOwVERsE.Tower.Infrastructure.Persistence;

namespace MeOwVERsE.Tower.Infrastructure.Bootstrap;

/// <summary>
/// The store of the state of the bootstrap (TOWER-M2 design 2.5).
///
/// The store holds one row in the table <c>tower_bootstrap_state</c>. The row says that an
/// administrator was registered once. The row is not deleted when the administrator is deleted:
/// the bootstrap credential never comes back (design 2.2 and 2.5).
/// </summary>
public sealed class BootstrapStateStore : IBootstrapStateStore
{
    /// <summary>The identifier of the one row the table holds.</summary>
    private const int RowId = 1;

    private readonly TowerDatabase _database;

    /// <summary>
    /// Creates the store.
    /// </summary>
    /// <param name="database">The database of the tower.</param>
    public BootstrapStateStore(TowerDatabase database)
    {
        _database = database;
    }

    /// <summary>
    /// The state of the bootstrap of the tower.
    ///
    /// A tower that never registered an administrator holds no row yet, and its state is the
    /// empty one.
    /// </summary>
    public BootstrapState State()
    {
        using var command = Command("""
            SELECT administrator_registered_at, bootstrap_used_at
               FROM tower_bootstrap_state
              WHERE id = @id
            """);
        command.Parameters.AddWithValue("@id", RowId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return new BootstrapState();

        var registeredAt = reader.IsDBNull(reader.GetOrdinal("administrator_registered_at"))
            ? null
            : reader.GetString(reader.GetOrdinal("administrator_registered_at"));
        var usedAt = reader.IsDBNull(reader.GetOrdinal("bootstrap_used_at"))
            ? null
            : reader.GetString(reader.GetOrdinal("bootstrap_used_at"));
        return new BootstrapState(registeredAt, usedAt);
    }

    /// <summary>
    /// Writes the instants of the registration of the first administrator.
    ///
    /// The row is written once. A second call does not move the instants, because the first
    /// registration is the one that matters (design 2.5).
    /// </summary>
    /// <param name="registeredAt">The instant of the registration.</param>
    public void RecordRegistration(string registeredAt)
    {
        using var command = Command("""
            INSERT INTO tower_bootstrap_state
                (id, administrator_registered_at, bootstrap_used_at)
            VALUES (@id, @registered_at, @used_at)
            ON CONFLICT (id) DO UPDATE SET
                administrator_registered_at = COALESCE(
                    tower_bootstrap_state.administrator_registered_at, excluded.administrator_registered_at),
                bootstrap_used_at = COALESCE(
                    tower_bootstrap_state.bootstrap_used_at, excluded.bootstrap_used_at)
            """);
        command.Parameters.AddWithValue("@id", RowId);
        command.Parameters.AddWithValue("@registered_at", registeredAt);
        command.Parameters.AddWithValue("@used_at", registeredAt);
        command.ExecuteNonQuery();
    }

    /// <summary>Creates a command on the connection of the tower.</summary>
    private SqliteCommand Command(string sql)
    {
        var command = _database.Connection().CreateCommand();
        command.CommandText = sql;
        return command;
    }
}
