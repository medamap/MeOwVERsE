using System.Globalization;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The display options of the front (MCT-0029, TOWER-6-THEME).
///
/// The visitor of the front chooses three things, and they are independent of each other:
///
/// - the theme: the named look of the page,
/// - the size of the text: five relative steps, the third one being the ordinary size,
/// - the auto refresh: off, or one of three intervals.
///
/// The options hold no rule of the tower. They are a value, and the renderer draws the page
/// through them.
/// </summary>
public sealed class FrontOptions
{
    /// <summary>The step of the ordinary size of the text.</summary>
    public const int DefaultFontStep = 3;

    /// <summary>The smallest step of the size of the text.</summary>
    public const int MinFontStep = 1;

    /// <summary>The largest step of the size of the text.</summary>
    public const int MaxFontStep = 5;

    /// <summary>The auto refresh is off.</summary>
    public const string RefreshOff = "off";

    /// <summary>The auto refresh is every thirty seconds.</summary>
    public const string Refresh30 = "30s";

    /// <summary>The auto refresh is every sixty seconds.</summary>
    public const string Refresh60 = "60s";

    /// <summary>The auto refresh is every five minutes.</summary>
    public const string Refresh300 = "300s";

    /// <summary>
    /// The factor of the root scale of every step of the size of the text.
    /// </summary>
    public static readonly IReadOnlyDictionary<int, double> FontStepScales = new Dictionary<int, double>
    {
        [1] = 0.8,
        [2] = 0.9,
        [3] = 1.0,
        [4] = 1.15,
        [5] = 1.35
    };

    /// <summary>
    /// The label of every step of the size of the text.
    /// </summary>
    public static readonly IReadOnlyDictionary<int, string> FontStepLabels = new Dictionary<int, string>
    {
        [1] = "最も小さく",
        [2] = "小さめ",
        [3] = "標準",
        [4] = "大きめ",
        [5] = "最も大きく"
    };

    /// <summary>
    /// The number of seconds of every interval of the auto refresh.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> RefreshIntervals = new Dictionary<string, int>
    {
        [RefreshOff] = 0,
        [Refresh30] = 30,
        [Refresh60] = 60,
        [Refresh300] = 300
    };

    /// <summary>
    /// The label of every choice of the auto refresh.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> RefreshLabels = new Dictionary<string, string>
    {
        [RefreshOff] = "しない",
        [Refresh30] = "30 秒",
        [Refresh60] = "60 秒",
        [Refresh300] = "5 分"
    };

    /// <summary>
    /// Creates the options.
    /// </summary>
    /// <param name="theme">The slug of the theme of the page.</param>
    /// <param name="fontStep">The step of the size of the text, from 1 to 5.</param>
    /// <param name="refresh">The choice of the auto refresh.</param>
    public FrontOptions(string theme, int fontStep, string refresh)
    {
        Theme = theme;
        FontStep = fontStep;
        Refresh = refresh;
    }

    /// <summary>The slug of the theme of the page.</summary>
    public string Theme { get; }

    /// <summary>The step of the size of the text, from 1 to 5.</summary>
    public int FontStep { get; }

    /// <summary>The choice of the auto refresh.</summary>
    public string Refresh { get; }

    /// <summary>
    /// The options of the default look: the standard theme, the ordinary size, no auto refresh.
    /// </summary>
    public static FrontOptions Defaults() =>
        new(FrontThemes.DefaultSlug, DefaultFontStep, RefreshOff);

    /// <summary>
    /// Builds the options out of the values a visitor chose.
    ///
    /// Every value is checked: a value that names nothing falls back to the default of its kind.
    /// The themes of the registry decide which theme names exist.
    /// </summary>
    /// <param name="themes">The registry of the themes.</param>
    /// <param name="theme">The slug of the theme.</param>
    /// <param name="fontStep">The step of the size of the text.</param>
    /// <param name="refresh">The choice of the auto refresh.</param>
    public static FrontOptions Make(FrontThemes themes, string theme, int fontStep, string refresh)
    {
        var name = themes.Has(theme) ? theme : FrontThemes.DefaultSlug;
        var step = fontStep < MinFontStep || fontStep > MaxFontStep
            ? DefaultFontStep
            : fontStep;
        var choice = RefreshIntervals.ContainsKey(refresh) ? refresh : RefreshOff;

        return new FrontOptions(name, step, choice);
    }

    /// <summary>
    /// The root scale of the step of the size of the text.
    ///
    /// The scale is applied to the root font size of the page, and the whole page measures its
    /// text in rem. A theme and a step of the size of the text are therefore independent: a
    /// happy theme at the fifth step is a valid look.
    /// </summary>
    public double RootScale() =>
        FontStepScales.TryGetValue(FontStep, out var scale) ? scale : 1.0;

    /// <summary>
    /// The number of seconds of the interval of the auto refresh, or zero when it is off.
    /// </summary>
    public int RefreshSeconds() =>
        RefreshIntervals.TryGetValue(Refresh, out var seconds) ? seconds : 0;

    /// <summary>
    /// The style sheet of the options: the root scale of the size of the text.
    /// </summary>
    public string StyleSheet() =>
        ":root { font-size: " + (RootScale() * 100).ToString("0.####", CultureInfo.InvariantCulture) + "%; }";

    /// <summary>
    /// The values of the options, for the cookie of the options.
    /// </summary>
    public IReadOnlyDictionary<string, object?> ToArray() => new Dictionary<string, object?>(StringComparer.Ordinal)
    {
        ["theme"] = Theme,
        ["font_step"] = FontStep,
        ["refresh"] = Refresh
    };
}
