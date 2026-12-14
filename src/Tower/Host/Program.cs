using System.Text.Json;
using System.Text.Json.Nodes;
using MeOwVERsE.Tower.Bootstrap;
using MeOwVERsE.Tower.Presentation;

namespace MeOwVERsE.Tower.Host;

/// <summary>
/// The web entry point of the tower.
/// The host builds the object graph of the tower and lets the controller answer the requests. It
/// holds no rule of the tower.
/// The path of the SQLite database file and the seeding of the tower are configurable through the
/// environment, so that the auditor can repeat a run verbatim:
///   TOWER_DATABASE_PATH  the path of the SQLite database file.
///   TOWER_SEED           1 turns the seeding of the tower on. It is off by default.
///   TOWER_PORT           the port the host listens on. It is 8899 by default.
/// </summary>
internal static class Program
{
    private const int DefaultPort = 8899;

    private static async Task Main(string[] args)
    {
        var port = ReadPort(args);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");

        var bootstrap = new TowerBootstrap();
        var controller = bootstrap.Kernel();

        // The seeding of the tower happens once, before the first request is served. It provisions
        // the nodes and the actor tokens the conformance harness uses. It is off unless it is
        // asked for, so that a production host never seeds itself.
        bootstrap.SeedIfAsked();

        var app = builder.Build();
        app.Run(async context =>
        {
            var response = controller.Handle(
                context.Request.Method,
                context.Request.Path.Value ?? "/",
                context.Request.Query.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value.ToString(),
                    StringComparer.Ordinal),
                Bearer(context),
                await ReadBody(context).ConfigureAwait(false));

            context.Response.StatusCode = response.Status;
            context.Response.ContentType = "application/json; charset=utf-8";
            foreach (var header in response.Headers)
            {
                context.Response.Headers[header.Key] = header.Value;
            }
            await context.Response.WriteAsync(Serialize(response.Body)).ConfigureAwait(false);
        });

        await app.RunAsync().ConfigureAwait(false);
        bootstrap.Dispose();
    }

    /// <summary>
    /// The value of the authorization header without the scheme, or null when it is absent.
    /// </summary>
    private static string? Bearer(HttpContext context)
    {
        if (!context.Request.Headers.TryGetValue("Authorization", out var values)) return null;
        var value = values.ToString();
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (!trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        return trimmed["Bearer ".Length..].Trim();
    }

    /// <summary>Reads the raw body of the request.</summary>
    private static async Task<string> ReadBody(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body, System.Text.Encoding.UTF8);
        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the body of the response. The tower writes the unescaped Unicode and the unescaped
    /// slashes, so that a client of the tower and a client of the PHP tower read the same text.
    /// </summary>
    private static string Serialize(object body)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = false,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        return JsonSerializer.Serialize(body, options);
    }

    /// <summary>
    /// The port the host listens on. The environment variable TOWER_PORT decides it and the
    /// command line argument --port overrides it.
    /// </summary>
    private static int ReadPort(string[] args)
    {
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] == "--port" && index + 1 < args.Length
                && int.TryParse(args[index + 1], out var parsed) && parsed is > 0 and < 65536)
                return parsed;
        }
        var configured = Environment.GetEnvironmentVariable("TOWER_PORT");
        if (!string.IsNullOrWhiteSpace(configured)
            && int.TryParse(configured.Trim(), out var value) && value is > 0 and < 65536)
            return value;
        return DefaultPort;
    }
}
