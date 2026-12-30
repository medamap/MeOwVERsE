namespace MeOwVERsE.Tower.Domain.Auth;

/// <summary>
/// The role of an actor, read out of its actor identity (spec 4.2, spec 9.3).
/// The actor identity of the tower has the form actor:{role}:{name}. The role is the second part
/// of it, so the tower can tell who may do what without a table of permissions: the permission
/// table of the spec 4.2 names the roles that may set the visibility and the roles that may
/// administer the tower.
/// The rules are the ones the spec 4.2 fixes:
/// - the publication flag and the visibility rules may be set by the boss and by the top audit
///   only,
/// - the registration and the revocation of the nodes may be done by the boss and by the top audit
///   only.
/// The details of the table that the spec does not fix (which role may move which state) stay
/// undecided, as the spec 13 item 6 says.
/// </summary>
public static class ActorRole
{
    /// <summary>The role of the boss. It takes the final decisions.</summary>
    public const string Boss = "boss";

    /// <summary>The role of the top auditor. It is the auditor of the whole repository.</summary>
    public const string TopAuditor = "top-auditor";

    /// <summary>The role of an auditor of a domain.</summary>
    public const string Auditor = "auditor";

    /// <summary>The role of an operator. It runs the work.</summary>
    public const string Operator = "operator";

    /// <summary>The role of a worker. It does the work.</summary>
    public const string Worker = "worker";

    /// <summary>The prefix of an actor identity.</summary>
    public const string Prefix = "actor:";

    /// <summary>
    /// The role of an actor identity, or null when the identity carries no role the tower knows.
    /// </summary>
    /// <param name="actorId">The actor identity.</param>
    public static string? Of(string actorId)
    {
        if (!actorId.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var rest = actorId[Prefix.Length..];
        var separator = rest.IndexOf(':', StringComparison.Ordinal);
        var role = separator < 0 ? rest : rest[..separator];
        return role switch
        {
            Boss => Boss,
            Auditor => Auditor,
            Operator => Operator,
            Worker => Worker,
            "top-auditor" or "top_auditor" => TopAuditor,
            _ => null
        };
    }

    /// <summary>
    /// Whether the actor may set the visibility (spec 4.2 and 9.3).
    /// </summary>
    /// <param name="actorId">The actor identity.</param>
    public static bool MaySetVisibility(string actorId)
    {
        var role = Of(actorId);
        return role == Boss || role == TopAuditor;
    }

    /// <summary>
    /// Whether the actor may administer the tower (spec 4.2 and 5.3).
    /// </summary>
    /// <param name="actorId">The actor identity.</param>
    public static bool MayAdminister(string actorId) => MaySetVisibility(actorId);
}
