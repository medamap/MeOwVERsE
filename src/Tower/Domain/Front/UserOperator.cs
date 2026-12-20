using MeOwVERsE.Tower.Domain.Auth;

namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The caller of the operations on the users (TOWER-M2 design 8.3).
/// The operations on the users open with two kinds of credential, and the two are not mixed
/// (design 8.3):
/// - the session of a human user. The caller is the user the session belongs to, and the role of
///   the user decides what the caller may do.
/// - the token of an actor of the machine plane. The caller is the actor the token speaks for.
///   An actor token carries no role, so only a boss actor may administer the tower
///   (`ActorRole.MayAdminister()`).
/// The two are tried in turn and the one that went through is recorded. The permission itself is
/// always decided by the role of the front account: a boss session and a boss actor token are
/// treated the same way (design 3.3.1 and 8.3).
/// </summary>
public sealed class UserOperator
{
    /// <summary>The plane of a caller whose credential is the session of a human user.</summary>
    public const string PlaneFront = "front";

    /// <summary>The plane of a caller whose credential is the token of an actor.</summary>
    public const string PlaneActor = "actor";

    private UserOperator(string plane, FrontUser? user, string actorId)
    {
        Plane = plane;
        User = user;
        ActorId = actorId;
    }

    /// <summary>The plane of the caller. It is one of the PLANE_* constants.</summary>
    public string Plane { get; }

    /// <summary>
    /// The user the session belongs to, or null when the caller is an actor.
    /// </summary>
    public FrontUser? User { get; }

    /// <summary>
    /// The identity of the actor the token speaks for, or an empty string when the caller is a
    /// human user.
    /// </summary>
    public string ActorId { get; }

    /// <summary>
    /// The caller whose credential is the session of a human user.
    /// </summary>
    /// <param name="user">The user the session belongs to.</param>
    public static UserOperator OfUser(FrontUser user) => new(PlaneFront, user, string.Empty);

    /// <summary>
    /// The caller whose credential is the token of an actor.
    /// </summary>
    /// <param name="actorId">The identity of the actor the token speaks for.</param>
    public static UserOperator OfActor(string actorId) => new(PlaneActor, null, actorId);

    /// <summary>
    /// The identity of the user behind the caller.
    /// The identity is empty when the caller is an actor: an actor token carries no user id.
    /// </summary>
    public string UserId() => User?.UserId ?? string.Empty;

    /// <summary>
    /// The role of the caller.
    /// The role of an actor caller is read out of its actor identity. An actor that is not a boss
    /// actor carries no role that may administer the tower, so the role of the caller is the one
    /// the actor identity names.
    /// </summary>
    public string Role()
    {
        if (User is not null) return User.Role;
        return ActorRole.Of(ActorId) ?? string.Empty;
    }

    /// <summary>
    /// Whether the caller may register and administer the users (design 3.5).
    /// A human caller may do it when its role is `boss`. An actor caller may do it when it is a
    /// boss actor, which is the existing rule of `ActorRole.MayAdminister()` (design 8.3).
    /// </summary>
    public bool MayAdministerUsers()
    {
        if (User is not null) return User.IsAdministrator();
        return ActorRole.MayAdminister(ActorId);
    }
}
