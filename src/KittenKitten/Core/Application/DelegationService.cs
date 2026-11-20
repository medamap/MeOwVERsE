using MessagePack;
using MessagePipe;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Global.Application;
using MeOwVERsE.Global.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Application;

public sealed class DelegationService(IDelegationStore store, IGuidanceStore guidance, ITicketRepository tickets,
    ITicketEventStore events, IForceOperationStore forces, ITicketingTransaction transactions, IClock clock,
    IPublisher<MvMessage> publisher, EnvelopeStamper stamper)
{
    public static string Project(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    public Delegation Grant(ActorId boss, string project, string? milestone, DelegatedOperation[] operations,
        DateTimeOffset? expiresAt, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentNullException.ThrowIfNull(operations);
        if (operations.Length == 0 || operations.Any(o => !Enum.IsDefined(o))) throw new ArgumentException("Only non-monetary delegated operations are supported.");
        if (expiresAt <= clock.UtcNow || (milestone is null && expiresAt is null)) throw new ArgumentException("A future expiry or milestone completion deadline is required.");
        using var tx = transactions.Begin();
        guidance.RequireActor(boss, boss: true);
        if (milestone is not null && !guidance.Milestones().Any(m => m.Id == milestone && m.State == "active" && m.Repository == Project(project)))
            throw new InvalidOperationException("An active milestone in this project is required.");
        var grant = new Delegation(Guid.NewGuid().ToString("D"), new(Project(project), milestone, operations.Distinct().ToArray()), boss, clock.UtcNow, expiresAt, reason);
        store.Save(grant); Record(grant, boss, TicketEventKind.DelegationGranted); tx.Commit();
        Publish(grant, MessageType.DelegationGranted); return grant;
    }
    public IReadOnlyList<Delegation> ListActive(bool reconcile = true)
    {
        if (reconcile) Reconcile();
        return store.List().Where(g => g.RevokedAt is null &&
            !(g.ExpiresAt <= clock.UtcNow) &&
            (g.Scope.Milestone is not { } id || guidance.Milestones().Any(m => m.Id == id && m.State == "active"))).ToArray();
    }
    public void Reconcile()
    {
        List<Delegation> ended = [];
        using (var tx = transactions.Begin())
        {
            foreach (var grant in store.List().Where(g => g.RevokedAt is null))
            {
                var reason = grant.ExpiresAt <= clock.UtcNow ? "expired" : grant.Scope.Milestone is { } id &&
                    !guidance.Milestones().Any(m => m.Id == id && m.State == "active") ? "milestone completed" : null;
                if (reason is null) continue;
                var revoked = grant with { RevokedAt = clock.UtcNow };
                store.Save(revoked); Record(revoked, grant.GrantedBy, TicketEventKind.DelegationRevoked, reason); ended.Add(revoked);
            }
            tx.Commit();
        }
        foreach (var grant in ended) Publish(grant, MessageType.DelegationRevoked);
    }
    public void Revoke(string id, ActorId boss)
    {
        Delegation grant;
        using (var tx = transactions.Begin())
        {
            guidance.RequireActor(boss, boss: true);
            grant = store.List().SingleOrDefault(g => g.Id == id) ?? throw new ArgumentException("Delegation not found.");
            if (grant.RevokedAt is not null) return;
            grant = grant with { RevokedAt = clock.UtcNow };
            store.Save(grant); Record(grant, boss, TicketEventKind.DelegationRevoked, "revoked by boss"); tx.Commit();
        }
        Publish(grant, MessageType.DelegationRevoked);
    }
    // Safe within an existing operation transaction; never starts a nested transaction.
    public Delegation Validate(string id, ActorId actor, string project, string? milestone, DelegatedOperation operation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        guidance.RequireActor(actor);
        var grant = store.List().SingleOrDefault(g => g.Id == id) ?? throw new InvalidOperationException("Delegation not found.");
        guidance.RequireActor(grant.GrantedBy, boss: true);
        if (!Enum.IsDefined(operation) || grant.RevokedAt is not null || grant.ExpiresAt <= clock.UtcNow ||
            grant.Scope.Project != Project(project) || !grant.Scope.Operations.Contains(operation) ||
            (milestone is not null && !guidance.Milestones().Any(m => m.Id == milestone && m.Repository == grant.Scope.Project)) ||
            (grant.Scope.Milestone is { } scoped && (scoped != milestone ||
                !guidance.Milestones().Any(m => m.Id == scoped && m.State == "active" && m.Repository == grant.Scope.Project))))
            throw new InvalidOperationException("Delegation is expired, revoked, or outside the operation scope.");
        return grant;
    }
    public bool IsDelegation(string id) => store.List().Any(g => g.Id == id);

    public TicketEvent PrepareRollback(string id, ActorId actor, string milestone, string target, string what, string why, string avoidance)
    {
        foreach (var text in new[] { target, what, why, avoidance }) ArgumentException.ThrowIfNullOrWhiteSpace(text);
        using var tx = transactions.Begin();
        var m = guidance.Milestones().SingleOrDefault(m => m.Id == milestone && m.State == "active") ?? throw new ArgumentException("Active milestone required.");
        var grant = Validate(id, actor, m.Repository, milestone, DelegatedOperation.Rollback);
        _ = Validate(id, actor, m.Repository, milestone, DelegatedOperation.Force);
        if (events.GetAll().Any(e => e.EventKind == TicketEventKind.RollbackStarted && e.Delegation?.Grant.Scope.Milestone == milestone &&
            !events.GetAll().Any(end => end.Delegation?.RollbackId == e.Delegation?.RollbackId && end.EventKind is TicketEventKind.RollbackCompleted or TicketEventKind.RollbackFailed)))
            throw new InvalidOperationException("A rollback is pending; reconcile it before retrying.");
        var rollback = Guid.NewGuid().ToString("D");
        var body = $"Failure lesson; milestone={milestone}; what={what}; why={why}; resolution procedure=restore milestone tree to {target} in a new commit and compensate ticket states; next avoidance={avoidance}";
        store.SaveFailureLesson(rollback, body, $"rollback:{rollback};delegation:{id};milestone:{milestone}", clock.UtcNow);
        var evidence = new DelegationEvidence(grant with { Scope = grant.Scope with { Milestone = milestone } }, RollbackId: rollback, Target: target, Lesson: body);
        events.Append(new(Guid.NewGuid(), clock.UtcNow, actor, default, TicketEventKind.FailureLessonRecorded, AuthorizationRef: id, Delegation: evidence));
        var started = new TicketEvent(Guid.NewGuid(), clock.UtcNow, actor, default, TicketEventKind.RollbackStarted, AuthorizationRef: id, ApprovedBy: grant.GrantedBy, Delegation: evidence,
            Vcs: new(Guid.Parse(rollback), Guid.Empty, "rollback", m.Repository, "git", m.Branch, target, null, null, null));
        events.Append(started); tx.Commit();
        Publish(grant, MessageType.FailureLessonRecorded, rollback, body);
        return started;
    }
    public void FinishRollback(TicketEvent started, string? error = null, string? commit = null)
    {
        using var tx = transactions.Begin();
        started = events.GetAll().SingleOrDefault(e => e.EventId == started.EventId && e.EventKind == TicketEventKind.RollbackStarted)
            ?? throw new InvalidOperationException("A persisted rollback intent is required.");
        if (events.GetAll().Any(e => e.Delegation?.RollbackId == started.Delegation!.RollbackId && e.EventKind is TicketEventKind.RollbackCompleted or TicketEventKind.RollbackFailed))
            throw new InvalidOperationException("Rollback already resolved.");
        if (error is null)
        {
            foreach (var ticket in tickets.GetAll().Where(t => t.Milestone == started.Delegation!.Grant.Scope.Milestone && t.Status != TicketStatus.Ready))
            {
                var from = ticket.Status;
                ticket.ForceTransition(TicketStatus.Ready, clock.UtcNow, started.AuthorizationRef!, started.ApprovedBy!.Value, started.Delegation!.Lesson!);
                tickets.Save(ticket);
                forces.Append(new(Guid.NewGuid(), ticket.Id, from, TicketStatus.Ready, started.AuthorizationRef!, started.ActorId, started.ApprovedBy.Value, started.Delegation.Lesson!, clock.UtcNow));
                events.Append(started with { EventId = Guid.NewGuid(), TicketId = ticket.Id, EventKind = TicketEventKind.ForceApplied, From = from, To = TicketStatus.Ready, IsForce = true });
            }
        }
        events.Append(started with { EventId = Guid.NewGuid(), OccurredAt = clock.UtcNow,
            EventKind = error is null ? TicketEventKind.RollbackCompleted : TicketEventKind.RollbackFailed, Reason = error,
            Vcs = started.Vcs! with { CommitRef = commit, Detail = error } });
        tx.Commit();
    }
    private void Record(Delegation grant, ActorId actor, TicketEventKind kind, string? reason = null) =>
        events.Append(new(Guid.NewGuid(), clock.UtcNow, actor, default, kind, AuthorizationRef: grant.Id, ApprovedBy: grant.GrantedBy, Delegation: new(grant, reason)));
    private void Publish(Delegation grant, MessageType type, string? lessonId = null, string? lesson = null)
    {
        var correlation = CorrelationId.New();
        var payload = MessagePackSerializer.Serialize(new DelegationPayload(grant.Id, grant.Scope.Project, grant.Scope.Milestone,
            grant.Scope.Operations.Select(o => o.ToString()).ToArray(), grant.ExpiresAt?.ToString("O"), grant.RevokedAt?.ToString("O"), lessonId, lesson, lesson is null ? null : "high"));
        foreach (var destination in new[] { new MessageAddress(DomainGroup.Nyajesty, DomainRole.Board), new(DomainGroup.Nyajesty, DomainRole.Consultation), new(DomainGroup.KittenKitten, DomainRole.Doctor) })
            if (type != MessageType.FailureLessonRecorded || destination.Role == DomainRole.Consultation)
                publisher.PublishStamped(stamper, MvMessageFactory.Create(type, new(DomainGroup.KittenKitten, DomainRole.Ticketing), destination, payload, correlation));
    }
}
