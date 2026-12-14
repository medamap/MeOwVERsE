using MeOwVERsE.Tower.Domain.Auth;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Application.Registry;

/// <summary>
/// The registration of the nodes (spec 5.3).
/// The registration and the revocation are operations of the boss and the top audit. The tower
/// issues the token once: the value reaches the receiver only, and the tower keeps the hash.
/// The scope of a node may be narrower than the scope of the repository (domain design 1.2). A
/// worker node for example holds only the domain it is responsible for.
/// </summary>
public sealed class NodeRegistrationService
{
    private readonly INodeRegistry _nodes;
    private readonly ITokenRegistry _tokens;
    private readonly IClock _clock;

    /// <summary>Creates the service.</summary>
    public NodeRegistrationService(INodeRegistry nodes, ITokenRegistry tokens, IClock clock)
    {
        _nodes = nodes;
        _tokens = tokens;
        _clock = clock;
    }

    /// <summary>
    /// Registers a node and issues its actor token.
    /// </summary>
    /// <param name="nodeId">The identity of the node.</param>
    /// <param name="actorId">The actor the node speaks for.</param>
    /// <param name="machine">The name of the machine or the cloud.</param>
    /// <param name="scopeDomainIds">The scope of the node.</param>
    /// <returns>The node and the token value. The value is returned once and is never stored.</returns>
    public (Node Node, string Token) Register(string nodeId, string actorId, string machine,
        IReadOnlyList<string> scopeDomainIds)
    {
        var node = _nodes.Register(nodeId, actorId, machine, scopeDomainIds, _clock.Now());
        var issued = _tokens.Issue(actorId, nodeId, _clock.Now());
        return (node, issued.Value);
    }

    /// <summary>
    /// Revokes a node. The revocation takes effect at once (spec 5.3).
    /// </summary>
    public void Revoke(string nodeId)
    {
        _nodes.Revoke(nodeId, _clock.Now());
        _tokens.RevokeNode(nodeId, _clock.Now());
    }

    /// <summary>Every node the tower knows, with the last seen instant.</summary>
    public IReadOnlyList<Node> List() => _nodes.All();
}
