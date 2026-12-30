namespace MeOwVERsE.Tower.Domain.Auth;

/// <summary>
/// The authenticated caller of a request.
/// The caller is a node that speaks for an actor. The scope of the node decides which domains the
/// caller may read and write (spec 5.2, domain design 1.2).
/// </summary>
public sealed class AuthenticatedCaller
{
    /// <summary>
    /// Creates a caller.
    /// </summary>
    /// <param name="nodeId">The node the request comes from.</param>
    /// <param name="actorId">The actor the node speaks for.</param>
    /// <param name="scopeDomainIds">The scope of the node.</param>
    public AuthenticatedCaller(string nodeId, string actorId, IReadOnlyList<string> scopeDomainIds)
    {
        NodeId = nodeId;
        ActorId = actorId;
        ScopeDomainIds = scopeDomainIds;
    }

    /// <summary>The node the request comes from.</summary>
    public string NodeId { get; }

    /// <summary>The actor the node speaks for.</summary>
    public string ActorId { get; }

    /// <summary>The scope of the node.</summary>
    public IReadOnlyList<string> ScopeDomainIds { get; }
}
