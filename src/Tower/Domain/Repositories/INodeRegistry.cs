using MeOwVERsE.Tower.Domain.Auth;

namespace MeOwVERsE.Tower.Domain.Repositories;

/// <summary>
/// The registry of the nodes of the tower (spec 5.3).
/// The boss or the top audit registers a node and revokes it. The registry is also the place
/// where the last seen instant of a node is kept (spec 5.4).
/// </summary>
public interface INodeRegistry
{
    /// <summary>The node with the given identity, or null when it is not registered.</summary>
    Node? Find(string nodeId);

    /// <summary>The node that speaks for the given actor, or null when it is not registered.</summary>
    Node? FindByActor(string actorId);

    /// <summary>Registers a node.</summary>
    Node Register(string nodeId, string actorId, string machine, IReadOnlyList<string> scopeDomainIds,
        DateTimeOffset now);

    /// <summary>Revokes a node. The revocation takes effect at once.</summary>
    void Revoke(string nodeId, DateTimeOffset now);

    /// <summary>Records that the node was seen at the given instant.</summary>
    void Touch(string nodeId, DateTimeOffset now);

    /// <summary>Every node the registry holds.</summary>
    IReadOnlyList<Node> All();
}
