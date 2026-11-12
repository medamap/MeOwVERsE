using MeOwVERsE.Common.Domain;
using MeOwVERsE.Common.Application;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MeOwVERsE.Host;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(args);
        var db = builder.Configuration["db"] ?? Environment.GetEnvironmentVariable("MEOWVERSE_DB")
            ?? throw new ArgumentException("--db or MEOWVERSE_DB is required.");
        var workspace = Path.GetFullPath(builder.Configuration["workspace"] ?? Environment.CurrentDirectory);
        var mewMew = Path.GetFullPath(builder.Configuration["mew-mew"] ?? ".mewmew", workspace);
        var connection = new SqliteConnectionStringBuilder { DataSource = db }.ToString();
        builder.Services.AddTicketingSqlite(connection).AddContextFiles(connection, workspace, mewMew);
        builder.Services.AddSingleton<CentralHub>();
        var host = builder.Build();
        await using var lifetime = (IAsyncDisposable)host;
        // Resolve the project store before the read-only snapshot node starts.
        _ = host.Services.GetRequiredService<TicketingService>();
        await host.StartAsync();
        try
        {
            var hub = host.Services.GetRequiredService<CentralHub>();
            foreach (var node in host.Services.GetServices<IServiceNode>()) hub.Register(node);
            await hub.InitializeAsync();
            await host.WaitForShutdownAsync();
        }
        finally { await host.StopAsync(); }
    }
}
