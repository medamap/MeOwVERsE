namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// One request that addresses the front.
///
/// The front of the tower is the browser face of the tower, and it needs more of the request than
/// the API does: the cookies of the visitor carry the session and the display options, and the
/// body of a form carries the credential of a sign in.
///
/// The value holds no rule of the tower. It is the shape of the request the front controller
/// reads.
/// </summary>
public sealed class FrontRequest
{
    /// <summary>
    /// Creates the request.
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="path">The path of the request.</param>
    /// <param name="query">The query parameters of the request.</param>
    /// <param name="cookies">The cookies of the request, by name.</param>
    /// <param name="secure">Whether the request came in over HTTPS.</param>
    /// <param name="contentType">The media type of the body of the request.</param>
    /// <param name="body">The raw body of the request.</param>
    public FrontRequest(string method, string path, IReadOnlyDictionary<string, string> query,
        IReadOnlyDictionary<string, string>? cookies = null, bool secure = false,
        string contentType = "", string body = "")
    {
        Method = method;
        Path = path;
        Query = query;
        Cookies = cookies ?? new Dictionary<string, string>(StringComparer.Ordinal);
        Secure = secure;
        ContentType = contentType;
        Body = body;
    }

    /// <summary>The HTTP method of the request.</summary>
    public string Method { get; }

    /// <summary>The path of the request.</summary>
    public string Path { get; }

    /// <summary>The query parameters of the request.</summary>
    public IReadOnlyDictionary<string, string> Query { get; }

    /// <summary>The cookies of the request, by name.</summary>
    public IReadOnlyDictionary<string, string> Cookies { get; }

    /// <summary>Whether the request came in over HTTPS.</summary>
    public bool Secure { get; }

    /// <summary>The media type of the body of the request.</summary>
    public string ContentType { get; }

    /// <summary>The raw body of the request.</summary>
    public string Body { get; }

    /// <summary>
    /// The value of the authorization header without the scheme, or null when it is absent.
    /// </summary>
    public string? Bearer { get; init; }

    /// <summary>
    /// The value of a cookie of the request, or null when the request carries no such cookie.
    /// </summary>
    /// <param name="name">The name of the cookie.</param>
    public string? Cookie(string name) =>
        Cookies.TryGetValue(name, out var value) && value.Length > 0 ? value : null;

    /// <summary>
    /// The decoded form body, or null when the body is empty or is not a form.
    ///
    /// The body of a form is a list of name and value pairs, encoded as a query string. The
    /// password of a user travels in such a body.
    /// </summary>
    public IReadOnlyDictionary<string, string>? FormBody()
    {
        if (!ContentType.Contains("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        if (Body.Trim().Length == 0) return null;

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in Body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=', StringComparison.Ordinal);
            var name = separator < 0 ? pair : pair[..separator];
            var value = separator < 0 ? string.Empty : pair[(separator + 1)..];
            fields[Uri.UnescapeDataString(name.Replace('+', ' '))] =
                Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        return fields;
    }
}
