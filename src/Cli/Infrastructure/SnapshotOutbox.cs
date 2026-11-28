using MeOwVERsE.KittenKitten.Core.Domain;
using Microsoft.Data.Sqlite;

namespace MeOwVERsE.Cli.Infrastructure;

/// <summary>CLI-only snapshot publication; the project meta setting needs no migration.</summary>
internal sealed class SnapshotOutbox(string connectionString, string workspace, string mewMew, ProjectInitialization? project = null)
{
    private SqliteConnection Open(SqliteOpenMode mode = SqliteOpenMode.ReadOnly)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString)
            { Mode = mode, Pooling = false }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private static string? ReadPath(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM meta WHERE key='snapshot_outbox'";
        return command.ExecuteScalar() as string;
    }

    private static long Watermark(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(rowid),0) FROM events";
        return (long)command.ExecuteScalar()!;
    }

    public string? PathSetting()
    {
        using var connection = Open();
        return ReadPath(connection) is { } path ? Path.GetFullPath(path, workspace) : null;
    }

    // The caller performs the same registered-actor startup as wind/language and
    // requires RegistryService.RequireBoss before changing this setting.
    public void Set(string value)
    {
        var path = value == "off" ? null : Path.GetFullPath(value, workspace);
        using var connection = Open(SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = path is null ? "DELETE FROM meta WHERE key='snapshot_outbox'" :
            "INSERT INTO meta(key,value) VALUES('snapshot_outbox',$path) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
        if (path is not null) command.Parameters.AddWithValue("$path", path);
        command.ExecuteNonQuery();
    }

    public long? Capture(bool configuring)
    {
        // Do not create a datastore or migrate during argument binding/help.
        if (!File.Exists(new SqliteConnectionStringBuilder(connectionString).DataSource)) return null;
        using var connection = Open();
        try
        {
            if (ReadPath(connection) is null && !configuring) return null;
            return Watermark(connection);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("no such table:", StringComparison.Ordinal))
        { return configuring ? 0 : null; }
    }

    public void Publish(long before, TextWriter error, bool initialExport = false)
    {
        string? path = null;
        try
        {
            using (var connection = Open())
            {
                path = ReadPath(connection);
                if (path is null || (!initialExport && Watermark(connection) <= before)) return;
            }
            path = Path.GetFullPath(path, workspace);
            new SnapshotExporter(connectionString, workspace, mewMew, project).Export(path);
        }
        catch (Exception ex)
        {
            // A command's successful output and exit status must survive publication failure.
            static string Line(string value) => value.Replace('\r', ' ').Replace('\n', ' ');
            error.WriteLine($"Warning: snapshot outbox '{Line(path ?? "unknown")}' failed: {Line(ex.Message)}");
        }
    }
}
