using System.Text.Json;
using System.Text.Json.Serialization;
using ConsoleAppFramework;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.KittenKitten.Verification.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using static MeOwVERsE.KittenKitten.Registry.Application.TicketCommandService;

namespace MeOwVERsE.Cli;

public static class Program
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) }
    };

    private static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    // ConsoleAppFramework owns process-wide logging/exit state. Serialize direct entry invocations.
    private static readonly object Gate = new();
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        lock (Gate) return RunCore(args, output, error);
    }

    private static int RunCore(string[] args, TextWriter output, TextWriter error)
    {
        var json = args.Contains("--json");
        var oldExitCode = Environment.ExitCode;
        var oldLog = ConsoleApp.Log;
        var oldError = ConsoleApp.LogError;
        try
        {
            Environment.ExitCode = 0;
            var remaining = new List<string>();
            string? db = Environment.GetEnvironmentVariable("MEOWVERSE_DB"), actorName = null;
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == "--json") continue;
                if (args[i] is "--db" or "--actor")
                {
                    var option = args[i];
                    if (++i == args.Length || args[i].StartsWith("--")) throw new ArgumentException($"{option} requires a value.");
                    if (option == "--db") db = args[i]; else actorName = args[i];
                }
                else remaining.Add(args[i]);
            }
            if (remaining.FirstOrDefault() == "kk") remaining.RemoveAt(0);
            string[] commandNames = ["register", "register-batch", "list", "show", "ready", "hold", "unhold", "cancel", "force-grant", "force", "version", "--help", "-h"];
            if (remaining.Count > 0 && !commandNames.Contains(remaining[0]))
                throw new ArgumentException($"Unknown command: {remaining[0]}");
            void Emit(object value) => output.WriteLine(JsonSerializer.Serialize(value, json ? Json : new(Json) { WriteIndented = true }));
            var helpMessages = new List<string>();
            ConsoleApp.Log = message => helpMessages.Add(message);
            string? failure = null;
            ConsoleApp.LogError = message => failure = message;
            if (remaining.SequenceEqual(new[] { "version" }))
            {
                Emit(new { version = "0.1.0" });
                return 0;
            }
            // Help is available before project/actor setup.
            var help = remaining.Count == 0 || remaining.Any(a => a is "--help" or "-h");
            if (!help)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(db, "--db or MEOWVERSE_DB");
                ArgumentException.ThrowIfNullOrWhiteSpace(actorName, "--actor");
            }
            var connection = new SqliteConnectionStringBuilder { DataSource = help ? ":memory:" : db! }.ToString();
            var services = new ServiceCollection();
            services.AddTicketingSqlite(connection).AddRegistrySqlite(connection)
                .AddVerificationSqlite(connection).AddJudgmentSqlite(connection);
            services.AddSingleton<ISessionRepository, SqliteSessionRepository>();
            services.AddSingleton<TicketCommandService>();
            using var provider = services.BuildServiceProvider();
            var commands = provider.GetRequiredService<TicketCommandService>();
            var actor = help ? default : commands.RequireActor(actorName!);
            var ticketing = provider.GetRequiredService<TicketingService>();
            var repository = provider.GetRequiredService<ITicketRepository>();
            Ticket Required(string id) => repository.Get(new(id)) ?? throw new ArgumentException("Ticket not found.");
            void EmitTicket(Ticket ticket)
            {
                if (json) Emit(TicketView(ticket));
                else output.WriteLine($"{ticket.Id}  {ticket.Status.ToWireName()}  {ticket.Title}");
            }
            var app = ConsoleApp.Create();
            app.Add("register", (string title, string kind = "implement", string? instruction = null,
                string? assignee = null, string? milestone = null, string[]? blocks = null,
                string[]? requiresInfo = null, string[]? relates = null) =>
            {
                var request = new TicketRegistration("ticket", title, Parse<TicketKind>(kind),
                    assignee is null ? null : new ActorId(assignee), instruction, milestone);
                var relations = new List<TicketRelationRequest>();
                void Add(string[]? targets, RelationKind relation) => relations.AddRange(
                    (targets ?? []).Select(target => new TicketRelationRequest("ticket", target, relation)));
                Add(blocks, RelationKind.Blocks); Add(requiresInfo, RelationKind.RequiresInfo); Add(relates, RelationKind.Relates);
                EmitTicket(commands.Register([request], relations, actor)[0]);
            });
            app.Add("register-batch", ([Argument] string file) =>
            {
                var batch = JsonSerializer.Deserialize<Batch>(File.ReadAllText(file), Json)
                    ?? throw new ArgumentException("Batch must be an object.");
                if (batch.Tickets is null || batch.Tickets.Length == 0 || batch.Tickets.Any(t => t is null))
                    throw new ArgumentException("Batch requires nonempty tickets.");
                if (batch.Relations?.Any(r => r is null) == true) throw new ArgumentException("Null relations are forbidden.");
                var requests = batch.Tickets.Select(t => new TicketRegistration(t.Key, t.Title, Parse<TicketKind>(t.Kind),
                    t.Assignee is null ? null : new ActorId(t.Assignee), t.InstructionRef, t.Milestone)).ToArray();
                var relations = (batch.Relations ?? []).Select(r => new TicketRelationRequest(r.From, r.To, Parse<RelationKind>(r.Kind))).ToArray();
                var tickets = commands.Register(requests, relations, actor);
                if (json) Emit(tickets.Select(TicketView)); else foreach (var ticket in tickets) EmitTicket(ticket);
            });
            app.Add("list", (string? status = null, string? assignee = null, string? milestone = null) =>
            {
                var state = status is null ? (TicketStatus?)null : Parse<TicketStatus>(status);
                var tickets = repository.GetAll().Where(t => (state is null || t.Status == state) &&
                    (assignee is null || t.Assignee?.Value == assignee) && (milestone is null || t.Milestone == milestone)).ToArray();
                if (json) Emit(tickets.Select(TicketView)); else foreach (var ticket in tickets) EmitTicket(ticket);
            });
            app.Add("show", ([Argument] string id) =>
            {
                var ticket = Required(id);
                Emit(new
                {
                    ticket = TicketView(ticket),
                    relations = repository.GetAll().SelectMany(t => t.Relations).Where(r => r.From == ticket.Id || r.To == ticket.Id),
                    sessions = provider.GetRequiredService<ISessionRepository>().GetByTicket(ticket.Id),
                    reports = provider.GetRequiredService<IReportRepository>().GetByTicket(ticket.Id).Select(r => new
                    { report = r, verifications = provider.GetRequiredService<IReportRepository>().GetResults(r.ReportId) }),
                    verdicts = provider.GetRequiredService<IVerdictLedger>().GetByTicket(ticket.Id),
                    events = provider.GetRequiredService<ITicketEventStore>().GetAll().Where(e => e.TicketId == ticket.Id),
                    force_operations = provider.GetRequiredService<IForceOperationStore>().GetAll().Where(o => o.TicketId == ticket.Id)
                });
            });
            app.Add("ready", ([Argument] string id) =>
            {
                EmitTicket(Value(ticketing.Ready(new(id), actor)));
            });
            app.Add("hold", ([Argument] string id, string reason) => EmitTicket(Value(ticketing.Transition(new(id), TicketStatus.OnHold, actor, reason))));
            app.Add("unhold", ([Argument] string id) => EmitTicket(Value(ticketing.Unhold(new(id), actor, "Unhold"))));
            app.Add("cancel", ([Argument] string id, string reason) => EmitTicket(commands.Cancel(new(id), actor, reason)));
            app.Add("force-grant", (string reason) => Emit(commands.Grant(actor, reason)));
            app.Add("force", ([Argument] string id, string to, string reason, string auth) =>
                EmitTicket(Value(ticketing.ForceWithAuthorization(new(id), Parse<TicketStatus>(to), actor, auth, reason))));
            app.Run(remaining.ToArray());
            if (failure is not null) throw new ArgumentException(failure);
            if (helpMessages.Count > 0)
            {
                var text = string.Join(Environment.NewLine, helpMessages) + Environment.NewLine +
                    "Global options: --db <path> (or MEOWVERSE_DB), --actor <actor-id>, --json";
                if (json) Emit(new { help = text }); else output.WriteLine(text);
            }
            return Environment.ExitCode;
        }
        catch (Exception ex)
        {
            if (json) output.WriteLine(JsonSerializer.Serialize(new { error = ex.Message }, Json));
            else error.WriteLine(ex.Message);
            return 1;
        }
        finally
        {
            ConsoleApp.Log = oldLog;
            ConsoleApp.LogError = oldError;
            Environment.ExitCode = oldExitCode;
        }
    }

    private static T Parse<T>(string name) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
            if (string.Equals(JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()), name, StringComparison.OrdinalIgnoreCase)) return value;
        throw new ArgumentException($"Unknown {typeof(T).Name}: {name}");
    }

    private static object TicketView(Ticket t) => new
    {
        id = t.Id.Value, t.Title, t.Kind, t.Status, t.PreviousStatus, assignee = t.Assignee?.Value,
        t.InstructionRef, t.Milestone, t.BaselineJson, t.CreatedAt, t.UpdatedAt
    };

    public sealed record Batch(BatchTicket[] Tickets, BatchRelation[]? Relations = null);
    public sealed record BatchTicket(string Key, string Title, string Kind = "implement", string? Assignee = null,
        string? InstructionRef = null, string? Milestone = null);
    public sealed record BatchRelation(string From, string To, string Kind);
}
