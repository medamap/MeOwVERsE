namespace MeOwVERsE.Tower.Domain.Auth;

/// <summary>
/// A node of the tower (spec 5.3).
/// A node is the unit of an actor plus a machine or a cloud. The boss or the top audit registers
/// it, the tower issues the token once and the revocation takes effect at once for that node.
/// </summary>
public sealed class Node
{
    public const string StateActive = "active";
    public const string StateRevoked = "revoked";

    /// <summary>
    /// Creates a node.
    /// </summary>
    /// <param name="nodeId">The identity of the node.</param>
    /// <param name="actorId">The actor the node speaks for.</param>
    /// <param name="machine">The name of the machine or the cloud.</param>
    /// <param name="scopeDomainIds">The scope of the node. It may be narrower than the scope of
    /// the repository (domain design 1.2).</param>
    /// <param name="state">The state of the node.</param>
    /// <param name="lastSeen">The instant the node was seen last.</param>
    public Node(string nodeId, string actorId, string machine, IReadOnlyList<string> scopeDomainIds,
        string state = StateActive, DateTimeOffset? lastSeen = null)
    {
        NodeId = nodeId;
        ActorId = actorId;
        Machine = machine;
        ScopeDomainIds = scopeDomainIds;
        State = state;
        LastSeen = lastSeen;
    }

    /// <summary>The identity of the node.</summary>
    public string NodeId { get; }

    /// <summary>The actor the node speaks for.</summary>
    public string ActorId { get; }

    /// <summary>The name of the machine or the cloud.</summary>
    public string Machine { get; }

    /// <summary>The scope of the node.</summary>
    public IReadOnlyList<string> ScopeDomainIds { get; }

    /// <summary>The state of the node.</summary>
    public string State { get; }

    /// <summary>The instant the node was seen last.</summary>
    public DateTimeOffset? LastSeen { get; }

    /// <summary>Whether the node may use the tower.</summary>
    public bool IsActive() => State == StateActive;
}
