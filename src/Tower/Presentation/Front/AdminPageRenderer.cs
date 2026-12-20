using System.Text;
using MeOwVERsE.Tower.Domain.Front;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The renderer of the administration page of the front (TOWER-M2-3B).
///
/// The page holds two parts: the list of the users of the tower and the form that registers a new
/// user. Both are the privilege of the boss (design 3.3): the list carries the user name, the
/// display name and the role of every account, and it never carries a hash of a password.
///
/// The form offers the roles a registration may name (FrontUser.RegisterableRoles): the `boss`
/// role is not among them, because a registration never makes a second administrator (design 3.3.1
/// and 3.4). The `delegate-owner` role is the choice in charge.
///
/// The page is drawn in the same language as the other screens of the front (the style sheet of
/// the theme in charge), and it holds no rule of the tower: it draws what it is handed.
/// </summary>
public sealed class AdminPageRenderer
{
    /// <summary>The name of the renderer, for the answers of the front.</summary>
    public const string Name = "story-admin";

    /// <summary>The role the registration form offers as the choice in charge.</summary>
    public const string DefaultRole = FrontUser.RoleDelegateOwner;

    private readonly FrontThemes _themes;
    private readonly FrontOptionsPanel _panel;

    /// <summary>
    /// Creates the renderer.
    /// </summary>
    /// <param name="themes">The registry of the themes. When it is null the registry next to the
    /// class is used.</param>
    /// <param name="panel">The panel of the display options.</param>
    public AdminPageRenderer(FrontThemes? themes = null, FrontOptionsPanel? panel = null)
    {
        _themes = themes ?? new FrontThemes();
        _panel = panel ?? new FrontOptionsPanel();
    }

    /// <summary>
    /// Renders the administration page of the front.
    ///
    /// The page never refreshes itself: an administration page is read and written by hand, and a
    /// refresh would throw the half written registration away.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="users">The users of the tower the list shows.</param>
    /// <param name="actors">The actors of every user the list shows (TOWER-M2-4D). The list is
    /// empty until the actor profiles are wired (TOWER-M2-6D).</param>
    /// <param name="error">The message of a failed registration, when the form is answered again
    /// after a failure.</param>
    /// <param name="context">The context of the rendering.</param>
    /// <returns>The document.</returns>
    public string Render(string repository, IReadOnlyList<UserSummary> users,
        IReadOnlyList<UserActor>? actors = null, string? error = null,
        FrontRenderContext? context = null)
    {
        var fullName = repository + FrontRoute.RepositorySuffix;
        var action = "/" + fullName + "/" + FrontController.AdminSegment + "/users";
        context ??= FrontRenderContext.Defaults("/" + fullName + "/" + FrontController.AdminSegment);
        var theme = _themes.Find(context.Options.Theme);

        var lines = new List<string>();
        lines.Add("<!DOCTYPE html>");
        lines.Add("<html lang=\"ja\" data-theme=\"" + Escape(theme.Slug) + "\">");
        lines.Add("<head>");
        lines.Add("<meta charset=\"utf-8\">");
        lines.Add("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        lines.Add("<title>管理 · " + Escape(fullName) + "</title>");
        lines.Add("<style>" + FrontStyles.SheetWithOptions(theme, context.Options) + "</style>");
        lines.Add("</head>");
        lines.Add("<body>");
        lines.Add("<div class=\"page page-narrow\">");
        lines.AddRange(HeaderBand(repository, context.Viewer));

        lines.AddRange(UserList(users));
        lines.AddRange(ActorSection(repository, actors ?? Array.Empty<UserActor>()));
        lines.AddRange(RegistrationForm(action, error));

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
    /// The section of the list of the users.
    ///
    /// The list carries the user name, the display name and the role of every account. It never
    /// carries a hash of a password and no session (design 3.3.2 and 8.4).
    /// </summary>
    /// <param name="users">The users of the tower.</param>
    private static IReadOnlyList<string> UserList(IReadOnlyList<UserSummary> users)
    {
        var lines = new List<string>();
        lines.Add("<section class=\"section\">");
        lines.Add("<div class=\"section-head\">");
        lines.Add("<h2 class=\"section-title\">ユーザー一覧</h2>");
        lines.Add("</div>");
        lines.Add("<ul class=\"meta-list\">");
        foreach (var user in users)
        {
            lines.Add("<li class=\"meta-item\" data-meta=\"user\">"
                + "<span class=\"meta-label\">" + Escape(user.UserName) + "</span>"
                + "<span class=\"meta-value\">" + Escape(user.DisplayName) + "</span>"
                + "<span class=\"meta-value\">ロール: " + Escape(user.Role) + "</span></li>");
        }
        lines.Add("</ul>");
        lines.Add("</section>");
        return lines;
    }

    /// <summary>
    /// The section of the list of the actors of every user (TOWER-M2-4D, design 4.3 and 5.5).
    ///
    /// The actor id is the main display and the namespace is the secondary one, in the form
    /// `actor_id（namespace）`. The complete identity `actor:{namespace}:{actor_id}` is carried in
    /// the title attribute, and the display and the identity are never mixed. The section is always
    /// drawn, so the page holds the shape of the actors even when the tower holds none.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="actors">The actors of the users.</param>
    private static IReadOnlyList<string> ActorSection(string repository, IReadOnlyList<UserActor> actors)
    {
        var lines = new List<string>();
        lines.Add("<section class=\"section\">");
        lines.Add("<div class=\"section-head\">");
        lines.Add("<h2 class=\"section-title\">アクター一覧</h2>");
        lines.Add("</div>");
        lines.Add("<ul class=\"meta-list\">");
        foreach (var actor in actors)
        {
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
        }
        lines.Add("</ul>");
        lines.Add("</section>");
        return lines;
    }

    /// <summary>
    /// The section of the registration form.
    ///
    /// The form posts in the same way as the sign in form: form encoded, without a token (the
    /// sign in form is the precedent of this front). A failed registration is answered again with
    /// the error in the form-error element.
    /// </summary>
    /// <param name="action">The path the form posts to.</param>
    /// <param name="error">The message of the failed registration, when there is one.</param>
    private static IReadOnlyList<string> RegistrationForm(string action, string? error)
    {
        var lines = new List<string>();
        lines.Add("<section class=\"form-card\">");
        lines.Add("<div class=\"section-head\">");
        lines.Add("<h2 class=\"section-title\">ユーザー登録</h2>");
        lines.Add("</div>");
        if (!string.IsNullOrEmpty(error))
        {
            lines.Add("<p class=\"form-error\" role=\"alert\">" + Escape(error) + "</p>");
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
            + " autocomplete=\"new-password\" required>");
        lines.Add("</div>");
        lines.Add("<div class=\"form-field\">");
        lines.Add("<label class=\"form-label\" for=\"display_name\">表示名</label>");
        lines.Add("<input class=\"form-input\" type=\"text\" id=\"display_name\" name=\"display_name\""
            + " autocomplete=\"off\">");
        lines.Add("</div>");
        lines.Add("<div class=\"form-field\">");
        lines.Add("<label class=\"form-label\" for=\"role\">ロール</label>");
        lines.Add("<select class=\"form-input\" id=\"role\" name=\"role\">");
        foreach (var role in FrontUser.RegisterableRoles)
        {
            var selected = role == DefaultRole ? " selected" : string.Empty;
            lines.Add("<option value=\"" + Escape(role) + "\"" + selected + ">"
                + Escape(role) + "</option>");
        }
        lines.Add("</select>");
        lines.Add("</div>");
        lines.Add("<button class=\"form-submit\" type=\"submit\">登録</button>");
        lines.Add("</form>");
        lines.Add("<p class=\"form-note\">登録したユーザーは自分のアカウントでサインインします。</p>");
        lines.Add("</section>");
        return lines;
    }

    /// <summary>
    /// The header band of the page.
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
        lines.Add("<p class=\"header-subtitle\">ユーザーの一覧と登録。</p>");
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
