using System.Text;
using MeOwVERsE.Tower.Domain.Bootstrap;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The renderer of the screens of the initialization of the tower (TOWER-M2 design 2.3 and 2.4).
///
/// There are two screens, and they share one layout:
///
/// - the guidance screen, shown when the tower holds no administrator and the configuration file
///   exists and is enabled. It holds three numbered steps and an API call, and it holds NO form:
///   the boss decided that the registration is done by an API call, not by a form of the page
///   (design 2.3).
/// - the uninitialized screen, shown when the tower holds no administrator and the configuration
///   file is missing or turned off. It says which of the two is the case, and it holds no form
///   either (design 2.4).
///
/// The screens never show the path of the configuration file, and never show a part of its
/// content. They say whether the file exists and whether it is enabled, and nothing more
/// (design 2.4 and 8.4).
/// </summary>
public sealed class BootstrapPageRenderer
{
    private readonly FrontThemes _themes;
    private readonly FrontOptionsPanel _panel;

    /// <summary>
    /// Creates the renderer.
    /// </summary>
    /// <param name="themes">The registry of the themes. When it is null the registry next to the
    /// class is used.</param>
    /// <param name="panel">The panel of the display options.</param>
    public BootstrapPageRenderer(FrontThemes? themes = null, FrontOptionsPanel? panel = null)
    {
        _themes = themes ?? new FrontThemes();
        _panel = panel ?? new FrontOptionsPanel();
    }

    /// <summary>The name of the renderer, for the answers of the front.</summary>
    public const string Name = "story-bootstrap";

    /// <summary>The heading of the guidance screen.</summary>
    public const string GuidanceTitle = "MeOwVERsE タワーの初期化";

    /// <summary>The heading of the uninitialized screen.</summary>
    public const string UninitializedTitle = "MeOwVERsE タワーは未初期化です";

    /// <summary>The notice that the credential dies with the first registration.</summary>
    public const string Notice = "初期資格情報は最初の管理者が登録された瞬間に失効します。"
        + "登録後は初期資格情報で誰かを登録できません。";

    /// <summary>
    /// The steps of the initialization.
    ///
    /// The steps are the same three the JSON form of the front carries, so that the two forms of
    /// the front never drift apart (design 2.3 and 7.1).
    /// </summary>
    public static readonly IReadOnlyList<string> Steps = new[]
    {
        "tower-bootstrap.ini をウェブルートの外に置き、bootstrap_user と bootstrap_password を書きます"
            + "（出荷時の既定は boss / boss）。",
        "API で初期資格情報を使い、管理者として登録します。",
        "管理者でサインインし、管理画面から他の利用者を登録します。"
    };

    /// <summary>The notice of the uninitialized screen, when the file is missing.</summary>
    public const string UninitializedMissing = "tower-bootstrap.ini が見つかりません。"
        + "ウェブルートの外に置いてください。";

    /// <summary>The notice of the uninitialized screen, when the file is turned off.</summary>
    public const string UninitializedDisabled = "初期資格情報は無効です（bootstrap_enabled = false）。";

    /// <summary>
    /// Renders the guidance screen of the initialization.
    ///
    /// The screen is shown when the tower holds no administrator and the configuration file
    /// exists and is enabled (design 2.3).
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="context">The context of the rendering.</param>
    /// <returns>The document.</returns>
    public string RenderGuidance(string repository, FrontRenderContext? context = null)
    {
        var fullName = repository + FrontRoute.RepositorySuffix;
        context ??= FrontRenderContext.Defaults("/" + fullName);
        var theme = _themes.Find(context.Options.Theme);

        var lines = new List<string>();
        lines.AddRange(Head(fullName, GuidanceTitle, theme, context));

        lines.Add("<section class=\"section\">");
        lines.Add("<header class=\"section-head\">");
        lines.Add($"<h2 class=\"section-title\">{Escape(GuidanceTitle)}</h2>");
        lines.Add("</header>");

        lines.Add("<ol class=\"story-text\">");
        foreach (var step in Steps)
        {
            lines.Add($"<li>{Escape(step)}</li>");
        }
        lines.Add("</ol>");

        lines.Add("<section class=\"section\">");
        lines.Add("<header class=\"section-head\">");
        lines.Add("<h3 class=\"section-title\">API 呼び出し例</h3>");
        lines.Add("</header>");
        lines.Add($"<pre class=\"story-text\"><code>{Escape(Example(fullName))}</code></pre>");
        lines.Add("</section>");

        lines.Add("<section class=\"section\">");
        lines.Add($"<p class=\"form-note\">{Escape(Notice)}</p>");
        lines.Add("</section>");

        lines.Add("</section>");

        lines.AddRange(Tail(fullName));

        return Join(lines);
    }

    /// <summary>
    /// Renders the uninitialized screen.
    ///
    /// The screen is shown when the tower holds no administrator and the configuration file is
    /// missing or turned off (design 2.4). It says which of the two is the case, and it holds no
    /// form.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="config">The configuration of the bootstrap.</param>
    /// <param name="context">The context of the rendering.</param>
    /// <returns>The document.</returns>
    public string RenderUninitialized(string repository, BootstrapConfig config,
        FrontRenderContext? context = null)
    {
        var fullName = repository + FrontRoute.RepositorySuffix;
        context ??= FrontRenderContext.Defaults("/" + fullName);
        var theme = _themes.Find(context.Options.Theme);

        var lines = new List<string>();
        lines.AddRange(Head(fullName, UninitializedTitle, theme, context));

        lines.Add("<section class=\"section\">");
        lines.Add("<header class=\"section-head\">");
        lines.Add($"<h2 class=\"section-title\">{Escape(UninitializedTitle)}</h2>");
        lines.Add("</header>");

        // The screen says whether the file exists and whether it is enabled. It never says
        // where the file is, and never shows a part of its content (design 2.4 and 8.4).
        var notice = config.Present ? UninitializedDisabled : UninitializedMissing;
        lines.Add($"<p class=\"form-note\">{Escape(notice)}</p>");

        lines.Add("<ol class=\"story-text\">");
        foreach (var step in Steps)
        {
            lines.Add($"<li>{Escape(step)}</li>");
        }
        lines.Add("</ol>");

        lines.Add("</section>");

        lines.AddRange(Tail(fullName));

        return Join(lines);
    }

    /// <summary>
    /// The head of the document of a screen of the initialization.
    /// </summary>
    /// <param name="fullName">The full name of the repository, with the .mewmew suffix.</param>
    /// <param name="title">The title of the document.</param>
    /// <param name="theme">The theme in charge.</param>
    /// <param name="context">The context of the rendering.</param>
    private static IEnumerable<string> Head(string fullName, string title, FrontTheme theme,
        FrontRenderContext context)
    {
        yield return "<!DOCTYPE html>";
        yield return $"<html lang=\"ja\" data-theme=\"{Escape(theme.Slug)}\">";
        yield return "<head>";
        yield return "<meta charset=\"utf-8\">";
        yield return "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">";
        yield return $"<title>{Escape(title + " · " + fullName)}</title>";
        yield return $"<style>{FrontStyles.SheetWithOptions(theme, context.Options)}</style>";
        yield return "</head>";
        yield return "<body>";
        yield return "<div class=\"page page-narrow\">";
        yield return "<header class=\"header\">";
        yield return "<div class=\"header-main\">";
        yield return "<div class=\"header-text\">";
        yield return $"<h1 class=\"header-title\">{Escape(fullName)}</h1>";
        yield return "</div>";
        yield return "</div>";
        yield return "<p class=\"header-subtitle\">このタワーにはまだ管理者が居ません。</p>";
        yield return "<div class=\"header-rule\"></div>";
        yield return "</header>";
    }

    /// <summary>
    /// The tail of the document of a screen of the initialization.
    /// </summary>
    /// <param name="fullName">The full name of the repository, with the .mewmew suffix.</param>
    private static IEnumerable<string> Tail(string fullName)
    {
        yield return "<footer class=\"footer\">";
        yield return "<p class=\"footer-line\"><span class=\"footer-brand\">MeOwVERsE Tower</span>"
            + $"<span class=\"footer-repository\">{Escape(fullName)}</span></p>";
        yield return "</footer>";
        yield return "</div>";
        yield return "</body>";
        yield return "</html>";
    }

    /// <summary>
    /// The API call the guidance screen shows.
    ///
    /// The call is written so that it runs as it is copied (design 2.3).
    /// </summary>
    /// <param name="fullName">The full name of the repository, with the .mewmew suffix.</param>
    private static string Example(string fullName) =>
        "curl -X POST https://<tower>/" + fullName + "/api/v1/bootstrap/register \\\n"
            + "  -H 'Content-Type: application/json' \\\n"
            + "  -d '{\"user_name\":\"<管理者ID>\",\"password\":\"<管理者パスワード>\",\"display_name\":\"<表示名>\"}'";

    /// <summary>
    /// Escapes a text for the HTML document.
    /// </summary>
    private static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&#39;", StringComparison.Ordinal);

    /// <summary>Joins the lines of the document.</summary>
    private static string Join(IEnumerable<string> lines)
    {
        var builder = new StringBuilder();
        foreach (var line in lines) builder.Append(line).Append('\n');
        return builder.ToString();
    }
}
