using MeOwVERsE.Tower.Domain.Front;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Infrastructure.Front;

/// <summary>
/// The local account provider of the front authentication (spec 5.5).
/// The provider is the first implementation of the authentication provider boundary. It reads the
/// accounts out of the tower database and resolves the sessions of the front.
/// The provider is replaceable. When a company deploys the tower, an OIDC, SAML or LDAP provider
/// takes its place, and the tower still holds no password: the boundary is the interface
/// IFrontAuthProvider, and this class is one implementation of it.
/// The credential the provider understands is the token of a session. The front opens a session
/// with the sign in operation of the front and presents the token of the session afterwards, in
/// the authorization header. The session belongs to the provider, so the tower holds no session
/// handling of its own and a provider that delegates to an identity provider of a company keeps
/// its sessions there.
/// </summary>
public sealed class LocalAccountProvider : IFrontAuthProvider
{
    /// <summary>The number of seconds a session stays valid.</summary>
    public const int SessionSeconds = 43200;

    private readonly LocalAccountStore _store;
    private readonly IClock _clock;

    /// <summary>
    /// Creates the provider.
    /// </summary>
    /// <param name="store">The store of the accounts and the sessions.</param>
    /// <param name="clock">The clock of the tower.</param>
    public LocalAccountProvider(LocalAccountStore store, IClock clock)
    {
        _store = store;
        _clock = clock;
    }

    /// <summary>The name of the provider.</summary>
    public string Name() => "local";

    /// <summary>
    /// Resolves the user behind a session token.
    /// </summary>
    /// <param name="credential">The token of the session.</param>
    public FrontUser? Authenticate(string? credential)
    {
        if (credential is null || credential.Trim().Length == 0) return null;
        var userId = _store.UserOfSession(credential.Trim(), _clock.Now());
        if (userId is null) return null;
        foreach (var account in _store.All().Values)
        {
            if (account.UserId != userId) continue;
            return new FrontUser(account.UserId, account.DisplayName, account.Role, account.DomainIds);
        }
        return null;
    }

    /// <summary>
    /// Signs a user in and opens a session for it.
    /// The operation returns null when the user name or the password is wrong. It is the only
    /// place the password of a user is handled, and it does not keep it.
    /// </summary>
    /// <param name="userName">The name the user logs in with.</param>
    /// <param name="password">The password of the user.</param>
    public FrontSignIn? SignIn(string userName, string password)
    {
        var account = _store.Find(userName);
        if (account is null)
        {
            // A comparison still runs, so that a missing user name and a wrong password take the
            // same time.
            var decoy = new LocalAccount(string.Empty, string.Empty, LocalAccount.HashPassword(string.Empty),
                string.Empty, FrontUser.RoleViewer);
            decoy.Matches(password);
            return null;
        }
        if (!account.Matches(password)) return null;
        return new FrontSignIn(_store.OpenSession(account.UserId, _clock.Now(), SessionSeconds));
    }
}
