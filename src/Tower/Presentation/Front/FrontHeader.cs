namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The header of the front of the tower (TOWER-8-HEADER).
///
/// The header is the same band on every HTML page of the front. It holds three things:
///
/// - the logo of the tower at the left, wrapped in a link to the top of the repository, so that a
///   click on the logo always comes home,
/// - the account of the visitor at the right: a "sign in" link for an anonymous visitor, and a
///   "sign out" link together with the round avatar of the viewer for a signed in one,
/// - the title of the repository and the shape of it, which the renderers add around this band.
///
/// The class holds the markup and the addresses of the header. It holds no rule of the tower: the
/// viewer is told to it, and it draws what it is told.
///
/// The sign out uses the route the controller implements (a GET on the segment `logout` of the
/// repository), and the sign in uses the route of the page of the sign in of the same repository.
/// Neither address is invented here: the segments are the ones of the controller.
/// </summary>
public static class FrontHeader
{
    /// <summary>The segment of the route of the page of the sign in.</summary>
    public const string LoginSegment = "login";

    /// <summary>The segment of the route of the sign out.</summary>
    public const string LogoutSegment = "logout";

    /// <summary>The Japanese label of the link of the sign in.</summary>
    public const string SignInLabel = "サインイン";

    /// <summary>The Japanese label of the link of the sign out.</summary>
    public const string SignOutLabel = "サインアウト";

    /// <summary>
    /// The name of the sign in, in English.
    ///
    /// The front speaks Japanese, and the label of the link does too. The name in English is the
    /// accessible name of the link, so that a reader of the markup may tell the two links of the
    /// account apart whatever language the page is drawn in.
    /// </summary>
    public const string SignInName = "Sign in";

    /// <summary>
    /// The name of the sign out, in English.
    /// </summary>
    public const string SignOutName = "Sign out";

    /// <summary>
    /// The markup of the band of the account of the visitor.
    ///
    /// An anonymous visitor sees the sign in alone. A signed in visitor sees the sign out and the
    /// avatar, which carries the initial of the viewer.
    ///
    /// The avatar is a circle with the letter of the viewer in it. The markup keeps the letter in
    /// an element of its own, so that a later ticket, which gives the accounts an image, may put
    /// an image there without the header being restructured.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="viewer">The viewer of the page, or null when the visitor is anonymous.</param>
    public static IReadOnlyList<string> Account(string repository, FrontViewer? viewer)
    {
        var lines = new List<string>();
        lines.Add("<div class=\"header-account\">");
        if (viewer is null)
        {
            lines.Add("<a class=\"header-signin\" data-account=\"sign-in\""
                + " aria-label=\"" + Escape(SignInName) + "\""
                + " href=\"" + Escape(LoginUrl(repository)) + "\">"
                + Escape(SignInLabel) + "</a>");
        }
        else
        {
            lines.Add("<a class=\"header-signout\" data-account=\"sign-out\""
                + " aria-label=\"" + Escape(SignOutName) + "\""
                + " href=\"" + Escape(LogoutUrl(repository)) + "\">"
                + Escape(SignOutLabel) + "</a>");
            lines.AddRange(Avatar(repository, viewer));
        }
        lines.Add("</div>");
        return lines;
    }

    /// <summary>
    /// The markup of the avatar of the viewer.
    ///
    /// The avatar is the round icon at the top right of the front. A viewer that has an icon
    /// sees the image of it (TOWER-M2 design 5.4 and 5.6); a viewer that has none sees the first
    /// character of the name of the viewer in the circle.
    ///
    /// The two are never drawn at the same time: the image replaces the letter, and the letter
    /// replaces the image. The image covers the circle, and the letter is the fallback of the
    /// circle (design 5.6).
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="viewer">The viewer of the page.</param>
    private static IReadOnlyList<string> Avatar(string repository, FrontViewer viewer)
    {
        var lines = new List<string>();
        lines.Add("<span class=\"header-avatar\" data-avatar=\"viewer\""
            + " aria-hidden=\"true\">");

        var iconId = viewer.IconId;
        if (!string.IsNullOrEmpty(iconId))
        {
            lines.Add(FrontIconAsset.Markup(repository, iconId));
        }
        else
        {
            lines.Add("<span class=\"header-avatar-letter\">"
                + Escape(viewer.Initial()) + "</span>");
        }

        lines.Add("</span>");
        return lines;
    }

    /// <summary>
    /// The markup of the logo of the tower, wrapped in a link to the top of the repository.
    ///
    /// A click on the logo returns to the top page of the repository.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    public static IReadOnlyList<string> Logo(string repository) => new[]
    {
        "<div class=\"header-logo\">",
        "<a class=\"header-logo-link\" data-logo=\"home\" href=\"" + Escape(TopUrl(repository)) + "\">"
            + FrontLogo.Markup(repository) + "</a>",
        "</div>"
    };

    /// <summary>
    /// The address of the top of the repository.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    public static string TopUrl(string repository) => "/" + repository + FrontRoute.RepositorySuffix;

    /// <summary>
    /// The address of the page of the sign in of the repository.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    public static string LoginUrl(string repository) =>
        TopUrl(repository) + "/" + LoginSegment;

    /// <summary>
    /// The address of the sign out of the repository.
    ///
    /// The route is the one the controller implements: a GET on the segment `logout` of the
    /// repository.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    public static string LogoutUrl(string repository) =>
        TopUrl(repository) + "/" + LogoutSegment;

    /// <summary>
    /// Escapes a text for the HTML document.
    /// </summary>
    private static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&#39;", StringComparison.Ordinal);
}
