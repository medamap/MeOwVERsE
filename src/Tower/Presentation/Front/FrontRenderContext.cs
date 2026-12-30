namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The context of the rendering of a page of the front (MCT-0029, TOWER-6-THEME;
/// extended by TOWER-8-HEADER, with the viewer).
///
/// The context carries everything the renderer needs beyond the projection: the options in charge,
/// the state of the consent of the visitor, the address the panel of the options sends its
/// choices to, and the viewer of the page.
///
/// The viewer is the identity the controller authenticated for the request. It is absent when the
/// visitor is anonymous, and the header draws the sign in alone then.
///
/// The context holds no rule of the tower. It is a bag of values, and the renderer draws the page
/// through it.
/// </summary>
public sealed class FrontRenderContext
{
    /// <summary>
    /// Creates the context.
    /// </summary>
    /// <param name="options">The options in charge of the page.</param>
    /// <param name="consent">The state of the consent of the visitor.</param>
    /// <param name="action">The address the panel of the options sends its choices to.</param>
    /// <param name="refreshable">Whether the page may refresh itself.</param>
    /// <param name="viewer">The viewer of the page, or null when the visitor is anonymous.</param>
    public FrontRenderContext(FrontOptions options, string consent, string action,
        bool refreshable = true, FrontViewer? viewer = null)
    {
        Options = options;
        Consent = consent;
        Action = action;
        Refreshable = refreshable;
        Viewer = viewer;
    }

    /// <summary>The options in charge of the page.</summary>
    public FrontOptions Options { get; }

    /// <summary>The state of the consent of the visitor.</summary>
    public string Consent { get; }

    /// <summary>The address the panel of the options sends its choices to.</summary>
    public string Action { get; }

    /// <summary>Whether the page may refresh itself.</summary>
    public bool Refreshable { get; }

    /// <summary>The viewer of the page, or null when the visitor is anonymous.</summary>
    public FrontViewer? Viewer { get; }

    /// <summary>
    /// The context of a page that draws the default look.
    /// </summary>
    /// <param name="action">The address the panel of the options sends its choices to.</param>
    public static FrontRenderContext Defaults(string action) =>
        new(FrontOptions.Defaults(), FrontOptionsCookie.ConsentUnknown, action);

    /// <summary>
    /// Whether the banner of the consent has to be shown.
    /// </summary>
    public bool ShowsBanner() => Consent == FrontOptionsCookie.ConsentUnknown;
}
