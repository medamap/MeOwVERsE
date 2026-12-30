namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The cookie of the session of the human front user.
///
/// The cookie carries the token of the session of the authentication provider. It is the browser
/// way of presenting the credential that the API clients present in the authorization header.
///
/// The cookie is:
///
/// - HttpOnly, so that a script of the page cannot read it,
/// - SameSite=Lax, so that it does not travel with a request that comes from another site,
/// - Secure when the request came in over HTTPS, so that it does not travel in the clear,
/// - bound to the whole site with Path=/, because the front of a repository lives below the root
///   of the tower and the domain views of the same repository have to be reachable with it.
///
/// The class holds the rules of the cookie and nothing else: the token itself comes from the
/// authentication provider, and the tower keeps only its hash.
/// </summary>
public static class FrontSessionCookie
{
    /// <summary>The name of the cookie of the session of the front.</summary>
    public const string Name = "mewmew_front_session";

    /// <summary>The number of seconds a session of the front stays valid.</summary>
    public const int MaxAge = 43200;

    /// <summary>
    /// The value of the Set-Cookie header that opens a session.
    /// </summary>
    /// <param name="token">The token of the session.</param>
    /// <param name="secure">Whether the request came in over HTTPS.</param>
    public static string Open(string token, bool secure) =>
        Name + "=" + Uri.EscapeDataString(token)
        + "; Path=/"
        + "; Max-Age=" + MaxAge
        + "; HttpOnly"
        + "; SameSite=Lax"
        + (secure ? "; Secure" : string.Empty);

    /// <summary>
    /// The value of the Set-Cookie header that clears a session.
    ///
    /// The cookie is expired at once, so that the browser drops it. The attributes are the ones
    /// of the cookie that opened the session: a browser only removes a cookie when the attributes
    /// of the removal match the ones of the cookie.
    /// </summary>
    /// <param name="secure">Whether the request came in over HTTPS.</param>
    public static string Clear(bool secure) =>
        Name + "="
        + "; Path=/"
        + "; Max-Age=0"
        + "; Expires=Thu, 01 Jan 1970 00:00:00 GMT"
        + "; HttpOnly"
        + "; SameSite=Lax"
        + (secure ? "; Secure" : string.Empty);
}
