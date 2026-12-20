namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The logo of the tower (MCT-0029, TOWER-6-THEME).
///
/// The official logo is a static asset of the tower. The front serves it from a route of its own,
/// <c>/{repository}.mewmew/assets/logo</c>, and every page of the front shows it in its header.
///
/// The themes may change the presentation of the logo through the style sheet alone: a dark theme
/// may put a white plate behind it. The artwork itself is never redrawn and never recoloured by
/// the tower.
///
/// The class holds no rule of the tower. It is the place where the address and the markup of the
/// logo live, so that the renderers and the controller agree on them.
/// </summary>
public static class FrontLogo
{
    /// <summary>The path of the asset, below the repository.</summary>
    public const string AssetSegment = "assets";

    /// <summary>The name of the file of the asset.</summary>
    public const string AssetName = "logo";

    /// <summary>The media type of the asset.</summary>
    public const string ContentType = "image/png";

    /// <summary>The alternative text of the logo.</summary>
    public const string AltText = "MeOwVERsE";

    /// <summary>The number of seconds the browser may keep the asset.</summary>
    public const int MaxAge = 31536000;

    /// <summary>The intrinsic width of the artwork, in pixels.</summary>
    public const int Width = 720;

    /// <summary>The intrinsic height of the artwork, in pixels.</summary>
    public const int Height = 252;

    /// <summary>
    /// The address of the logo of a repository.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    public static string Url(string repository) =>
        "/" + repository + FrontRoute.RepositorySuffix + "/" + AssetSegment + "/" + AssetName;

    /// <summary>
    /// Whether the segments of a path address the logo.
    /// </summary>
    /// <param name="segments">The segments below the repository.</param>
    public static bool Addresses(IReadOnlyList<string> segments) =>
        segments.Count == 2
        && segments[0] == AssetSegment
        && segments[1] == AssetName;

    /// <summary>
    /// The markup of the logo of a repository.
    ///
    /// The intrinsic size of the artwork is 720 by 252 pixels, and the attributes of the image
    /// carry it, so that the browser reserves the right place before the bytes arrive.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    public static string Markup(string repository) =>
        "<img class=\"logo\" src=\"" + Escape(Url(repository)) + "\""
        + " alt=\"" + Escape(AltText) + "\""
        + " width=\"" + Width + "\" height=\"" + Height + "\""
        + " loading=\"eager\" decoding=\"async\">";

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
