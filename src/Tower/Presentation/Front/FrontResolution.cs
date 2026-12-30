namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The outcome of the resolution of the display options of a request (MCT-0029, TOWER-6-THEME).
///
/// The outcome carries three things: the options the page is drawn with, the state of the consent
/// of the visitor, and the cookies the answer has to set.
///
/// The outcome holds no rule of the tower: it is a value, and the controller decides what to do
/// with it.
/// </summary>
public sealed class FrontResolution
{
    /// <summary>
    /// Creates the outcome.
    /// </summary>
    /// <param name="options">The options in charge of the page.</param>
    /// <param name="consent">The state of the consent: one of the states of FrontOptionsCookie.</param>
    /// <param name="cookies">The values of the Set-Cookie headers of the answer.</param>
    public FrontResolution(FrontOptions options, string consent, IReadOnlyList<string> cookies)
    {
        Options = options;
        Consent = consent;
        Cookies = cookies;
    }

    /// <summary>The options in charge of the page.</summary>
    public FrontOptions Options { get; }

    /// <summary>The state of the consent: one of the states of FrontOptionsCookie.</summary>
    public string Consent { get; }

    /// <summary>The values of the Set-Cookie headers of the answer.</summary>
    public IReadOnlyList<string> Cookies { get; }

    /// <summary>
    /// Whether the banner of the consent has to be shown.
    /// </summary>
    public bool ShowsBanner() => Consent == FrontOptionsCookie.ConsentUnknown;

    /// <summary>
    /// Whether the options are remembered by a cookie.
    /// </summary>
    public bool Persists() => Consent == FrontOptionsCookie.ConsentYes;
}
