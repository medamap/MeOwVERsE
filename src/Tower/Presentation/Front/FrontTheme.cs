namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// One theme of the front of the tower (MCT-0029, TOWER-6-THEME).
///
/// A theme is a named look of the front. It holds one thing: the style sheet of the look. The
/// structure of the page and the information it carries are the same in every theme: only the
/// colours, the fonts, the spacing and the ornaments change.
///
/// The theme holds no rule of the tower. It is a bag of style, and the renderer draws the same
/// projection through it.
/// </summary>
public sealed class FrontTheme
{
    /// <summary>
    /// Creates a theme.
    /// </summary>
    /// <param name="slug">The slug of the theme. It is the name of the file of the style sheet.</param>
    /// <param name="label">The Japanese label the options panel shows for the theme.</param>
    /// <param name="styleSheet">The style sheet of the theme.</param>
    public FrontTheme(string slug, string label, string styleSheet)
    {
        Slug = slug;
        Label = label;
        StyleSheet = styleSheet;
    }

    /// <summary>The slug of the theme. It is the name of the file of the style sheet.</summary>
    public string Slug { get; }

    /// <summary>The Japanese label the options panel shows for the theme.</summary>
    public string Label { get; }

    /// <summary>The style sheet of the theme.</summary>
    public string StyleSheet { get; }
}
