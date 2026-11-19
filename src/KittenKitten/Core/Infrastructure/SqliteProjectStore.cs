using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

/// <summary>Installed application registry, deliberately registered separately from project DB services.</summary>
public sealed class SqliteProjectStore : IProjectStore
{
    private readonly SqliteTicketingDatabase database;
    public SqliteProjectStore(SqliteTicketingDatabase database)
    {
        this.database = database;
        database.Run(() =>
        {
            database.Execute("""
                CREATE TABLE IF NOT EXISTS projects (
                  project_id TEXT PRIMARY KEY, name TEXT NOT NULL, local_path TEXT NOT NULL UNIQUE,
                  remote_url TEXT NOT NULL, host_kind TEXT NOT NULL CHECK(host_kind IN ('github','gitlab')),
                  branch_strategy_json TEXT NOT NULL, datastore_path TEXT NOT NULL UNIQUE, created_at TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS project_initializations (
                  project_id TEXT PRIMARY KEY, local_path TEXT NOT NULL UNIQUE, run_json TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS project_selection (singleton INTEGER PRIMARY KEY CHECK(singleton=1),
                  project_id TEXT NOT NULL REFERENCES projects(project_id));
                """);
            return true;
        });
    }
    public IReadOnlyList<ProjectEntry> List() => database.Run(() =>
    {
        using var command = database.Command("SELECT project_id,name,local_path,remote_url,host_kind,branch_strategy_json,datastore_path,created_at FROM projects ORDER BY rowid");
        using var reader = command.ExecuteReader();
        List<ProjectEntry> result = [];
        while (reader.Read()) result.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), JsonSerializer.Deserialize<BranchStrategy>(reader.GetString(5))!, reader.GetString(6), Time(reader.GetString(7))));
        return result;
    });
    public string? SelectedId => database.Run(() =>
    {
        using var command = database.Command("SELECT project_id FROM project_selection");
        return (string?)command.ExecuteScalar();
    });
    public void Select(string id) => database.Run(() =>
    {
        database.Execute("INSERT INTO project_selection VALUES(1,$id) ON CONFLICT(singleton) DO UPDATE SET project_id=excluded.project_id", ("$id", id));
        return true;
    });
    public ProjectInitialization? Get(string id) => database.Run(() =>
    {
        using var command = database.Command("SELECT run_json FROM project_initializations WHERE project_id=$id", ("$id", id));
        return command.ExecuteScalar() is string json ? JsonSerializer.Deserialize<ProjectInitialization>(json) : null;
    });
    public void Save(ProjectInitialization run) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO project_initializations VALUES($id,$path,$json)
            ON CONFLICT(project_id) DO UPDATE SET run_json=excluded.run_json
            """, ("$id", run.Id), ("$path", run.Plan.LocalPath), ("$json", JsonSerializer.Serialize(run)));
        return true;
    });
    public void Register(ProjectEntry p) => database.Run(() =>
    {
        database.Execute("INSERT INTO projects VALUES($id,$name,$path,$remote,$host,$strategy,$db,$at)",
            ("$id", p.ProjectId), ("$name", p.Name), ("$path", p.LocalPath), ("$remote", p.RemoteUrl), ("$host", p.HostKind),
            ("$strategy", JsonSerializer.Serialize(p.BranchStrategy)), ("$db", p.DatastorePath), ("$at", Utc(p.CreatedAt)));
        return true;
    });
    // Called only after the service records abandonment in the same transaction.
    // Wizard history lives independently in events and must never be deleted here.
    public void RemoveInitialization(string id) => database.Run(() =>
    {
        database.Execute("DELETE FROM project_selection WHERE project_id=$id", ("$id", id));
        database.Execute("DELETE FROM projects WHERE project_id=$id", ("$id", id));
        database.Execute("DELETE FROM project_initializations WHERE project_id=$id", ("$id", id));
        return true;
    });
}
