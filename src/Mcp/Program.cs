using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.Mcp.Presentation;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MeOwVERsE.Mcp;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < args.Length; i++)
            {
                var key = args[i];
                if (key is not ("--db" or "--actor" or "--workspace" or "--mew-mew") ||
                    ++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException("Usage: MeOwVERsE.Mcp --actor ID [--db PATH] [--workspace PATH] [--mew-mew PATH]");
                options.Add(key, args[i]);
            }
            string? Option(string name, string environment) => options.GetValueOrDefault(name) ?? Environment.GetEnvironmentVariable(environment);
            var actorName = options.GetValueOrDefault("--actor");
            ArgumentException.ThrowIfNullOrWhiteSpace(actorName, "--actor");
            var actor = new ActorId(actorName);
            string? discovered = null;
            for (var directory = new DirectoryInfo(Environment.CurrentDirectory); directory is not null; directory = directory.Parent)
                if (Directory.Exists(Path.Combine(directory.FullName, ".mewmew"))) { discovered = directory.FullName; break; }
            var db = Option("--db", "MEOWVERSE_DB") ?? (discovered is null ? null : Path.Combine(discovered, ".mewmew", "project.db"));
            ArgumentException.ThrowIfNullOrWhiteSpace(db, "--db or MEOWVERSE_DB");
            var workspace = Path.GetFullPath(Option("--workspace", "MEOWVERSE_WORKSPACE") ?? discovered ?? Environment.CurrentDirectory);
            var mewMew = Path.GetFullPath(Option("--mew-mew", "MEOWVERSE_MEW_MEW") ?? (discovered is null ? ".mewmew" : "MewMew"), workspace);
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], DisableDefaults = true });
            builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
            builder.Services.AddConsultSqlite(new SqliteConnectionStringBuilder { DataSource = db }.ToString(), workspace, mewMew);
            builder.Services.AddSingleton(new ConnectionActor(actor));
            builder.Services.AddSingleton<ConsultTools>();
            builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<ConsultTools>()
                .WithRequestFilters(filters => filters.AddCallToolFilter(next =>
                    (context, cancellationToken) => ToolErrorFilter.Invoke(context, next, cancellationToken)));
            using var host = builder.Build();
            // Same explicit registered identity as the CLI; service authorization is rechecked on every call.
            if (host.Services.GetRequiredService<RegistryService>().GetActor(actor) is null or { ActorKind: MeOwVERsE.KittenKitten.Registry.Domain.ActorKind.System })
                throw new ArgumentException($"Actor '{actorName}' is not registered.");
            await host.RunAsync();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ErrorMapper.FromException(ex).Message);
            return 1;
        }
    }
}
