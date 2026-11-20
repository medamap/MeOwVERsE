using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Application;

/// <summary>Project-scoped milestone management and replayable juncture reconciliation.</summary>
public sealed class GuidanceService(IGuidanceStore store, ITicketRepository tickets, ITicketEventStore events,
    ITicketingTransaction transactions, IClock clock, DelegationService? delegations = null, UserLanguageService? languages = null)
{
    public BranchStrategy? Strategy => store.GetStrategy();
    public IReadOnlyList<DevelopmentMilestone> Milestones() => store.Milestones();
    public IReadOnlyList<Ticket> Members(string id) { _ = Required(id); return tickets.GetAll().Where(t => t.Milestone == id).ToArray(); }
    public BranchStrategy DefineStrategy(BranchStrategy strategy, ActorId actor)
    {
        foreach (var value in new[] { strategy.Main, strategy.Develop, strategy.MilestonePattern, strategy.TicketPattern })
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!strategy.MilestonePattern.Contains("<id>", StringComparison.Ordinal) || !strategy.TicketPattern.Contains("<ticket-id>", StringComparison.Ordinal))
            throw new ArgumentException("Patterns require <id> and <ticket-id> placeholders.");
        using var tx = transactions.Begin();
        store.RequireActor(actor, boss: true);
        var first = Strategy is null;
        store.SaveStrategy(strategy);
        Record(actor, first ? TicketEventKind.ProjectStarted : TicketEventKind.BranchStrategyDefined,
            new(Body: JsonSerializer.Serialize(strategy)));
        tx.Commit();
        return strategy;
    }
    public DevelopmentMilestone Create(string id, string name, string repository, ActorId actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        using var tx = transactions.Begin();
        store.RequireActor(actor);
        if (Milestones().Any(m => m.Id == id)) throw new InvalidOperationException("Milestone already exists.");
        var strategy = Strategy ?? throw new InvalidOperationException("Define the branch strategy first.");
        var milestone = new DevelopmentMilestone(id, name, Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository)),
            strategy.MilestonePattern.Replace("<id>", id, StringComparison.Ordinal), "active", clock.UtcNow);
        store.SaveMilestone(milestone);
        Record(actor, TicketEventKind.MilestoneStarted, new(MilestoneId: id));
        tx.Commit(); return milestone;
    }
    public DevelopmentMilestone Close(string id, ActorId actor)
    {
        using var tx = transactions.Begin(); store.RequireActor(actor);
        var milestone = Active(id) with { State = "closed", ClosedAt = clock.UtcNow };
        store.SaveMilestone(milestone); Record(actor, TicketEventKind.MilestoneClosed, new(MilestoneId: id));
        tx.Commit(); delegations?.Reconcile(); return milestone;
    }
    public DevelopmentMilestone UpdateProgressNote(string id, string note, ActorId actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        var trimmedNote = note.Trim();
        if (trimmedNote.Length > 2000) throw new ArgumentException("Progress note must not exceed 2000 characters.", nameof(note));
        using var tx = transactions.Begin(); store.RequireActor(actor);
        var milestone = Active(id) with { ProgressNote = trimmedNote, ProgressNoteAt = clock.UtcNow, ProgressNoteBy = actor.Value };
        store.SaveMilestone(milestone);
        Record(actor, TicketEventKind.MilestoneProgressNoteUpdated, new(MilestoneId: id, Body: trimmedNote));
        tx.Commit(); return milestone;
    }
    public Ticket Assign(string id, TicketId ticketId, ActorId actor)
    {
        using var tx = transactions.Begin(); store.RequireActor(actor); _ = Active(id);
        var ticket = tickets.Get(ticketId) ?? throw new ArgumentException("Ticket not found.");
        ticket.AssignMilestone(id, clock.UtcNow); tickets.Save(ticket);
        Record(actor, TicketEventKind.MilestoneAssigned, new(MilestoneId: id), ticketId);
        tx.Commit(); return ticket;
    }
    private DevelopmentMilestone Required(string id) => Milestones().SingleOrDefault(m => m.Id == id) ?? throw new ArgumentException("Milestone not found.");
    private DevelopmentMilestone Active(string id) => Required(id) is { State: "active" } m ? m : throw new InvalidOperationException("Milestone is closed.");
    public void ValidateBranch(TicketId id, string repository, string branch, string baseBranch)
    {
        var strategy = Strategy ?? throw new InvalidOperationException("Define the project branch strategy before creating ticket branches.");
        var ticket = tickets.Get(id) ?? throw new ArgumentException("Ticket not found.");
        var milestone = Active(ticket.Milestone ?? throw new InvalidOperationException("Assign a development milestone first."));
        if (milestone.Repository != Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository)) || baseBranch != milestone.Branch ||
            branch != strategy.TicketPattern.Replace("<ticket-id>", id.Value, StringComparison.Ordinal))
            throw new InvalidOperationException("Repository or branches do not match the development milestone and project strategy.");
    }
    public PromptTemplate SetTemplate(PromptTemplate template, ActorId actor)
    {
        if (!Enum.IsDefined(template.Kind)) throw new ArgumentException("Unknown juncture kind.");
        foreach (var value in new[] { template.Id, template.Version, template.Body }) ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (template.Id.StartsWith("builtin/", StringComparison.Ordinal)) throw new ArgumentException("The builtin/ template namespace is reserved.");
        using var tx = transactions.Begin(); store.RequireActor(actor, boss: true);
        store.SaveTemplate(template, clock.UtcNow); tx.Commit(); return template;
    }
    private static readonly IReadOnlyDictionary<string, string> Builtins = LoadTemplates();
    private static IReadOnlyDictionary<string, string> LoadTemplates()
    {
        using var stream = typeof(GuidanceService).Assembly.GetManifestResourceStream("MeOwVERsE.KittenKitten.Core.Templates.guidance-v1.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
    public PromptTemplate Template(JunctureKind kind) => store.GetTemplate(kind) ?? new("builtin/" + kind, kind, "1", Builtins[kind.ToString()]);
    // An explicit intent supplies a detectable pre-delivery boundary before external publication.
    public TicketEvent PrepareDelivery(ActorId actor, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        using var tx = transactions.Begin(); store.RequireActor(actor);
        var result = Record(actor, TicketEventKind.DeliveryPrepared, new(Body: reason)); tx.Commit(); return result;
    }
    public IReadOnlyList<Juncture> Detect(bool missingOnly = false)
    {
        return Detect(events.GetAll(), missingOnly);
    }
    public static IReadOnlyList<Juncture> Detect(IReadOnlyList<TicketEvent> history, bool missingOnly = false)
    {
        var projectStart = history.FirstOrDefault(e => e.EventKind is TicketEventKind.Registered or TicketEventKind.ProjectStarted);
        List<Juncture> result = [];
        foreach (var source in history)
        {
            JunctureKind? kind = source.EventKind switch
            {
                TicketEventKind.ProjectStarted or TicketEventKind.Registered when source.EventId == projectStart?.EventId => JunctureKind.ProjectStart,
                TicketEventKind.MilestoneStarted => JunctureKind.MilestoneStart,
                TicketEventKind.MilestoneClosed => JunctureKind.MilestoneEnd,
                TicketEventKind.StatusChanged or TicketEventKind.ForceApplied when source.To == TicketStatus.InProgress => JunctureKind.TicketStart,
                TicketEventKind.StatusChanged or TicketEventKind.ForceApplied when source.To == TicketStatus.Accepted => JunctureKind.TicketComplete,
                TicketEventKind.VcsOperationCompleted when source.Vcs?.Operation == "create" => JunctureKind.BeforeMerge,
                TicketEventKind.VcsOperationStarted when source.Vcs?.Operation == "merge" => JunctureKind.BeforeMerge,
                TicketEventKind.DeliveryPrepared or TicketEventKind.ArchiveBuilt => JunctureKind.BeforeDelivery,
                _ => null
            };
            if (kind is null) continue;
            // PR creation and merge intent refer to the same boundary; retries do not erase evidence.
            var id = kind == JunctureKind.BeforeMerge ? $"merge:{source.Vcs!.LinkId}" : $"{source.EventId}:{kind}";
            if (result.Any(j => j.Id == id)) continue;
            var presented = history.Any(e => e.EventKind == TicketEventKind.WizardPresented && e.Guidance?.JunctureId == id);
            var completed = history.Any(e => e.EventKind == TicketEventKind.WizardCompleted && e.Guidance?.JunctureId == id);
            var passed = kind == JunctureKind.BeforeMerge
                ? history.Any(e => e.EventKind == TicketEventKind.VcsOperationStarted && e.Vcs?.Operation == "merge" && e.Vcs.LinkId == source.Vcs!.LinkId) ||
                  history.Any(e => e.EventKind == TicketEventKind.VcsOperationCompleted && e.Vcs?.LinkId == source.Vcs!.LinkId && e.Vcs.MergedAt is not null)
                : kind != JunctureKind.BeforeDelivery || source.EventKind == TicketEventKind.ArchiveBuilt;
            if (!missingOnly || !presented) result.Add(new(id, kind.Value, source.EventId, source.TicketId, source.Guidance?.MilestoneId, passed, presented, completed));
        }
        return result;
    }
    public TicketEvent Present(string id, ActorId actor)
    {
        store.RequireActor(actor);
        var language = languages?.Refresh();
        using var tx = transactions.Begin(); store.RequireActor(actor);
        var juncture = Detect().SingleOrDefault(j => j.Id == id) ?? throw new ArgumentException("Juncture not found.");
        var template = Template(juncture.Kind);
        var result = Record(actor, TicketEventKind.WizardPresented, new(juncture.MilestoneId, id, juncture.Kind,
            template.Id, template.Version, template.Body + (language?.Line is { } line ? "\n" + line : "")), juncture.TicketId);
        tx.Commit(); return result;
    }
    internal TicketEvent PresentProjectInitialization(string junctureId, string body, ActorId actor)
    {
        store.RequireActor(actor);
        var language = languages?.Refresh();
        using var tx = transactions.Begin(); store.RequireActor(actor);
        var template = Template(JunctureKind.ProjectStart);
        var result = Record(actor, TicketEventKind.WizardPresented,
            new(JunctureId: junctureId, Kind: JunctureKind.ProjectStart, TemplateId: template.Id,
                TemplateVersion: template.Version, Body: template.Body + "\n" + body + (language?.Line is { } line ? "\n" + line : "")));
        tx.Commit(); return result;
    }
    public TicketEvent Complete(Guid presentationId, ActorId boss, string result, string decision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result); ArgumentException.ThrowIfNullOrWhiteSpace(decision);
        using var tx = transactions.Begin(); store.RequireActor(boss, boss: true);
        var history = events.GetAll();
        var presentation = history.SingleOrDefault(e => e.EventId == presentationId && e.EventKind == TicketEventKind.WizardPresented)
            ?? throw new ArgumentException("Presentation not found.");
        if (history.Any(e => e.EventKind == TicketEventKind.WizardCompleted && e.Guidance?.PresentationId == presentationId))
            throw new InvalidOperationException("Presentation already completed.");
        var recorded = Record(boss, TicketEventKind.WizardCompleted,
            presentation.Guidance! with { Result = result, BossDecision = decision, PresentationId = presentationId }, presentation.TicketId, boss);
        tx.Commit(); return recorded;
    }
    private TicketEvent Record(ActorId actor, TicketEventKind kind, GuidanceEvidence evidence, TicketId ticket = default, ActorId? boss = null)
    {
        var entry = new TicketEvent(Guid.NewGuid(), clock.UtcNow, actor, ticket, kind, ApprovedBy: boss, Guidance: evidence);
        events.Append(entry); return entry;
    }
}
