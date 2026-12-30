namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// One actor of an account, as the front draws it (TOWER-M2-4D, design 4.3 and 5.5).
///
/// The value is the shape of an actor of the front: the identity of the actor is the pair of the
/// namespace and the actor id, and the display carries the name the front shows and the icon the
/// user picked.
///
/// The full profile of an actor, with its own entry in the ledger, arrives with the actor
/// profiles of the tower (TOWER-M2-6D). Until then the value is empty, and the front draws the
/// shape of the actors without any actor in it.
/// </summary>
public sealed class UserActor
{
    /// <summary>
    /// Creates the actor.
    /// </summary>
    /// <param name="namespace">The namespace of the actor.</param>
    /// <param name="actorId">The id of the actor in its namespace.</param>
    /// <param name="displayName">The name the front shows for the actor.</param>
    /// <param name="iconId">The icon the owner picked (TOWER-M2 design 5.4). It is null when the
    /// actor has no icon.</param>
    public UserActor(string @namespace, string actorId, string displayName, string? iconId = null)
    {
        Namespace = @namespace;
        ActorId = actorId;
        DisplayName = displayName;
        IconId = iconId;
    }

    /// <summary>The namespace of the actor.</summary>
    public string Namespace { get; }

    /// <summary>The id of the actor in its namespace.</summary>
    public string ActorId { get; }

    /// <summary>The name the front shows for the actor.</summary>
    public string DisplayName { get; }

    /// <summary>The icon the owner picked (TOWER-M2 design 5.4). It is null when the actor has no
    /// icon.</summary>
    public string? IconId { get; }

    /// <summary>
    /// The complete identity of the actor: `actor:{namespace}:{actor_id}`.
    ///
    /// The identity is carried in the title attribute of the markup, and the display and the
    /// identity are never mixed (design 4.3).
    /// </summary>
    public string Identity() => "actor:" + Namespace + ":" + ActorId;
}
