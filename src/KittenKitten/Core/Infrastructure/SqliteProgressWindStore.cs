using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed class SqliteProgressWindStore(SqliteTicketingDatabase database) : IProgressWindStore
{
    public string Get() => database.Run(() =>
    {
        using var command = database.Command("SELECT value FROM meta WHERE key='progress_wind'");
        return command.ExecuteScalar() as string ?? "calm";
    });

    public void Set(string wind) => database.Run(() =>
    {
        database.Execute("INSERT INTO meta(key,value) VALUES('progress_wind',$wind) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
            ("$wind", wind));
        return true;
    });
}
