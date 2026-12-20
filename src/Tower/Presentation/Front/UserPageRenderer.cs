using System.Text;
using MeOwVERsE.Tower.Domain.Front;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The renderer of the page of a user of the front (TOWER-M2-3A).
///
/// The page shows the profile of one user of the front: the user name, the display name and the
/// role. It is the page of the own account (`/me`) and the page of another account that the boss
/// reads (`/users/{user_name}`); the two are the same document, because the shape of the profile
/// is the same for both.
///
/// The page is drawn in the same language as the view of a repository (the style sheet of the
/// theme in charge), so that the profile and the view it belongs to are one design. The page holds
/// no rule of the tower: it draws what it is handed.
/// </summary>
public sealed class UserPageRenderer
{
    /// <summary>The name of the renderer, for the answers of the front.</summary>
    public const string Name = "story-user";

    private readonly FrontThemes _themes;
    private readonly FrontOptionsPanel _panel;

    /// <summary>
    /// Creates the renderer.
    /// </summary>
    /// <param name="themes">The registry of the themes. When it is null the registry next to the
    /// class is used.</param>
    /// <param name="panel">The panel of the display options.</param>
    public UserPageRenderer(FrontThemes? themes = null, FrontOptionsPanel? panel = null)
    {
        _themes = themes ?? new FrontThemes();
        _panel = panel ?? new FrontOptionsPanel();
    }

    /// <summary>
    /// Renders the page of one user of the front.
    ///
    /// The page never refreshes itself: a profile does not change by itself, and a refresh would
    /// only throw the reading of the visitor away.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="user">The profile of the user the page shows.</param>
    /// <param name="actors">The actors the account owns (TOWER-M2-4D). The list is empty until the
    /// actor profiles are wired (TOWER-M2-6D).</param>
    /// <param name="context">The context of the rendering.</param>
    /// <returns>The document.</returns>
    public string Render(string repository, UserSummary user,
        IReadOnlyList<UserActor>? actors = null, FrontRenderContext? context = null)
    {
        var fullName = repository + FrontRoute.RepositorySuffix;
        context ??= FrontRenderContext.Defaults("/" + fullName + "/me");
        var theme = _themes.Find(context.Options.Theme);

        var lines = new List<string>();
        lines.Add("<!DOCTYPE html>");
        lines.Add("<html lang=\"ja\" data-theme=\"" + Escape(theme.Slug) + "\">");
        lines.Add("<head>");
        lines.Add("<meta charset=\"utf-8\">");
        lines.Add("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        lines.Add("<title>" + Escape(user.UserName) + " · " + Escape(fullName) + "</title>");
        lines.Add("<style>" + FrontStyles.SheetWithOptions(theme, context.Options) + "</style>");
        lines.Add("</head>");
        lines.Add("<body>");
        lines.Add("<div class=\"page page-narrow\">");
        lines.AddRange(HeaderBand(repository, context.Viewer));

        lines.Add("<section class=\"section\">");
        lines.Add("<div class=\"section-head\">");
        lines.Add("<h2 class=\"section-title\">ユーザー</h2>");
        lines.Add("</div>");
        lines.Add("<ul class=\"meta-list\">");
        lines.Add("<li class=\"meta-item\" data-meta=\"user_name\">"
            + "<span class=\"meta-label\">ユーザー名</span>"
            + "<span class=\"meta-value\">" + Escape(user.UserName) + "</span></li>");
        lines.Add("<li class=\"meta-item\" data-meta=\"display_name\">"
            + "<span class=\"meta-label\">表示名</span>"
            + "<span class=\"meta-value\">" + Escape(user.DisplayName) + "</span></li>");
        lines.Add("<li class=\"meta-item\" data-meta=\"role\">"
            + "<span class=\"meta-label\">ロール</span>"
            + "<span class=\"meta-value\">" + Escape(user.Role) + "</span></li>");
        lines.Add("<li class=\"meta-item\" data-meta=\"bio\">"
            + "<span class=\"meta-label\">自己紹介</span>"
            + "<span class=\"meta-value\">" + Escape(user.Bio) + "</span></li>");
        lines.Add("</ul>");
        lines.Add("</section>");

        lines.AddRange(ActorSection(repository, actors ?? Array.Empty<UserActor>()));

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
    /// The section of the actors the account owns (TOWER-M2-4D, design 4.3 and 5.5).
    ///
    /// The actor id is the main display and the namespace is the secondary one, in the form
    /// `actor_id（namespace）`. The complete identity `actor:{namespace}:{actor_id}` is carried in
    /// the title attribute, and the display and the identity are never mixed. The section is
    /// always drawn, so the page holds the shape of the actors even when the account owns none.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="actors">The actors of the account.</param>
    private IReadOnlyList<string> ActorSection(string repository, IReadOnlyList<UserActor> actors)
    {
        var lines = new List<string>();
        lines.Add("<section class=\"section\">");
        lines.Add("<div class=\"section-head\">");
        lines.Add("<h2 class=\"section-title\">アクター</h2>");
        lines.Add("</div>");
        lines.Add("<ul class=\"meta-list\">");
        foreach (var actor in actors)
        {
            lines.AddRange(ActorItem(repository, actor));
        }
        lines.Add("</ul>");
        lines.Add("</section>");
        return lines;
    }

    /// <summary>
    /// The item of one actor of the list.
    ///
    /// The avatar is the shape of the header avatar (design 5.6): the image of the icon when the
    /// icon is on the tower, and the initial of the name in the circle when it is not.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="actor">The actor of the item.</param>
    private IReadOnlyList<string> ActorItem(string repository, UserActor actor)
    {
        var lines = new List<string>();
        lines.Add("<li class=\"meta-item\" data-meta=\"actor\" title=\"" + Escape(actor.Identity()) + "\">");
        lines.Add("<span class=\"header-avatar\" data-avatar=\"actor\" aria-hidden=\"true\">");
        if (!string.IsNullOrEmpty(actor.IconId))
        {
            lines.Add(FrontIconAsset.Markup(repository, actor.IconId));
        }
        else
        {
            var viewer = new FrontViewer(actor.DisplayName, actor.ActorId, actor.IconId);
            lines.Add("<span class=\"header-avatar-letter\">" + Escape(viewer.Initial()) + "</span>");
        }
        lines.Add("</span>");
        lines.Add("<span class=\"meta-label\">" + Escape(actor.ActorId) + "</span>");
        lines.Add("<span class=\"meta-value\"><span class=\"meta-namespace\">（"
            + Escape(actor.Namespace) + "）</span></span>");
        lines.Add("</li>");
        return lines;
    }

    /// <summary>
    /// The header band of the page.
    ///
    /// The band of the page is the band of the front: the logo is a link to the top of the
    /// repository, and the account of the visitor is drawn from the credential of the request.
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
        lines.Add("<p class=\"header-subtitle\">ユーザーのプロフィール。</p>");
        lines.Add("<div class=\"header-rule\"></div>");
        lines.Add("</header>");
        return lines;
    }

    /// <summary>
    /// The footer band of the page.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    private static IReadOnlyList<string> FooterBand(string repository) => new[]
    {
        "<footer class=\"footer\">",
        "<p class=\"footer-line\"><span class=\"footer-brand\">MeOwVERsE Tower</span>"
            + "<span class=\"footer-repository\">" + Escape(repository + FrontRoute.RepositorySuffix)
            + "</span></p>",
        "</footer>"
    };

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
