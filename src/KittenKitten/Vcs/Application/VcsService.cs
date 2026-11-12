using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Vcs.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Application;

public sealed class VcsService(IVcsStore store, IVcsAdapter adapter, ITicketRepository tickets,
    ITicketEventStore events, ITicketingTransaction transactions, IClock clock, GuidanceService guidance, DelegationService? delegations = null)
{
    private static string Repository(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    public IReadOnlyList<VcsLink> List(TicketId ticket) => store.GetByTicket(ticket);
    public VcsApproval Grant(Guid linkId, VcsOperation operation, ActorId boss, string repository, string reason)
    {
        if (operation is not (VcsOperation.Push or VcsOperation.Merge)) throw new ArgumentException("Only push and merge require approval.");
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        using var transaction = transactions.Begin();
        store.RequireActor(boss, boss: true);
        var link = Required(linkId);
        var approval = new VcsApproval(Guid.NewGuid().ToString(), linkId, operation, boss, clock.UtcNow, reason, Repository(repository));
        store.AddApproval(approval);
        Record(link, boss, TicketEventKind.VcsApprovalGranted, Guid.NewGuid(), operation, approval.RepositoryPath,
            approval.AuthorizationId, boss, reason);
        transaction.Commit();
        return approval;
    }
    public Task<VcsLink> BranchAsync(TicketId ticket, VcsHost host, string branch, string baseBranch, ActorId actor,
        string repository, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(host)) throw new ArgumentException("Unknown VCS host.");
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseBranch);
        return ExecuteCoreAsync(new(Guid.NewGuid(), ticket, host, branch, baseBranch), VcsOperation.Branch,
            actor, repository, null, null, null, cancellationToken);
    }
    public Task<VcsLink> ExecuteAsync(Guid link, VcsOperation operation, ActorId actor, string repository,
        string? authorization = null, string? title = null, string? body = null, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(operation) || operation is VcsOperation.Branch or VcsOperation.Rollback) throw new ArgumentException("Use branch to create a new link.");
        return ExecuteCoreAsync(Required(link), operation, actor, repository, authorization, title, body, cancellationToken);
    }
    public async Task RollbackAsync(string milestone, string target, ActorId actor, string authorization,
        string what, string why, string avoidance, CancellationToken cancellationToken = default)
    {
        var service = delegations ?? throw new InvalidOperationException("Delegation service unavailable.");
        service.Reconcile();
        var m = guidance.Milestones().SingleOrDefault(m => m.Id == milestone) ?? throw new ArgumentException("Milestone not found.");
        var started = service.PrepareRollback(authorization, actor, milestone, target, what, why, avoidance);
        VcsResult result;
        try
        {
            result = await adapter.ExecuteAsync(VcsOperation.Rollback, new(Guid.NewGuid(), default, VcsHost.Github, m.Branch, target), m.Repository,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex) { service.FinishRollback(started, ex.Message); throw; }
        service.FinishRollback(started, commit: result.CommitRef);
    }
    private VcsLink Required(Guid id) => store.Get(id) ?? throw new ArgumentException("VCS link not found.");

    private async Task<VcsLink> ExecuteCoreAsync(VcsLink link, VcsOperation operation, ActorId actor,
        string repository, string? authorization, string? title, string? body, CancellationToken cancellationToken)
    {
        repository = Repository(repository);
        delegations?.Reconcile();
        var operationId = Guid.NewGuid();
        ActorId? approver = null;
        using (var transaction = transactions.Begin())
        {
            store.RequireActor(actor);
            if (tickets.Get(link.TicketId) is null) throw new ArgumentException("Ticket not found.");
            if (operation == VcsOperation.Branch) guidance.ValidateBranch(link.TicketId, repository, link.BranchName, link.BaseBranch);
            if (operation != VcsOperation.Branch) link = Required(link.LinkId);
            var allEvents = events.GetAll();
            var history = allEvents.Where(e => e.Vcs?.LinkId == link.LinkId).ToArray();
            if (operation != VcsOperation.Branch && history.FirstOrDefault(e => e.EventKind == TicketEventKind.VcsOperationStarted)?.Vcs?.RepositoryPath != repository)
                throw new InvalidOperationException("VCS link belongs to another repository path.");
            if (operation == VcsOperation.Branch && allEvents.Any(e => e.Vcs is { } evidence &&
                evidence.Operation == "branch" && evidence.RepositoryPath == repository && evidence.BranchName == link.BranchName &&
                e.EventKind is TicketEventKind.VcsOperationStarted or TicketEventKind.VcsOperationCompleted))
                throw new InvalidOperationException("Branch is already tracked in this repository.");
            if (history.Any(e => e.EventKind == TicketEventKind.VcsOperationStarted &&
                !history.Any(end => end.Vcs?.OperationId == e.Vcs!.OperationId &&
                    end.EventKind is TicketEventKind.VcsOperationCompleted or TicketEventKind.VcsOperationFailed)))
                throw new InvalidOperationException("A VCS operation is pending; reconcile its outcome before continuing.");
            if (operation != VcsOperation.Branch && !history.Any(e => e.EventKind == TicketEventKind.VcsOperationCompleted && e.Vcs?.Operation == "branch"))
                throw new InvalidOperationException("Branch creation has not completed.");
            if (operation == VcsOperation.Create && link.PrUrl is not null) throw new InvalidOperationException("PR/MR already exists.");
            if (operation is VcsOperation.Status or VcsOperation.Merge && link.PrUrl is null) throw new InvalidOperationException("Create the PR/MR first.");
            if (operation is VcsOperation.Push or VcsOperation.Merge)
            {
                if (authorization is not null && delegations?.IsDelegation(authorization) == true)
                {
                    approver = delegations.Validate(authorization, actor, repository, tickets.Get(link.TicketId)!.Milestone,
                        operation == VcsOperation.Push ? DelegatedOperation.Push : DelegatedOperation.Merge).GrantedBy;
                    Record(link, actor, TicketEventKind.VcsApprovalValidated, operationId, operation, repository, authorization, approver, "delegation");
                }
                else
                {
                    var approval = authorization is null ? null : store.GetApproval(authorization);
                    try
                    {
                        if (approval is null || approval.LinkId != link.LinkId || approval.Operation != operation || approval.RepositoryPath != repository)
                            throw new InvalidOperationException("A matching unused boss approval is required for push/merge.");
                        store.RequireActor(approval.GrantedBy, boss: true);
                    }
                    catch (InvalidOperationException ex)
                    {
                        Record(link, actor, TicketEventKind.VcsOperationDenied, operationId, operation, repository, authorization, null, ex.Message);
                        transaction.Commit();
                        throw;
                    }
                    approver = approval.GrantedBy;
                    store.ConsumeApproval(approval.AuthorizationId, clock.UtcNow);
                    Record(link, actor, TicketEventKind.VcsApprovalValidated, operationId, operation, repository, authorization, approver, approval.Reason);
                }
            }
            store.Save(link);
            Record(link, actor, TicketEventKind.VcsOperationStarted, operationId, operation, repository, authorization, approver);
            // Intent and approval consumption are durable BEFORE any external side effect.
            transaction.Commit();
        }
        VcsResult result;
        try { result = await adapter.ExecuteAsync(operation, link, repository, title, body, cancellationToken); }
        catch (Exception ex)
        {
            using var failed = transactions.Begin();
            Record(link, actor, TicketEventKind.VcsOperationFailed, operationId, operation, repository, authorization, approver, ex.Message);
            failed.Commit();
            throw;
        }
        var updated = link with { PrUrl = result.Url ?? link.PrUrl, PrState = result.State ?? link.PrState,
            MergedAt = result.MergedAt ?? link.MergedAt };
        using (var transaction = transactions.Begin())
        {
            store.Save(updated);
            Record(updated, actor, TicketEventKind.VcsOperationCompleted, operationId, operation, repository, authorization, approver, result.Detail, result.CommitRef);
            transaction.Commit();
        }
        return updated;
    }
    private void Record(VcsLink link, ActorId actor, TicketEventKind kind, Guid operationId, VcsOperation operation,
        string repository, string? authorization = null, ActorId? approver = null, string? detail = null, string? commit = null) =>
        events.Append(new(Guid.NewGuid(), clock.UtcNow, actor, link.TicketId, kind, Reason: detail,
            AuthorizationRef: authorization, ApprovedBy: approver,
            Vcs: new(operationId, link.LinkId, operation.ToString().ToLowerInvariant(), repository,
                link.HostKind.ToString().ToLowerInvariant(), link.BranchName, link.BaseBranch, link.PrUrl, link.PrState, link.MergedAt, commit, detail)));
}
