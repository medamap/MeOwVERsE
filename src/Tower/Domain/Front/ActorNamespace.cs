using System.Text.RegularExpressions;

namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The namespace of the actors of a user (TOWER-M2 design 4.2).
/// The namespace is the front half of the identity of an actor: the identity has the form
/// `actor:{namespace}:{actor_id}`. The namespace is derived from the owner, so that the same
/// actor id under two owners is two different actors (design 4.1 and 4.4).
/// The derivation is deterministic and it is invertible: the namespace of a user is the user id
/// without its `user:` prefix, and the namespace and the user id stand in a one to one
/// relation (design 4.2).
/// </summary>
public static partial class ActorNamespace
{
    /// <summary>The prefix of the identity of a user.</summary>
    public const string UserPrefix = "user:";

    /// <summary>The prefix of the identity of an actor.</summary>
    public const string ActorPrefix = "actor:";

    /// <summary>The separator of the elements of a namespace that an actor owns.</summary>
    public const string ElementSeparator = "/";

    /// <summary>The least number of characters an actor id holds (TOWER-M2 design 4.1).</summary>
    public const int ActorIdMinimum = 1;

    /// <summary>The most number of characters an actor id holds (TOWER-M2 design 4.1).</summary>
    public const int ActorIdMaximum = 32;

    /// <summary>
    /// The namespace of a user id.
    /// The namespace is the part of the user id behind the `user:` prefix. A user id that carries
    /// no prefix has no namespace: the tower holds no such user id, so the empty namespace is
    /// returned and the caller decides what it means.
    /// </summary>
    /// <param name="userId">The identity of the user.</param>
    public static string OfUser(string userId)
    {
        if (!userId.StartsWith(UserPrefix, StringComparison.Ordinal)) return string.Empty;
        return userId[UserPrefix.Length..];
    }

    /// <summary>
    /// The namespace of the actors an actor owns.
    /// The namespace of an actor is its own namespace with the name of the actor appended, and
    /// the separator is a slash: a colon is already the separator of an identity, so it is not
    /// used here (design 4.2).
    /// </summary>
    /// <param name="actorId">The identity of the actor.</param>
    public static string OfActor(string actorId)
    {
        var namespace_ = OfActorIdentity(actorId);
        if (namespace_ is null) return string.Empty;
        var parts = namespace_.Split(':', 2);
        return parts[1];
    }

    /// <summary>
    /// The namespace of the identity of an actor, or null when the identity carries none.
    /// The form of the identity is `actor:{namespace}:{actor_id}`. The identity of the boss has
    /// no namespace: it is the one special form of the design 4.5, and it is the identity
    /// `actor:boss`.
    /// </summary>
    /// <param name="actorId">The identity of the actor.</param>
    public static string? OfActorIdentity(string actorId)
    {
        if (!actorId.StartsWith(ActorPrefix, StringComparison.Ordinal)) return null;
        var rest = actorId[ActorPrefix.Length..];
        if (!rest.Contains(':', StringComparison.Ordinal)) return null;
        return rest;
    }

    /// <summary>
    /// The complete identity of an actor inside a namespace.
    /// </summary>
    /// <param name="namespace_">The namespace of the owner.</param>
    /// <param name="actorId">The name of the actor inside the namespace.</param>
    public static string IdentityOf(string namespace_, string actorId) =>
        ActorPrefix + namespace_ + ":" + actorId;

    /// <summary>
    /// Whether a namespace is one the tower accepts.
    /// A namespace is a list of slugs, and a slug is `^[a-z0-9][a-z0-9_-]*$` (design 4.2).
    /// </summary>
    /// <param name="namespace_">The namespace.</param>
    public static bool IsValid(string namespace_)
    {
        if (namespace_.Length == 0) return false;
        foreach (var element in namespace_.Split(ElementSeparator))
        {
            if (!Slug().IsMatch(element)) return false;
        }
        return true;
    }

    /// <summary>
    /// Whether an actor id is one the tower accepts (TOWER-M2 design 4.1).
    /// The actor id is the identifier inside the namespace of the owner. It holds lowercase
    /// letters, digits, hyphens and underscores, and it is 1 to 32 characters long.
    /// </summary>
    /// <param name="actorId">The actor id.</param>
    public static bool IsValidActorId(string actorId)
    {
        var length = actorId.Length;
        if (length < ActorIdMinimum || length > ActorIdMaximum) return false;
        return Slug().IsMatch(actorId);
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Slug();
}
