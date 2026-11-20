using System.Net;
using Microsoft.AspNetCore.DataProtection;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Common.Application;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Board.Application;
using MeOwVERsE.Nyajesty.Board.Presentation;
using Microsoft.Data.Sqlite;

namespace MeOwVERsE.Host;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        // Runtime settings are fixed at startup; no workspace-wide file watchers are needed.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [.. args, "--hostBuilder:reloadConfigOnChange=false"],
            ContentRootPath = AppContext.BaseDirectory
        });
        var db = builder.Configuration["db"] ?? Environment.GetEnvironmentVariable("MEOWVERSE_DB")
            ?? throw new ArgumentException("--db or MEOWVERSE_DB is required.");
        var workspace = Path.GetFullPath(builder.Configuration["workspace"] ?? Environment.CurrentDirectory);
        var mewMew = Path.GetFullPath(builder.Configuration["mew-mew"] ?? ".mewmew", workspace);
        var connection = new SqliteConnectionStringBuilder { DataSource = db }.ToString();
        var port = int.Parse(builder.Configuration["port"] ?? "5044", System.Globalization.CultureInfo.InvariantCulture);
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        // Listen endpoints override URL configuration, including --urls and ASPNETCORE_URLS.
        builder.WebHost.ConfigureKestrel(options =>
        {
            // Configuration endpoints are additive to code listeners unless their loader is replaced.
            options.Configure(new ConfigurationBuilder().Build());
            options.ListenLocalhost(port);
        });
        var debugOptions = builder.Configuration.GetSection("BoundaryDebug").Get<MeOwVERsE.Global.Application.BoundaryDebugOptions>() ?? new();
        var bufferOptions = builder.Configuration.GetSection("GatewayBuffer").Get<GatewayBufferOptions>() ?? new();
        if (debugOptions.MaxRecords < 1 || debugOptions.Retention <= TimeSpan.Zero ||
            bufferOptions.Capacity < 1 || bufferOptions.Retention <= TimeSpan.Zero)
            throw new ArgumentException("BoundaryDebug and GatewayBuffer limits must be positive.");
        builder.Services.AddSingleton(debugOptions);
        builder.Services.AddSingleton(bufferOptions);
        builder.Services.AddNyajestyBoard(connection, workspace, mewMew).AddNyajestyPanels(connection, workspace, mewMew,
            builder.Configuration.GetSection("Style3Top").Get<Style3TopOptions>());
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton<CentralHub>();
        await using var app = builder.Build();
        // Reject DNS rebinding and non-loopback peers in addition to the loopback listener.
        app.Use(async (context, next) =>
        {
            var host = context.Request.Host.Host;
            if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) ||
                !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                    (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address))))
            { context.Response.StatusCode = 400; return; }
            await next(context);
        });
        app.MapNyajesty();
        _ = app.Services.GetRequiredService<TicketingService>();
        var hub = app.Services.GetRequiredService<CentralHub>();
        foreach (var node in app.Services.GetServices<IServiceNode>()) hub.Register(node);
        await hub.InitializeAsync();
        await app.RunAsync();
    }
}
