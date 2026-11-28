using MessagePipe;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.Global.Application;
using MeOwVERsE.Global.Domain;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Application;

// Keys allow relations to refer to tickets in the same batch before IDs are issued.
// An endpoint may also be an existing ticket's full ID. Keys must not shadow existing IDs.
public sealed record TicketRegistration(string Key, string Title, TicketKind Kind = TicketKind.Implement,
    ActorId? Assignee = null, string? InstructionRef = null, string? Milestone = null,
    ParticipantId? ImplementerParticipant = null, ParticipantId? AuditorParticipant = null);
public sealed record TicketRelationRequest(string From, string To, RelationKind Kind);
public sealed record TicketingResult<T>(bool Success, T? Value, string? Error)
{
    public static TicketingResult<T> Ok(T value) => new(true, value, null);
    public static TicketingResult<T> Fail(string error) => new(false, default, error);
}

public sealed class TicketingService(ITicketRepository repository, ITicketEventStore events,
    ITicketNumberIssuer numbers, IForceOperationStore forceOperations, IClock clock,
    TicketingOptions options, IPublisher<MvMessage> publisher, EnvelopeStamper stamper, ITicketingTransaction? transactions = null, IForceAuthorizationStore? authorizations = null, DelegationService? delegations = null, IExecutionRegistry? actorRegistry = null)
{
    private readonly object gate = new();
    private static readonly MessageAddress Source = new(DomainGroup.KittenKitten, DomainRole.Ticketing);
    private static readonly MessageAddress[] RegistrationDestinations =
    [new(DomainGroup.Nyajesty, DomainRole.Board), new(DomainGroup.Nyajesty, DomainRole.Consultation)];
    private static readonly MessageAddress[] TransitionDestinations =
    [new(DomainGroup.Nyajesty, DomainRole.Board), new(DomainGroup.KittenKitten, DomainRole.Archive),
        new(DomainGroup.KittenKitten, DomainRole.Doctor)];

    public TicketingResult<Ticket> RegisterTicket(string title, ActorId actor,
        TicketKind kind = TicketKind.Implement, ActorId? assignee = null, string? instructionRef = null)
    {
        var result = RegisterTickets([new("ticket", title, kind, assignee, instructionRef)], [], actor);
        return result.Success ? TicketingResult<Ticket>.Ok(result.Value![0]) : TicketingResult<Ticket>.Fail(result.Error!);
    }

    public TicketingResult<IReadOnlyList<Ticket>> RegisterTickets(IReadOnlyList<TicketRegistration> requests,
        IReadOnlyList<TicketRelationRequest> relations, ActorId actor, Action? persistenceChange = null)
    {
        lock (gate)
        {
            using var transaction = transactions?.Begin();
            List<Ticket> added;
            List<TicketEvent> pendingEvents = [];
            Dictionary<TicketId, Ticket> all;
            try
            {
                _ = new ActorId(actor.Value);
                if (actorRegistry?.GetExecutionActor(actor.Value)?.IsSystem == true)
                    throw new InvalidOperationException("System actors cannot perform ticket operations.");
                ArgumentNullException.ThrowIfNull(requests);
                ArgumentNullException.ThrowIfNull(relations);
                var existing = repository.GetAll();
                var keys = existing.ToDictionary(t => t.Id.Value, t => t.Id, StringComparer.Ordinal);
                var unique = new HashSet<string>(keys.Keys, StringComparer.Ordinal);
                foreach (var request in requests)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(request.Key);
                    ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
                    if (!unique.Add(request.Key)) throw new ArgumentException("Batch keys must be unique and cannot shadow existing IDs.");
                    if (!Enum.IsDefined(request.Kind)) throw new ArgumentException("Unknown ticket kind.");
                    if (request.Assignee is { } assignee)
                    {
                        _ = new ActorId(assignee.Value);
                        if (actorRegistry?.GetExecutionActor(assignee.Value)?.IsSystem == true)
                            throw new InvalidOperationException("System actors cannot be ticket assignees.");
                    }
                }
                var now = clock.UtcNow;
                added = requests.Select(r => new Ticket(numbers.Next(options.Prefix), r.Title, r.Kind, now, r.Assignee,
                    r.InstructionRef, r.Milestone, r.ImplementerParticipant, r.AuditorParticipant)).ToList();
                for (var i = 0; i < requests.Count; i++) keys.Add(requests[i].Key, added[i].Id);
                all = existing.Concat(added).ToDictionary(t => t.Id);
                foreach (var ticket in added)
                    pendingEvents.Add(new(Guid.NewGuid(), now, actor, ticket.Id, TicketEventKind.Registered, To: TicketStatus.New));
                foreach (var relation in relations)
                {
                    if (!keys.TryGetValue(relation.From, out var from) || !keys.TryGetValue(relation.To, out var to))
                        throw new ArgumentException("Unknown relation endpoint.");
                    var edge = new TicketRelation(from, to, relation.Kind);
                    all[from].AddRelation(edge, now);
                    pendingEvents.Add(new(Guid.NewGuid(), now, actor, from, TicketEventKind.RelationAdded, Relation: edge));
                }
                RequireAcyclicBlocks(all.Values);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            { return TicketingResult<IReadOnlyList<Ticket>>.Fail(ex.Message); }

            // Validation is complete before any repository/event/message mutation.
            // Related writes enlist in this transaction and must succeed before registration is committed.
            persistenceChange?.Invoke();
            foreach (var ticket in all.Values.Where(t => added.Any(a => a.Id == t.Id) || pendingEvents.Any(e => e.Relation?.From == t.Id)))
                repository.Save(ticket);
            foreach (var ticketEvent in pendingEvents) events.Append(ticketEvent);
            transaction?.Commit();
            foreach (var ticket in added)
            {
                var payload = new TicketRegisteredPayload(ticket.Id.Value, ticket.Kind.ToString().ToLowerInvariant(), ticket.Title, actor.Value);
                var correlation = CorrelationId.New();
                foreach (var destination in RegistrationDestinations)
                    publisher.PublishStamped(stamper, MvMessageFactory.TicketRegistered(Source, destination, payload, correlation));
            }
            return TicketingResult<IReadOnlyList<Ticket>>.Ok(Array.AsReadOnly(added.Select(t => t.Snapshot()).ToArray()));
        }
    }

    public TicketingResult<Ticket> AddRelation(TicketId from, TicketId to, RelationKind kind, ActorId actor)
        => EditRelation(from, to, kind, actor, remove: false);

    public TicketingResult<Ticket> RemoveRelation(TicketId from, TicketId to, RelationKind kind, ActorId actor)
        => EditRelation(from, to, kind, actor, remove: true);

    private TicketingResult<Ticket> EditRelation(TicketId from, TicketId to, RelationKind kind, ActorId actor, bool remove)
    {
        lock (gate)
        {
            using var transaction = transactions?.Begin();
            Ticket ticket;
            TicketRelation relation;
            DateTimeOffset now;
            try
            {
                _ = new ActorId(actor.Value);
                if (actorRegistry?.GetExecutionActor(actor.Value)?.IsSystem == true)
                    throw new InvalidOperationException("System actors cannot perform ticket operations.");
                var all = repository.GetAll().ToDictionary(t => t.Id);
                if (!all.TryGetValue(from, out ticket!) || !all.ContainsKey(to)) throw new ArgumentException("Unknown relation endpoint.");
                relation = new(from, to, kind);
                now = clock.UtcNow;
                if (remove) ticket.RemoveRelation(relation, now);
                else ticket.AddRelation(relation, now);
                RequireAcyclicBlocks(all.Values);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            { return TicketingResult<Ticket>.Fail(ex.Message); }
            repository.Save(ticket);
            var eventKind = remove ? TicketEventKind.RelationRemoved : TicketEventKind.RelationAdded;
            // Both endpoints are affected planning data; keep the edit visible in either ticket's history.
            foreach (var id in new[] { from, to }.Distinct())
                events.Append(new(Guid.NewGuid(), now, actor, id, eventKind, Relation: relation));
            transaction?.Commit();
            return TicketingResult<Ticket>.Ok(ticket.Snapshot());
        }
    }

    /// <summary>
    /// Updates the participant slots of a ticket. A null slot clears it. The
    /// repository validates that every named participant is registered.
    /// </summary>
    public TicketingResult<Ticket> AssignParticipants(TicketId id, ParticipantId? implementer, ParticipantId? auditor)
    {
        lock (gate)
        {
            using var transaction = transactions?.Begin();
            Ticket ticket;
            DateTimeOffset now;
            try
            {
                ticket = repository.Get(id) ?? throw new ArgumentException("Ticket not found.");
                now = clock.UtcNow;
                ticket.AssignParticipants(implementer, auditor, now);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            { return TicketingResult<Ticket>.Fail(ex.Message); }
            repository.Save(ticket);
            transaction?.Commit();
            return TicketingResult<Ticket>.Ok(ticket.Snapshot());
        }
    }

    public TicketingResult<Ticket> RecordBaseline(TicketId id, string baselineJson)
    {
        lock (gate)
        {
            using var transaction = transactions?.Begin();
            var ticket = repository.Get(id);
            if (ticket is null || ticket.Status != TicketStatus.Ready)
                return TicketingResult<Ticket>.Fail("Baseline requires a ready ticket.");
            ticket.RecordBaseline(baselineJson, clock.UtcNow);
            repository.Save(ticket);
            transaction?.Commit();
            return TicketingResult<Ticket>.Ok(ticket.Snapshot());
        }
    }

    public TicketingResult<Ticket> Transition(TicketId id, TicketStatus to, ActorId actor,
        string? reason = null, bool isManual = false, string? sessionRef = null) =>
        ChangeStatus(id, to, actor, reason, isManual, sessionRef, null, null, false);

    /// <summary>Enlists a related persistence write in the same status/event transaction.</summary>
    public TicketingResult<Ticket> TransitionWithPersistence(TicketId id, TicketStatus to, ActorId actor,
        Action persistenceChange, string? reason = null, string? sessionRef = null, bool isManual = false, string? baselineJson = null) =>
        ChangeStatus(id, to, actor, reason, isManual, sessionRef, null, null, false, persistenceChange, baselineJson: baselineJson);

    public TicketingResult<Ticket> ForceTransition(TicketId id, TicketStatus to, ActorId actor,
        string? authorizationRef, ActorId? approvedBy, string? reason, bool isManual = false) =>
        ChangeStatus(id, to, actor, reason, isManual, null, authorizationRef, approvedBy, true);

    public TicketingResult<Ticket> ForceWithAuthorization(TicketId id, TicketStatus to, ActorId actor,
        string authorizationRef, string reason, bool isManual = false) =>
        ChangeStatus(id, to, actor, reason, isManual, null, authorizationRef, null, true, requireGrant: true);

    public TicketingResult<Ticket> ForceDelegated(TicketId id, TicketStatus to, ActorId actor,
        string authorization, string project, string reason) =>
        ChangeStatus(id, to, actor, reason, false, null, authorization, null, true, requireGrant: true, delegationProject: project);

    public TicketingResult<Ticket> TransitionDelegatedWithPersistence(TicketId id, ActorId actor,
        string authorization, string project, Action persistenceChange, string reason, string session) =>
        ChangeStatus(id, TicketStatus.Accepted, actor, reason, false, session, authorization, null, false,
            persistenceChange, delegationProject: project);

    public TicketingResult<Ticket> Ready(TicketId id, ActorId actor) =>
        ChangeStatus(id, TicketStatus.Ready, actor, null, false, null, null, null, false, requireNew: true);

    public TicketingResult<Ticket> Unhold(TicketId id, ActorId actor, string? reason = "Unhold") =>
        ChangeStatus(id, default, actor, reason, false, null, null, null, false, restorePrevious: true);

    private TicketingResult<Ticket> ChangeStatus(TicketId id, TicketStatus to, ActorId actor, string? reason,
        bool isManual, string? sessionRef, string? authorizationRef, ActorId? approvedBy, bool force, Action? persistenceChange = null, bool requireGrant = false, bool restorePrevious = false, bool requireNew = false, string? delegationProject = null, string? baselineJson = null)
    {
        lock (gate)
        {
            using var transaction = transactions?.Begin();
            Ticket ticket;
            TicketStatus from;
            DateTimeOffset now;
            try
            {
                _ = new ActorId(actor.Value);
                if (actorRegistry?.GetExecutionActor(actor.Value)?.IsSystem == true)
                    throw new InvalidOperationException("System actors cannot perform ticket operations.");
                ticket = repository.Get(id) ?? throw new ArgumentException("Ticket not found.");
                from = ticket.Status;
                if (requireNew && from != TicketStatus.New) throw new InvalidOperationException("Ready requires a new ticket.");
                if (restorePrevious)
                {
                    if (from != TicketStatus.OnHold || ticket.PreviousStatus is not { } previous)
                        throw new InvalidOperationException("Ticket is not on hold with a previous status.");
                    to = previous;
                }
                now = clock.UtcNow;
                if (baselineJson is not null) ticket.RecordBaseline(baselineJson, now);
                if (force)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(authorizationRef);
                    ArgumentException.ThrowIfNullOrWhiteSpace(reason);
                    if (requireGrant)
                    {
                        if (delegations?.IsDelegation(authorizationRef) == true)
                            approvedBy = delegations.Validate(authorizationRef, actor, delegationProject ?? throw new ArgumentException("Delegated force requires an explicit project path."), ticket.Milestone, DelegatedOperation.Force).GrantedBy;
                        else
                            approvedBy = (authorizations?.GetAvailable(authorizationRef)
                                ?? throw new ArgumentException("Authorization does not exist, is expired/revoked, or has already been used.")).GrantedBy;
                    }
                    if (!requireGrant && delegations?.IsDelegation(authorizationRef) == true)
                        throw new InvalidOperationException("Use the scoped delegation path for delegated force.");
                    if (approvedBy is not { } approver) throw new ArgumentException("Approver is required.");
                    ticket.ForceTransition(to, now, authorizationRef, approver, reason);
                }
                else
                {
                    if (delegationProject is not null)
                        approvedBy = (delegations ?? throw new InvalidOperationException("Delegation service unavailable."))
                            .Validate(authorizationRef!, actor, delegationProject, ticket.Milestone, DelegatedOperation.Acceptance).GrantedBy;
                    if (from == TicketStatus.New && to == TicketStatus.Ready && ticket.Relations
                        .Where(r => r.Kind == RelationKind.Blocks)
                        .Any(r => repository.Get(r.To)?.Status != TicketStatus.Accepted))
                        throw new InvalidOperationException("All blocking predecessors must be accepted.");
                    ticket.Transition(to, now, reason, sessionRef);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            { return TicketingResult<Ticket>.Fail(ex.Message); }

            if (force && !requireGrant && authorizations is not null && authorizations.GetAvailable(authorizationRef!) is null)
                authorizations.Add(new(authorizationRef!, approvedBy!.Value, reason!, now));
            persistenceChange?.Invoke();
            repository.Save(ticket);
            events.Append(new(Guid.NewGuid(), now, actor, id,
                force ? TicketEventKind.ForceApplied : TicketEventKind.StatusChanged, from, to, reason,
                isManual, force, authorizationRef, approvedBy, sessionRef));
            if (force) forceOperations.Append(new(Guid.NewGuid(), id, from, to, authorizationRef!, actor, approvedBy!.Value, reason!, now));
            transaction?.Commit();
            var payload = new TicketTransitionedPayload(id.Value, from.ToWireName(), to.ToWireName(), actor.Value, reason);
            var correlation = CorrelationId.New();
            foreach (var destination in TransitionDestinations)
                publisher.PublishStamped(stamper, MvMessageFactory.TicketTransitioned(Source, destination, payload, correlation));
            return TicketingResult<Ticket>.Ok(ticket.Snapshot());
        }
    }

    private static void RequireAcyclicBlocks(IEnumerable<Ticket> tickets)
    {
        var graph = tickets.ToDictionary(t => t.Id, t => t.Relations.Where(r => r.Kind == RelationKind.Blocks).Select(r => r.To).ToArray());
        var complete = new HashSet<TicketId>();
        var active = new Dictionary<TicketId, int>();
        var path = new List<TicketId>();
        // Iterative DFS avoids exhausting the call stack on long dependency chains.
        foreach (var root in graph.Keys)
        {
            if (complete.Contains(root)) continue;
            var stack = new Stack<(TicketId Id, int Next)>();
            active.Add(root, path.Count);
            path.Add(root);
            stack.Push((root, 0));
            while (stack.TryPop(out var frame))
            {
                var edges = graph[frame.Id];
                if (frame.Next == edges.Length)
                {
                    complete.Add(frame.Id);
                    active.Remove(frame.Id);
                    path.RemoveAt(path.Count - 1);
                    continue;
                }
                stack.Push((frame.Id, frame.Next + 1));
                var target = edges[frame.Next];
                if (active.TryGetValue(target, out var start))
                    throw new InvalidOperationException("Blocks cycle detected: " +
                        string.Join(" -> ", path.Skip(start).Append(target).Select(id => id.Value)) + ".");
                if (complete.Contains(target)) continue;
                active.Add(target, path.Count);
                path.Add(target);
                stack.Push((target, 0));
            }
        }
    }
}

public sealed record TicketingOptions(string Prefix = "KKT-");
