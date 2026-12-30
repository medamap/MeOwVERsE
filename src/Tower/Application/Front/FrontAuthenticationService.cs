using MeOwVERsE.Tower.Domain.Front;

namespace MeOwVERsE.Tower.Application.Front;

/// <summary>
/// The authentication of the human front users (spec 5.5).
/// The service asks the provider who the user is and it holds the result. It holds no credential
/// of its own: the tower keeps no password, and the provider decides how a user proves who they
/// are.
/// The machine plane is not affected. The actor tokens of the nodes keep their own authentication
/// path (spec 5.1), so a token that a node presents never authenticates a human front user and a
/// front session never authorises a node.
/// </summary>
public sealed class FrontAuthenticationService
{
    private readonly IFrontAuthProvider _provider;

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="provider">The provider the credential is handed to.</param>
    public FrontAuthenticationService(IFrontAuthProvider provider)
    {
        _provider = provider;
    }

    /// <summary>
    /// Resolves the user behind a credential.
    /// </summary>
    /// <param name="credential">The credential of the request, as the provider understands it.</param>
    /// <returns>The identity of the user, or null when the request is anonymous.</returns>
    public FrontUser? Authenticate(string? credential)
    {
        if (credential is null || credential.Trim().Length == 0) return null;
        return _provider.Authenticate(credential);
    }

    /// <summary>
    /// The name of the provider in charge.
    /// </summary>
    public string ProviderName() => _provider.Name();

    /// <summary>
    /// Opens a session of a user that presents a user name and a password.
    /// The operation belongs to the provider, because the session belongs to the provider. A
    /// provider that delegates to an identity provider of a company answers with a redirect
    /// instead, and the front follows it (spec 5.5).
    /// </summary>
    /// <param name="userName">The name the user logs in with.</param>
    /// <param name="password">The password of the user.</param>
    /// <returns>The outcome of the sign in, or null when the sign in failed.</returns>
    public FrontSignIn? SignIn(string userName, string password) => _provider.SignIn(userName, password);
}
