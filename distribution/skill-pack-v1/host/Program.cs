using System.Text.Json;
using MeOwVERsE.Common.Domain;
using System.Text.Json.Serialization;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.SkillPack;

// Distribution adapter only: authorization, persistence and state rules stay in existing services.
public static class Program
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, false) }
    };
    public static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Supply one request JSON file; see distribution/skill-pack-v1/README.md.");
            var request = JsonSerializer.Deserialize<Request>(File.ReadAllText(args[0]), Json)
                ?? throw new ArgumentException("Request must be an object.");
            Console.WriteLine(JsonSerializer.Serialize(await Execute(request), Json));
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { error = ex.Message }, Json));
            return 1;
        }
    }

    public static async Task<object> Execute(Request r)
    {
        if (!Path.IsPathFullyQualified(r.Db) || !Path.IsPathFullyQualified(r.Workspace) || !Path.IsPathFullyQualified(r.MewMew))
            throw new ArgumentException("db, workspace and mew_mew must be absolute paths.");
        var services = new ServiceCollection();
        services.AddConsultSqlite(new SqliteConnectionStringBuilder { DataSource = r.Db }.ToString(), r.Workspace, r.MewMew);
        await using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<RegistryService>();
        // Local installation setup, deliberately outside the four-operation top-level port.
        // Only usable by the human installer on an empty Actor registry.
        if (r.Operation == "bootstrap")
        {
            using var transaction = provider.GetRequiredService<ITicketingTransaction>().Begin();
            // A fresh DB contains the two excluded CLI actors and the automatic archive actor.
            if (registry.ListActors().Any(a => !(a.ActorId == SystemActors.ZipDeKure &&
                a.ActorKind == ActorKind.System && a.State == ActorState.Active && !a.IsBoss) &&
                (a.ActorId.Value is not ("gemini" or "claude-code") || a.State != ActorState.Excluded || a.IsBoss)))
                throw new InvalidOperationException("Bootstrap requires an unconfigured Actor registry (only built-in actors allowed).");
            if (r.Actor != "boss") throw new ArgumentException("Bootstrap actor must be boss.");
            // One installation transaction owns all three registrations. Registry's normal
            // DI instance starts its own transaction, so use its supported external-tx form.
            var installer = new RegistryService(provider.GetRequiredService<IActorRepository>(),
                provider.GetRequiredService<IClock>());
            installer.RegisterActor(new(new("boss"), "Human installer", ActorKind.Human, DateTimeOffset.UtcNow,
                state: ActorState.Active, isBoss: true));
            installer.RegisterActor(new(new("auditor"), "Manual auditor", ActorKind.Manual, DateTimeOffset.UtcNow,
                state: ActorState.Active, skillTags: [ConsultService.TopLevelTag]));
            installer.RegisterActor(new(new("operator"), "Manual operator", ActorKind.Manual, DateTimeOffset.UtcNow,
                state: ActorState.Active));
            transaction.Commit();
            return new { actors = registry.ListActors() };
        }
        var consult = provider.GetRequiredService<ConsultService>();
        var proposals = provider.GetRequiredService<InstructionProposalService>();
        var actor = new ActorId(r.Actor);
        TicketId Ticket() => new(Required(r.Ticket, "ticket"));
        Guid Proposal() => r.Proposal ?? throw new ArgumentException("proposal is required.");
        return r.Operation switch
        {
            "pull_context" => await consult.PullContextAsync(actor, r.Ticket is null ? null : Ticket()),
            "propose_instruction" => consult.ProposeInstruction(actor, Ticket(), Required(r.Body, "body")),
            "submit_verdict" => consult.SubmitTopVerdict(actor, Ticket(), r.Decision ?? throw new ArgumentException("decision is required."),
                Required(r.Body, "body"), Required(r.Model, "model"), Required(r.Session, "session"), r.ReasonCode, r.ReasonLocation, r.Reverses),
            "append_note" => consult.AppendNote(actor, Required(r.Body, "body"), r.Importance, r.Ticket is null ? null : Ticket()),
            // Operator/boss support, not additional top-level operations.
            "list_proposals" => consult.ListProposals(actor, r.Ticket is null ? null : Ticket()),
            "resolve_proposal" => proposals.Resolve(actor, Proposal(), r.Approve ?? throw new ArgumentException("approve is required.")),
            "generate_prompt" => await proposals.GeneratePromptAsync(actor, Proposal()),
            _ => throw new ArgumentException("Unknown operation.")
        };
    }
    private static string Required(string? value, string name) => !string.IsNullOrWhiteSpace(value)
        ? value : throw new ArgumentException($"{name} is required.");

    public sealed record Request(string Operation, string Db, string Workspace, string MewMew, string Actor,
        string? Ticket = null, string? Body = null, MemoryImportance Importance = MemoryImportance.Normal,
        VerdictDecision? Decision = null, string? Model = null, string? Session = null,
        string? ReasonCode = null, string? ReasonLocation = null, Guid? Reverses = null,
        Guid? Proposal = null, bool? Approve = null);
}
