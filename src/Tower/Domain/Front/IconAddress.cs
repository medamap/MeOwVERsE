namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The address of an icon (TOWER-M2 design 5.4 and 6.3).
///
/// An icon lives at <c>/{repository}.mewmew/assets/icon/{icon_id}</c>, and the address is the same
/// in the projection and in the delivery: the badge of the design 6.3 carries the `icon_url` of the
/// icon of the actor, and the route of the design 5.4 answers it.
///
/// The class holds the derivation of the address alone, so that the projection and the delivery
/// never drift apart.
/// </summary>
public static class IconAddress
{
    /// <summary>The path of the assets, below the repository.</summary>
    public const string AssetSegment = "assets";

    /// <summary>The name of the segment of the icons.</summary>
    public const string IconSegment = "icon";

    /// <summary>
    /// The address of an icon of a repository.
    /// </summary>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="iconId">The identification of the icon.</param>
    public static string Url(string repository, string iconId) =>
        "/" + repository + ".mewmew/" + AssetSegment + "/" + IconSegment + "/" + iconId;
}
