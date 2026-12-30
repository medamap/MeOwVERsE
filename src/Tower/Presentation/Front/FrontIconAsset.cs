using MeOwVERsE.Tower.Domain.Front;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The delivery of the icons of the front (TOWER-M2 design 5.4).
///
/// The tower serves an icon from a route of its own,
/// <c>/{repository}.mewmew/assets/icon/{icon_id}</c>, and the icon is answered without an
/// authentication: an icon is a face, and not a secret (design 5.4).
///
/// The identification of an icon is 16 hex digits, and the route checks the shape of it before it
/// opens a file: a path is never guessed from an arbitrary text (design 5.4).
///
/// The class holds the address and the markup of the icon, so that the controller and the renderers
/// agree on them. The address itself is derived by <see cref="IconAddress"/>, so that the
/// projection of the badges of the design 6.3 carries the very same address (design 6.3).
/// </summary>
public static class FrontIconAsset
{
    /// <summary>The path of the assets, below the repository.</summary>
    public const string AssetSegment = IconAddress.AssetSegment;

    /// <summary>The name of the segment of the icons.</summary>
    public const string IconSegment = IconAddress.IconSegment;

    /// <summary>The number of seconds the browser may keep an icon.</summary>
    public const int MaxAge = 86400;

    /// <summary>
    /// The address of an icon of a repository.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="iconId">The identification of the icon.</param>
    public static string Url(string repository, string iconId) =>
        IconAddress.Url(repository, iconId);

    /// <summary>
    /// Whether the segments of a path address an icon.
    ///
    /// The path of an icon has three segments below the repository: `assets`, `icon` and the
    /// identification. The logo has two, so the two are told apart by their shape.
    /// </summary>
    /// <param name="segments">The segments below the repository.</param>
    public static bool Addresses(IReadOnlyList<string> segments) =>
        segments.Count == 3
        && segments[0] == AssetSegment
        && segments[1] == IconSegment;

    /// <summary>
    /// The identification of the icon the segments address, or null when they address none.
    /// </summary>
    /// <param name="segments">The segments below the repository.</param>
    public static string? IconIdOf(IReadOnlyList<string> segments) =>
        Addresses(segments) ? segments[2] : null;

    /// <summary>
    /// The markup of the image of an icon.
    ///
    /// The image fills the round of the avatar, and it hides the letter behind it: the two are
    /// never drawn at the same time (design 5.6).
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="iconId">The identification of the icon.</param>
    public static string Markup(string repository, string iconId) =>
        "<img class=\"header-avatar-image\" src=\"" + Escape(Url(repository, iconId))
        + "\" alt=\"\" width=\"32\" height=\"32\" loading=\"lazy\" decoding=\"async\">";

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
