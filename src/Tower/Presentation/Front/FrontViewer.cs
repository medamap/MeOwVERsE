using MeOwVERsE.Tower.Domain.Front;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The viewer of a page of the front (TOWER-8-HEADER).
///
/// The header of the front has to know whether the visitor is signed in, and who they are. The
/// controller knows that: it authenticates the credential of the request and it holds the identity
/// of the front user. The renderers do not authenticate anything, so the controller hands the
/// result of the authentication to them through this value.
///
/// The value carries what the header draws and nothing more: the name the front shows for the
/// viewer and the name the viewer logs in with. The header holds no rule of the tower, and neither
/// does this class: it is a bag of values.
///
/// The accounts of the front carry an image (TOWER-M2 design 5.4), so the avatar of the header
/// carries the icon of the viewer when the viewer has one, and the initial of the viewer when it
/// has none (design 5.6). The markup of the avatar is built so that the image and the letter are
/// never drawn at the same time.
/// </summary>
public sealed class FrontViewer
{
    /// <summary>
    /// Creates the viewer.
    /// </summary>
    /// <param name="displayName">The name the front shows for the viewer.</param>
    /// <param name="userName">The name the viewer signs in with.</param>
    /// <param name="iconId">The identification of the icon of the viewer (TOWER-M2 design 5.4). It
    /// is null when the viewer has no icon, and the avatar carries the initial of the viewer then
    /// (design 5.6).</param>
    public FrontViewer(string displayName, string userName, string? iconId = null)
    {
        DisplayName = displayName;
        UserName = userName;
        IconId = iconId;
    }

    /// <summary>The name the front shows for the viewer.</summary>
    public string DisplayName { get; }

    /// <summary>The name the viewer signs in with.</summary>
    public string UserName { get; }

    /// <summary>
    /// The identification of the icon of the viewer (TOWER-M2 design 5.4). It is null when the
    /// viewer has no icon.
    /// </summary>
    public string? IconId { get; }

    /// <summary>
    /// The viewer out of the identity of an authenticated front user.
    ///
    /// The name the front shows is the display name of the account. The name the viewer signs in
    /// with is the last part of the identity of the account, because the identity of the tower is
    /// not a name a human reads. The icon of the viewer comes with the identity, and the header
    /// draws it in the avatar (design 5.6).
    /// </summary>
    /// <param name="user">The identity of the front user.</param>
    public static FrontViewer Of(FrontUser user) =>
        new(user.DisplayName, UserNameOf(user), user.IconId);

    /// <summary>
    /// The name the viewer signs in with.
    ///
    /// The identity of a front user is namespaced (`user:boss`), and the name a human signs in
    /// with is the part behind the colon. An identity without a namespace is its own name.
    /// </summary>
    /// <param name="user">The identity of the front user.</param>
    private static string UserNameOf(FrontUser user)
    {
        var position = user.UserId.LastIndexOf(':');
        if (position < 0) return user.UserId;
        return user.UserId[(position + 1)..];
    }

    /// <summary>
    /// The initial the avatar of the viewer carries.
    ///
    /// The initial is the first character of the display name of the viewer, and the first
    /// character of the name they sign in with when the display name is empty. The letter is taken
    /// as it is written, so that a Japanese name keeps its own first character.
    /// </summary>
    public string Initial()
    {
        var source = DisplayName.Length > 0 ? DisplayName : UserName;
        if (source.Length == 0) return string.Empty;
        // The first character of the name, as it is written. A character outside the basic plane
        // is a surrogate pair, and it is taken whole: a Japanese name keeps its own first
        // character.
        var length = 1;
        if (char.IsHighSurrogate(source[0]) && source.Length > 1 && char.IsLowSurrogate(source[1]))
        {
            length = 2;
        }
        return source[..length];
    }
}
