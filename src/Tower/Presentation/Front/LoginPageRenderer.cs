using System.Text;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The renderer of the page of the sign in of the front.
///
/// The page is the way a human enters the front of a repository from a browser. It is drawn in
/// the same language as the view of a repository (the style sheet of the theme in charge), so
/// that the sign in and the view it opens are one design.
///
/// The renderer holds no rule of the tower. It draws a form, and it is told whether the last
/// attempt failed so that it can say so. The credential check itself belongs to the
/// authentication service of the front.
/// </summary>
public sealed class LoginPageRenderer
{
    /// <summary>The message the page shows when the user name or the password is wrong.</summary>
    public const string ErrorMessage = "ユーザー名またはパスワードが違います";

    /// <summary>The name of the renderer, for the answers of the front.</summary>
    public const string Name = "story-login";

    private readonly FrontThemes _themes;
    private readonly FrontOptionsPanel _panel;

    /// <summary>
    /// Creates the renderer.
    /// </summary>
    /// <param name="themes">The registry of the themes. When it is null the registry next to the
    /// class is used.</param>
    /// <param name="panel">The panel of the display options.</param>
    public LoginPageRenderer(FrontThemes? themes = null, FrontOptionsPanel? panel = null)
    {
        _themes = themes ?? new FrontThemes();
        _panel = panel ?? new FrontOptionsPanel();
    }

    /// <summary>
    /// Renders the page of the sign in.
    ///
    /// The page of the sign in never refreshes itself: a refresh would throw the half written
    /// password of the visitor away.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="failed">Whether the last attempt failed.</param>
    /// <param name="context">The context of the rendering.</param>
    /// <returns>The document.</returns>
    public string Render(string repository, bool failed = false, FrontRenderContext? context = null)
    {
        var fullName = repository + FrontRoute.RepositorySuffix;
        var action = "/" + fullName + "/login";
        context ??= FrontRenderContext.Defaults(action);
        var theme = _themes.Find(context.Options.Theme);

        var lines = new List<string>();
        lines.Add("<!DOCTYPE html>");
        lines.Add("<html lang=\"ja\" data-theme=\"" + Escape(theme.Slug) + "\">");
        lines.Add("<head>");
        lines.Add("<meta charset=\"utf-8\">");
        lines.Add("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        lines.Add("<title>サインイン · " + Escape(fullName) + "</title>");
        lines.Add("<style>" + FrontStyles.SheetWithOptions(theme, context.Options) + "</style>");
        lines.Add("</head>");
        lines.Add("<body>");
        lines.Add("<div class=\"page page-narrow\">");
        lines.AddRange(HeaderBand(repository, context.Viewer));

        lines.Add("<section class=\"form-card\">");
        if (failed)
        {
            lines.Add("<p class=\"form-error\" role=\"alert\">" + Escape(ErrorMessage) + "</p>");
        }
        lines.Add("<form method=\"post\" action=\"" + Escape(action) + "\">");
        lines.Add("<div class=\"form-field\">");
        lines.Add("<label class=\"form-label\" for=\"user_name\">ユーザー名</label>");
        lines.Add("<input class=\"form-input\" type=\"text\" id=\"user_name\" name=\"user_name\""
            + " autocomplete=\"username\" autocapitalize=\"none\" spellcheck=\"false\" required>");
        lines.Add("</div>");
        lines.Add("<div class=\"form-field\">");
        lines.Add("<label class=\"form-label\" for=\"password\">パスワード</label>");
        lines.Add("<input class=\"form-input\" type=\"password\" id=\"password\" name=\"password\""
            + " autocomplete=\"current-password\" required>");
        lines.Add("</div>");
        lines.Add("<button class=\"form-submit\" type=\"submit\">サインイン</button>");
        lines.Add("</form>");
        lines.Add("<p class=\"form-note\">公開ビューはサインインなしでそのまま読めます。</p>");
        lines.Add("</section>");

        lines.AddRange(_panel.Render(_themes, context.Options, context.Action));

        if (context.ShowsBanner())
        {
            lines.AddRange(_panel.ConsentBanner(context.Action));
        }

        lines.AddRange(FooterBand(repository));

        lines.Add("</div>");
        lines.Add("</body>");
        lines.Add("</html>");

        var builder = new StringBuilder();
        foreach (var line in lines) builder.Append(line).Append('\n');
        return builder.ToString();
    }

    /// <summary>
    /// The header band of the page.
    ///
    /// The band of the page of the sign in is the band of the front: the logo is a link to the top
    /// of the repository, and the account of the visitor is drawn from the credential of the
    /// request. An anonymous visitor sees the sign in, a signed in one sees the sign out and the
    /// avatar.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="viewer">The viewer of the page, or null when the visitor is anonymous.</param>
    private static IReadOnlyList<string> HeaderBand(string repository, FrontViewer? viewer)
    {
        var fullName = repository + FrontRoute.RepositorySuffix;
        var lines = new List<string>();
        lines.Add("<header class=\"header\">");
        lines.Add("<div class=\"header-main\">");
        lines.AddRange(FrontHeader.Logo(repository));
        lines.Add("<div class=\"header-text\">");
        lines.Add("<h1 class=\"header-title\">" + Escape(fullName) + "</h1>");
        lines.Add("</div>");
        lines.AddRange(FrontHeader.Account(repository, viewer));
        lines.Add("</div>");
        lines.Add("<p class=\"header-subtitle\">サインインすると認証ビュー（全量）が見えます。</p>");
        lines.Add("<div class=\"header-rule\"></div>");
        lines.Add("</header>");
        return lines;
    }

    /// <summary>
    /// The header band of the picker of the repositories.
    /// </summary>
    private static IReadOnlyList<string> PickerHeaderBand() => new[]
    {
        "<header class=\"header\">",
        "<div class=\"header-main\">",
        "<div class=\"header-logo\">" + FrontLogo.Markup(string.Empty) + "</div>",
        "<div class=\"header-text\">",
        "<h1 class=\"header-title\">MeOwVERsE Tower</h1>",
        "</div>",
        "</div>",
        "<p class=\"header-subtitle\">サインインするリポジトリを選んでください。</p>",
        "<div class=\"header-rule\"></div>",
        "</header>"
    };

    /// <summary>
    /// The footer band of the page.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    private static IReadOnlyList<string> FooterBand(string repository)
    {
        var fullName = repository.Length == 0 ? string.Empty : repository + FrontRoute.RepositorySuffix;
        return new[]
        {
            "<footer class=\"footer\">",
            "<p class=\"footer-line\"><span class=\"footer-brand\">MeOwVERsE Tower</span>"
                + (fullName.Length == 0
                    ? string.Empty
                    : "<span class=\"footer-repository\">" + Escape(fullName) + "</span>")
                + "</p>",
            "</footer>"
        };
    }

    /// <summary>
    /// Renders the page that lists the repositories of the tower, for the root path of the sign
    /// in.
    ///
    /// The page is minimal on purpose: it only has to tell which repositories there are and where
    /// the sign in of each one is.
    /// </summary>
    /// <param name="repositories">The names of the repositories, without the .mewmew suffix.</param>
    /// <param name="context">The context of the rendering.</param>
    /// <returns>The document.</returns>
    public string RenderPicker(IReadOnlyList<string> repositories, FrontRenderContext? context = null)
    {
        context ??= FrontRenderContext.Defaults("/login");
        var theme = _themes.Find(context.Options.Theme);

        var lines = new List<string>();
        lines.Add("<!DOCTYPE html>");
        lines.Add("<html lang=\"ja\" data-theme=\"" + Escape(theme.Slug) + "\">");
        lines.Add("<head>");
        lines.Add("<meta charset=\"utf-8\">");
        lines.Add("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        lines.Add("<title>サインイン · MeOwVERsE Tower</title>");
        lines.Add("<style>" + FrontStyles.SheetWithOptions(theme, context.Options) + "</style>");
        lines.Add("</head>");
        lines.Add("<body>");
        lines.Add("<div class=\"page page-narrow\">");
        lines.AddRange(PickerHeaderBand());

        lines.Add("<section class=\"form-card\">");
        lines.Add("<ul class=\"picker\">");
        foreach (var repository in repositories)
        {
            var fullName = repository + FrontRoute.RepositorySuffix;
            lines.Add("<li class=\"picker-item\">");
            lines.Add("<a class=\"picker-link\" href=\"/" + Escape(fullName) + "/login\">"
                + Escape(fullName) + "</a>");
            lines.Add("</li>");
        }
        lines.Add("</ul>");
        lines.Add("</section>");

        lines.AddRange(_panel.Render(_themes, context.Options, context.Action));

        if (context.ShowsBanner())
        {
            lines.AddRange(_panel.ConsentBanner(context.Action));
        }

        lines.AddRange(FooterBand(string.Empty));

        lines.Add("</div>");
        lines.Add("</body>");
        lines.Add("</html>");

        var builder = new StringBuilder();
        foreach (var line in lines) builder.Append(line).Append('\n');
        return builder.ToString();
    }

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
