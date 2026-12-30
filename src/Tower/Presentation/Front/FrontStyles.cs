namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The style sheet of the front of the tower (MCT-0029, TOWER-6-THEME).
///
/// The front has two documents: the view of a repository, a domain or a milestone, and the page
/// of the sign in. Both are drawn in the same language, so the rules of the design live in the
/// theme in charge, and both documents carry them inline.
///
/// The style sheet carries no external resource at all: no web font, no image and no script. The
/// page is a document that works without a network.
///
/// The class is the seam between the themes of the directory and the renderers: the renderer asks
/// for the sheet of the theme in charge, and the class reads it out of the registry of the themes.
/// </summary>
public static class FrontStyles
{
    private static FrontThemes? _themes;

    /// <summary>
    /// The registry of the themes the sheets are read from.
    /// </summary>
    /// <param name="themes">The registry of the themes.</param>
    public static void UseThemes(FrontThemes themes) => _themes = themes;

    /// <summary>
    /// The style sheet of the front in the standard theme.
    ///
    /// The method is kept for the callers that want the ordinary sheet of the tower, without
    /// naming a theme.
    /// </summary>
    public static string Sheet() => SheetOf(FrontThemes.DefaultSlug);

    /// <summary>
    /// The style sheet of a theme.
    /// </summary>
    /// <param name="slug">The slug of the theme.</param>
    public static string SheetOf(string slug) => Registry().Find(slug).StyleSheet;

    /// <summary>
    /// The style sheet of a theme, with the root scale of the size of the text of the options
    /// applied to it.
    ///
    /// The scale is the last rule of the sheet, so that it wins over the scale of the theme
    /// itself: the step of the size of the text applies on top of the theme.
    /// </summary>
    /// <param name="theme">The theme in charge.</param>
    /// <param name="options">The options in charge.</param>
    public static string SheetWithOptions(FrontTheme theme, FrontOptions options) =>
        theme.StyleSheet + "\n" + options.StyleSheet();

    /// <summary>
    /// The registry of the themes.
    ///
    /// The registry of the tower is the one next to this class. The tests may give another one.
    /// </summary>
    private static FrontThemes Registry() => _themes ??= new FrontThemes();
}
