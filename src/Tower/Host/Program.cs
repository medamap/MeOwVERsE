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
        var kernel = bootstrap.Build();

        // The seeding of the tower happens once, before the first request is served. It provisions
        // the nodes and the actor tokens the conformance harness uses, and the local accounts of
        // the front. It is off unless it is asked for, so that a production host never seeds
        // itself.
        bootstrap.SeedIfAsked();

        // The nodes and the actor tokens alone may be seeded, without the accounts of the front.
        // The helper is the mirror of tools/seed_boss_actor.php of the PHP tower: a test that
        // walks the machine plane needs the actor tokens, and it needs no account of the front.
        if (SeedsActorsOnly(args))
        {
            bootstrap.SeedActors();
            Console.WriteLine("the actor tokens of the plan are registered");
            bootstrap.Dispose();
            return;
        }

        var app = builder.Build();
        app.Run(async context =>
        {
            var response = kernel.Handle(
                context.Request.Method,
                context.Request.Path.Value ?? "/",
                context.Request.Query.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value.ToString(),
                    StringComparer.Ordinal),
                Bearer(context),
                await ReadBody(context).ConfigureAwait(false));

            context.Response.StatusCode = response.Status;
            // The content type of the answer is the one the controller that answered decided. The
            // front may answer with a document of HTML, and the API always answers with JSON.
            var contentType = response.Headers.TryGetValue("Content-Type", out var declared)
                ? declared
                : "application/json; charset=utf-8";
            context.Response.ContentType = contentType;
            foreach (var header in response.Headers)
            {
                if (string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)) continue;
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
    /// The front may answer with a document of HTML: the document travels under the member html,
    /// and the host writes it as it is instead of wrapping it into a JSON envelope.
    /// </summary>
    private static string Serialize(object body)
    {
        if (body is Dictionary<string, object?> members
            && members.Count == 1
            && members.TryGetValue("html", out var html)
            && html is string document)
        {
            return document;
        }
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

    /// <summary>
    /// Whether the run seeds the nodes and the actor tokens alone.
    /// The argument --seed-actors asks for it: the accounts of the front are not seeded, so that
    /// a test that walks the machine plane holds no account of the front.
    /// </summary>
    private static bool SeedsActorsOnly(string[] args)
    {
        foreach (var argument in args)
        {
            if (string.Equals(argument, "--seed-actors", StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
