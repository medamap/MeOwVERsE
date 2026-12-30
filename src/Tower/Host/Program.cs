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
                await ReadBody(context).ConfigureAwait(false),
                Cookies(context),
                Secure(context),
                context.Request.ContentType ?? string.Empty);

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
            // A response may set more than one cookie, and the header is written once per value.
            foreach (var cookie in response.Cookies)
            {
                context.Response.Headers.Append("Set-Cookie", cookie);
            }
            // The static assets of the front carry their bytes under the member binary, and the
            // host writes them as they are.
            if (response.Body is Dictionary<string, object?> members
                && members.Count == 1
                && members.TryGetValue("binary", out var binary)
                && binary is byte[] bytes)
            {
                await context.Response.Body.WriteAsync(bytes).ConfigureAwait(false);
                return;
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

    /// <summary>
    /// The cookies of the request, by name.
    ///
    /// The cookie of the session of the front travels in the header of the request, and the
    /// browser of a human presents it there (TOWER-8-HEADER).
    /// </summary>
    private static IReadOnlyDictionary<string, string> Cookies(HttpContext context)
    {
        var cookies = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var cookie in context.Request.Cookies)
        {
            cookies[cookie.Key] = cookie.Value;
        }
        return cookies;
    }

    /// <summary>
    /// Whether the request came in over HTTPS.
    ///
    /// The cookie of the session is marked Secure only when the request itself was secure, so
    /// that the tower works behind a plain HTTP proxy in a local run and does not hand the token
    /// of a session over an encrypted connection that the request did not use.
    /// </summary>
    private static bool Secure(HttpContext context)
    {
        var forwarded = context.Request.Headers["x-forwarded-proto"].ToString();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            var first = forwarded.Split(',')[0].Trim();
            if (string.Equals(first, "https", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return string.Equals(context.Request.Headers["https"].ToString(), "on",
            StringComparison.OrdinalIgnoreCase);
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
