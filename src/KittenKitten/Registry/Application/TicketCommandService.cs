using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Domain;

namespace MeOwVERsE.KittenKitten.Registry.Application;

/// <summary>Actor authorization at the command boundary; state rules remain in Ticketing.</summary>
public sealed class TicketCommandService(RegistryService registry, TicketingService ticketing,
    IForceAuthorizationStore authorizations, IClock clock, ITicketRepository tickets,
    SessionIdentityStore sessions, DelegationService? delegations = null, IParticipantRepository? participants = null)
{
    public ActorId RequireActor(string id)
    {
        var actor = new ActorId(id);
        if (registry.GetActor(actor) is null) throw new ArgumentException($"Actor '{id}' is not registered.");
        if (registry.GetActor(actor)?.ActorKind == Domain.ActorKind.System)
            throw new InvalidOperationException("System actors cannot perform authority operations.");
        return actor;
    }

    public IReadOnlyList<Ticket> Register(IReadOnlyList<TicketRegistration> tickets,
        IReadOnlyList<TicketRelationRequest> relations, ActorId actor, Action? persistenceChange = null)
    {
        RequireActor(actor.Value);
        foreach (var ticket in tickets)
        {
            if (ticket.Assignee is { } assignee) RequireActor(assignee.Value);
            RequireParticipant(ticket.ImplementerParticipant);
            RequireParticipant(ticket.AuditorParticipant);
        }
        return Value(ticketing.RegisterTickets(tickets, relations, actor, persistenceChange));
    }

    /// <summary>Updates the participant slots of a ticket. Unnamed slots keep their value.</summary>
    public Ticket AssignParticipants(TicketId id, ParticipantId? implementer, ParticipantId? auditor, ActorId actor)
    {
        RequireActor(actor.Value);
        RequireParticipant(implementer);
        RequireParticipant(auditor);
        return Value(ticketing.AssignParticipants(id, implementer, auditor));
    }

    /// <summary>An unregistered participant fails explicitly and names the id.</summary>
    private void RequireParticipant(ParticipantId? participant)
    {
        if (participant is not { } value) return;
        _ = new ParticipantId(value.Value);
        if (participants is not null && participants.Get(value) is null)
            throw new ArgumentException($"Participant '{value.Value}' is not registered.");
    }

    public Ticket AddRelation(TicketId from, TicketId to, RelationKind kind, ActorId actor)
    {
        RequireActor(actor.Value);
        return Value(ticketing.AddRelation(from, to, kind, actor));
    }

    public Ticket RemoveRelation(TicketId from, TicketId to, RelationKind kind, ActorId actor)
    {
        RequireActor(actor.Value);
        return Value(ticketing.RemoveRelation(from, to, kind, actor));
    }

    public Ticket Cancel(TicketId id, ActorId actor, string reason)
    {
        registry.RequireBoss(actor);
        return Value(ticketing.Transition(id, TicketStatus.Cancelled, actor, reason, isManual: true));
    }

    public Ticket Transition(TicketId id, TicketStatus to, ActorId actor, string reason, string? sessionRef = null)
    {
        if (!registry.IsBoss(actor))
        {
            // Preserve the boss-only failure for every request outside this narrow bridge.
            if (registry.GetActor(actor) is not { ActorKind: not Domain.ActorKind.System, IsBoss: false } ||
                to != TicketStatus.Interrupted || tickets.Get(id)?.Status != TicketStatus.InProgress ||
                !sessions.HasExternalSession(id))
                registry.RequireBoss(actor);
            if (!registry.CanAssign(actor))
                throw new InvalidOperationException("An active registered actor (boss for decisions) is required.");
        }
        if (to == TicketStatus.Accepted) throw new InvalidOperationException("Use final acceptance.");
        return Value(ticketing.Transition(id, to, actor, reason, isManual: true, sessionRef: sessionRef));
    }

    public Ticket Force(TicketId id, TicketStatus to, ActorId actor, string authorization, string reason, string? project = null)
    {
        RequireActor(actor.Value);
        if (delegations?.IsDelegation(authorization) == true)
        {
            if (project is null) throw new ArgumentException("A project path is required for delegated force.");
            delegations.Reconcile();
            return Value(ticketing.ForceDelegated(id, to, actor, authorization, project, reason));
        }
        return Value(ticketing.ForceWithAuthorization(id, to, actor, authorization, reason, isManual: registry.IsBoss(actor)));
    }

    public ForceAuthorization Grant(ActorId actor, string reason)
    {
        registry.RequireBoss(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var grant = new ForceAuthorization(Guid.NewGuid().ToString("D"), actor, reason, clock.UtcNow);
        authorizations.Add(grant);
        return grant;
    }

    public static T Value<T>(TicketingResult<T> result) => result.Success ? result.Value! :
        throw new InvalidOperationException(result.Error);
}
