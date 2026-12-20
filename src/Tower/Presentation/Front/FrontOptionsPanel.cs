namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The panel of the display options of the front (MCT-0029, TOWER-6-THEME).
///
/// The panel is the place where the visitor chooses the theme, the size of the text and the
/// auto refresh. It is on every page of the front, and it is drawn in the design language of the
/// theme that is in charge: it uses the classes of the style sheet, and not inline styles of its
/// own, so that a theme restyles it along with the rest of the page.
///
/// The panel holds no rule of the tower. It draws the choices it is given.
/// </summary>
public sealed class FrontOptionsPanel
{
    /// <summary>The name of the query parameter that changes the theme.</summary>
    public const string ThemeParameter = "theme";

    /// <summary>The name of the query parameter that changes the step of the size of the text.</summary>
    public const string FontParameter = "font";

    /// <summary>The name of the query parameter that changes the auto refresh.</summary>
    public const string RefreshParameter = "refresh";

    /// <summary>The name of the query parameter that answers the banner of the consent.</summary>
    public const string ConsentParameter = "consent";

    /// <summary>The value of the consent parameter that accepts the cookie.</summary>
    public const string ConsentAccept = "accept";

    /// <summary>The value of the consent parameter that refuses the cookie.</summary>
    public const string ConsentDecline = "decline";

    /// <summary>
    /// Renders the panel of the options.
    ///
    /// </summary>
    /// <param name="themes">The registry of the themes.</param>
    /// <param name="options">The options in charge of the page.</param>
    /// <param name="action">The address the panel sends its choices to.</param>
    public IReadOnlyList<string> Render(FrontThemes themes, FrontOptions options, string action)
    {
        var lines = new List<string>();
        lines.Add("<section class=\"options\" data-options=\"front\">");
        lines.Add("<h2 class=\"options-heading\">表示のオプション</h2>");
        lines.Add("<form class=\"options-form\" method=\"get\" action=\"" + Escape(action) + "\">");

        lines.Add("<div class=\"options-field\">");
        lines.Add("<span class=\"options-label\" id=\"options-theme-label\">テーマ</span>");
        lines.Add("<span class=\"options-choices\" role=\"radiogroup\" aria-labelledby=\"options-theme-label\">");
        foreach (var pair in themes.All())
        {
            lines.Add(Choice(ThemeParameter, pair.Key, pair.Value.Label,
                options.Theme == pair.Key, action, options));
        }
        lines.Add("</span>");
        lines.Add("</div>");

        lines.Add("<div class=\"options-field\">");
        lines.Add("<span class=\"options-label\" id=\"options-font-label\">文字の大きさ</span>");
        lines.Add("<span class=\"options-choices\" role=\"radiogroup\" aria-labelledby=\"options-font-label\">");
        foreach (var pair in FrontOptions.FontStepLabels)
        {
            lines.Add(Choice(FontParameter, pair.Key.ToString(), pair.Value,
                options.FontStep == pair.Key, action, options));
        }
        lines.Add("</span>");
        lines.Add("</div>");

        lines.Add("<div class=\"options-field\">");
        lines.Add("<span class=\"options-label\" id=\"options-refresh-label\">自動更新</span>");
        lines.Add("<span class=\"options-choices\" role=\"radiogroup\" aria-labelledby=\"options-refresh-label\">");
        foreach (var pair in FrontOptions.RefreshLabels)
        {
            lines.Add(Choice(RefreshParameter, pair.Key, pair.Value,
                options.Refresh == pair.Key, action, options));
        }
        lines.Add("</span>");
        lines.Add("</div>");

        lines.Add("<div class=\"options-actions\">");
        lines.Add("<button class=\"options-submit\" type=\"submit\">この設定にする</button>");
        lines.Add("</div>");
        lines.Add("</form>");
        lines.Add("</section>");
        return lines;
    }

    /// <summary>
    /// Renders the banner of the consent.
    ///
    /// The banner explains that the display options are remembered with a cookie, and it offers
    /// the two choices: accept, or decline. The banner is drawn only when the visitor did not
    /// answer yet.
    /// </summary>
    /// <param name="action">The address the banner sends its choice to.</param>
    public IReadOnlyList<string> ConsentBanner(string action) => new[]
    {
        "<section class=\"consent\" data-consent=\"banner\" role=\"region\" aria-label=\"Cookie の同意\">",
        "<p class=\"consent-text\">表示のオプションは Cookie で覚えておきます。"
            + "同意すると、テンプレートと文字の大きさと自動更新の設定が、この端末に残ります。"
            + "同意しない場合は、設定は表示している間だけに使われます。</p>",
        "<div class=\"consent-actions\">",
        "<a class=\"consent-button consent-accept\" data-consent-choice=\"accept\" href=\""
            + Escape(WithConsent(action, ConsentAccept)) + "\">同意する</a>",
        "<a class=\"consent-button consent-decline\" data-consent-choice=\"decline\" href=\""
            + Escape(WithConsent(action, ConsentDecline)) + "\">同意しない</a>",
        "</div>",
        "</section>"
    };

    /// <summary>
    /// The script of the auto refresh.
    ///
    /// The script is inline and it is small: it reloads the page after the interval the visitor
    /// chose. The page that must not refresh on its own never carries the script.
    /// </summary>
    /// <param name="options">The options in charge of the page.</param>
    public IReadOnlyList<string> RefreshScript(FrontOptions options)
    {
        var seconds = options.RefreshSeconds();
        if (seconds <= 0) return Array.Empty<string>();
        return new[]
        {
            "<script>setTimeout(function(){window.location.reload();}," + seconds + "000);</script>"
        };
    }

    /// <summary>
    /// One choice of the panel: a button that carries the whole set of the other choices, so that
    /// changing one thing does not throw the others away.
    /// </summary>
    /// <param name="parameter">The name of the query parameter of the choice.</param>
    /// <param name="value">The value of the choice.</param>
    /// <param name="label">The label of the choice.</param>
    /// <param name="selected">Whether the choice is the one in charge.</param>
    /// <param name="action">The address the panel sends its choices to.</param>
    /// <param name="options">The options in charge of the page.</param>
    private static string Choice(string parameter, string value, string label, bool selected,
        string action, FrontOptions options)
    {
        var query = new List<KeyValuePair<string, string>>
        {
            new(ThemeParameter, options.Theme),
            new(FontParameter, options.FontStep.ToString()),
            new(RefreshParameter, options.Refresh)
        };
        for (var index = 0; index < query.Count; index++)
        {
            if (query[index].Key == parameter)
            {
                query[index] = new KeyValuePair<string, string>(parameter, value);
                break;
            }
        }

        return "<a class=\"options-choice" + (selected ? " options-choice-on" : string.Empty) + "\""
            + " role=\"radio\" aria-checked=\"" + (selected ? "true" : "false") + "\""
            + " data-option=\"" + Escape(parameter) + "\""
            + " data-value=\"" + Escape(value) + "\""
            + " href=\"" + Escape(WithQuery(action, query)) + "\">"
            + Escape(label) + "</a>";
    }

    /// <summary>
    /// The address of the panel with the given query.
    /// </summary>
    /// <param name="action">The address of the panel.</param>
    /// <param name="query">The query of the address.</param>
    private static string WithQuery(string action, IEnumerable<KeyValuePair<string, string>> query)
    {
        var pairs = query.Select(pair =>
            Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value));
        return action + "?" + string.Join("&", pairs);
    }

    /// <summary>
    /// The address of the banner with the given choice of the consent.
    /// </summary>
    /// <param name="action">The address of the banner.</param>
    /// <param name="choice">The choice of the consent.</param>
    private static string WithConsent(string action, string choice) =>
        action + "?" + ConsentParameter + "=" + Uri.EscapeDataString(choice);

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
