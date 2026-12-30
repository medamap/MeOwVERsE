using MeOwVERsE.Tower.Domain.Auth;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Application.Auth;

/// <summary>
/// The authentication of a request (spec 5).
/// The actor token is an opaque 256 bit value. The tower keeps only its SHA-256 hash, so the
/// lookup is by hash. A token that is missing, unknown, expired or revoked is refused.
/// The authentication of the human front and the authentication of the node are two separate
/// planes and are not mixed (spec 5.5). This service handles the node plane only.
/// </summary>
public sealed class AuthenticationService
{
    private readonly ITokenRegistry _tokens;
    private readonly INodeRegistry _nodes;
    private readonly IClock _clock;

    /// <summary>
    /// Creates the service.
    /// </summary>
    public AuthenticationService(ITokenRegistry tokens, INodeRegistry nodes, IClock clock)
    {
        _tokens = tokens;
        _nodes = nodes;
        _clock = clock;
    }

    /// <summary>
    /// Authenticates the caller of a request.
    /// </summary>
    /// <param name="bearer">The value of the authorization header, without the scheme.</param>
    /// <exception cref="AuthenticationException">When the token is missing or not usable.</exception>
    public AuthenticatedCaller Authenticate(string? bearer)
    {
        if (bearer is null || bearer.Trim() == string.Empty)
            throw new AuthenticationException("The actor token is missing.");

        var token = _tokens.FindByValue(bearer.Trim());
        if (token is null)
            throw new AuthenticationException("The actor token is unknown.");
        if (!token.IsUsableAt(_clock.Now()))
            throw new AuthenticationException("The actor token is expired or revoked.");

        var node = _nodes.Find(token.NodeId);
        if (node is null)
            throw new AuthenticationException("The node of the actor token is not registered.");
        if (!node.IsActive())
            throw new AuthenticationException("The node of the actor token is revoked.");

        // The last seen instant of the node is the survival signal of the tower. There is no
        // dedicated heartbeat traffic (spec 5.4).
        _nodes.Touch(node.NodeId, _clock.Now());

        return new AuthenticatedCaller(node.NodeId, node.ActorId, node.ScopeDomainIds);
    }
}

/// <summary>The request could not be authenticated.</summary>
public sealed class AuthenticationException : Exception
{
    /// <summary>Creates the exception.</summary>
    public AuthenticationException(string message) : base(message)
    {
    }
}
