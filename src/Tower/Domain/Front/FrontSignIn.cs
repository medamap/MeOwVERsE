namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The outcome of a sign in of a human front user (spec 5.5).
/// The outcome is either a session the provider opened, or a place the user has to go to sign in
/// with an identity provider of a company. The front answers accordingly.
/// The outcome holds no password. It holds the token of the session, or the address of the
/// identity provider, and the provider decides which of the two it is.
/// </summary>
public sealed class FrontSignIn
{
    /// <summary>
    /// Creates an outcome.
    /// </summary>
    /// <param name="token">The token of the session the provider opened.</param>
    /// <param name="redirectTo">The address of the identity provider the user has to go to, when the
    /// provider delegates the sign in.</param>
    public FrontSignIn(string? token = null, string? redirectTo = null)
    {
        Token = token;
        RedirectTo = redirectTo;
    }

    /// <summary>The token of the session the provider opened.</summary>
    public string? Token { get; }

    /// <summary>The address of the identity provider the user has to go to.</summary>
    public string? RedirectTo { get; }

    /// <summary>Whether the provider opened a session.</summary>
    public bool HasSession() => Token is not null;

    /// <summary>Whether the provider delegated the sign in to an identity provider.</summary>
    public bool HasRedirect() => RedirectTo is not null;
}
