using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Application;

public sealed class ProjectService(IProjectStore store, IGuidanceStore actors, GuidanceService guidance,
    ITicketEventStore events, ITicketingTransaction transactions, IClock clock,
    IProjectVcsAdapter vcs, IProjectWorkspace workspace)
{
    private sealed record AbandonmentEvidence(string Id, ProjectInitStep Step, ProjectPlan Plan, DateTimeOffset CreatedAt, string Reason);
    public IReadOnlyList<ProjectEntry> List() => store.List();
    public ProjectEntry? Selected => List().SingleOrDefault(p => p.ProjectId == store.SelectedId);
    public ProjectEntry Switch(string id, ActorId actor)
    {
        using var tx = transactions.Begin(); actors.RequireActor(actor);
        var project = List().SingleOrDefault(p => p.ProjectId == id) ?? throw new ArgumentException("Project not found.");
        store.Select(id); Record(actor, TicketEventKind.ProjectSwitched, new { project_id = id }); tx.Commit(); return project;
    }
    public ProjectInitialization Start(ProjectPlan plan, ActorId actor)
    {
        if (plan.ExistingCheckout) throw new ArgumentException("Use StartExisting for an existing checkout.");
        return StartCore(plan, actor, existing: false);
    }
    public ProjectInitialization StartExisting(ProjectPlan plan, ActorId actor) => StartCore(plan, actor, existing: true);
    private ProjectInitialization StartCore(ProjectPlan plan, ActorId actor, bool existing)
    {
        actors.RequireActor(actor, boss: true);
        foreach (var value in new[] { plan.Name, plan.LocalPath, plan.RemoteUrl, plan.FrameworkUrl, plan.FrameworkRef, plan.Prompt })
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (plan.HostKind is not ("github" or "gitlab")) throw new ArgumentException("Host must be github or gitlab.");
        TicketId.ValidatePrefix(plan.TicketPrefix);
        if (plan.Strategy is null || string.IsNullOrWhiteSpace(plan.Strategy.Main) || string.IsNullOrWhiteSpace(plan.Strategy.Develop) ||
            plan.Strategy.Main == plan.Strategy.Develop || !plan.Strategy.MilestonePattern.Contains("<id>", StringComparison.Ordinal) ||
            !plan.Strategy.TicketPattern.Contains("<ticket-id>", StringComparison.Ordinal)) throw new ArgumentException("Invalid branch strategy.");
        if (string.IsNullOrWhiteSpace(plan.Datastore) || Path.IsPathRooted(plan.Datastore) ||
            plan.Datastore.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '/')) ||
            plan.Datastore.Split('/', '\\').Any(p => p is "." or ".." or "") ||
            new[] { "MeOwVERsE", "MewMew", "ContextFiles", ".git" }.Contains(plan.Datastore.Split('/', '\\')[0], StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Datastore must be a separate relative directory inside the project.");
        plan = plan with { LocalPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(plan.LocalPath)) };
        if (existing)
        {
            if (!Directory.Exists(plan.LocalPath)) throw new ArgumentException("Existing checkout destination must be an existing directory.");
            // A late failed initialization may already have created these artifacts.
            // Only an explicitly abandoned run for this checkout/datastore permits reuse.
            var abandoned = events.GetAll().Where(e => e.EventKind == TicketEventKind.ProjectInitializationAbandoned)
                .Select(e => JsonSerializer.Deserialize<AbandonmentEvidence>(e.Reason!)!)
                .Any(e => e.Plan.LocalPath == plan.LocalPath && e.Plan.Datastore == plan.Datastore);
            foreach (var marker in new[] { plan.Datastore + "/project.db", "MewMew/project-plan.md" })
                if (!abandoned && File.Exists(Path.Combine(plan.LocalPath, marker)))
                    throw new ArgumentException($"Existing checkout appears already initialized: {marker} exists; refusing reinitialization.");
            plan = plan with { ExistingCheckout = true };
        }
        else if (Directory.Exists(plan.LocalPath) || File.Exists(plan.LocalPath)) throw new ArgumentException("New project destination must not exist.");
        using var tx = transactions.Begin();
        var run = new ProjectInitialization(Guid.NewGuid().ToString("D"), plan, ProjectInitStep.Remote, clock.UtcNow);
        store.Save(run); Record(actor, TicketEventKind.ProjectInitializationStarted, run); tx.Commit(); return run;
    }
    public ProjectInitialization Get(string id) => store.Get(id) ?? throw new ArgumentException("Initialization not found.");
    public ProjectInitialization Abandon(string id, ActorId actor, string reason)
    {
        actors.RequireActor(actor, boss: true);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var initial = Get(id);
        if (initial.Step == ProjectInitStep.Complete) throw new InvalidOperationException("Completed projects cannot be abandoned.");
        // Share Resume's lease so an executing stage cannot recreate a removed run.
        var parent = Path.GetDirectoryName(initial.Plan.LocalPath)!;
        Directory.CreateDirectory(parent);
        using var lease = new FileStream(Path.Combine(parent, $".kk-init-{id}.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var tx = transactions.Begin();
        var run = Get(id);
        if (run.Step == ProjectInitStep.Complete) throw new InvalidOperationException("Completed projects cannot be abandoned.");
        Record(actor, TicketEventKind.ProjectInitializationAbandoned, new AbandonmentEvidence(run.Id, run.Step, run.Plan, run.CreatedAt, reason));
        store.RemoveInitialization(id);
        tx.Commit();
        return run;
    }
    private static string Boundary(ProjectInitialization run) => $"project-init:{run.Id}:{run.Step}";
    public TicketEvent Present(string id, ActorId actor)
    {
        var run = Get(id);
        if (run.Step == ProjectInitStep.Complete) throw new InvalidOperationException("Initialization is complete.");
        return guidance.PresentProjectInitialization(Boundary(run), JsonSerializer.Serialize(run), actor);
    }
    // One explicit approval authorizes exactly one persisted stage. Reinvoke to resume.
    public async Task<ProjectInitialization> ResumeAsync(string id, ActorId actor, CancellationToken cancellationToken = default)
    {
        actors.RequireActor(actor, boss: true);
        var initial = Get(id);
        if (initial.Step == ProjectInitStep.Complete) return initial;
        _ = RequireApproval(initial);
        var parent = Path.GetDirectoryName(initial.Plan.LocalPath)!;
        Directory.CreateDirectory(parent);
        using var lease = new FileStream(Path.Combine(parent, $".kk-init-{id}.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var run = Get(id);
        if (run.Step == ProjectInitStep.Complete) return run;
        var (presentation, approval) = RequireApproval(run);
        try
        {
            if (run.Step == ProjectInitStep.Datastore) await workspace.CreateDatastoreAsync(run.Plan, actor, cancellationToken);
            else if (run.Step == ProjectInitStep.MewMew) await workspace.CreateMewMewAsync(run.Plan, cancellationToken);
            else await vcs.ExecuteProjectStepAsync(run.Step, run.Plan, cancellationToken);
            if (run.Step + 1 == ProjectInitStep.Complete)
                await workspace.CompleteInitializationAsync(run.Plan, cancellationToken);
            using var tx = transactions.Begin();
            var next = run with { Step = run.Step + 1 };
            Record(actor, TicketEventKind.ProjectStepCompleted, new { run.Id, run.Step, presentation = presentation.EventId, approval = approval.EventId });
            store.Save(next);
            if (next.Step == ProjectInitStep.Complete)
            {
                store.Register(new(run.Id, run.Plan.Name, run.Plan.LocalPath, run.Plan.RemoteUrl, run.Plan.HostKind,
                    run.Plan.Strategy, Path.Combine(run.Plan.LocalPath, run.Plan.Datastore, "project.db"), run.CreatedAt));
                Record(actor, TicketEventKind.ProjectInitializationCompleted, next);
            }
            tx.Commit(); return next;
        }
        catch (Exception ex)
        {
            Record(actor, TicketEventKind.ProjectStepFailed, new { run.Id, run.Step, error = ex.Message }); throw;
        }
    }
    private (TicketEvent Presentation, TicketEvent Approval) RequireApproval(ProjectInitialization run)
    {
        var history = events.GetAll();
        var presentation = history.LastOrDefault(e => e.EventKind == TicketEventKind.WizardPresented && e.Guidance?.JunctureId == Boundary(run));
        var approval = presentation is null ? null : history.LastOrDefault(e =>
            e.EventKind == TicketEventKind.WizardCompleted && e.Guidance?.PresentationId == presentation.EventId);
        if (presentation is null || approval?.Guidance?.BossDecision != "approve")
            throw new InvalidOperationException("Present this stage, then complete its wizard presentation with decision 'approve' before resuming.");
        actors.RequireActor(approval.ActorId, boss: true);
        return (presentation, approval);
    }
    private void Record(ActorId actor, TicketEventKind kind, object evidence) =>
        events.Append(new(Guid.NewGuid(), clock.UtcNow, actor, default, kind, Reason: JsonSerializer.Serialize(evidence)));
}
