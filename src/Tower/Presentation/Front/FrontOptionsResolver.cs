namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The resolver of the display options of a request (MCT-0029, TOWER-6-THEME).
///
/// The resolver answers two questions at once: which options the page is drawn with, and which
/// cookies the answer has to set.
///
/// The rule of the boss is that no option cookie is set before the consent:
///
/// - the visitor did not answer yet: the banner of the consent is shown, and the options of the
///   query apply to the current view only,
/// - the visitor refused: the cookie of the consent is the only cookie the front sets, and the
///   options of the query apply to the current view only,
/// - the visitor agreed: the options of the query are written into the cookie of the options, and
///   the cookie of the options is read on the next page.
///
/// The session cookie of a signed in user is not a part of this flow: the resolver never touches
/// it.
/// </summary>
public sealed class FrontOptionsResolver
{
    private readonly FrontThemes _themes;

    /// <summary>
    /// Creates the resolver.
    /// </summary>
    /// <param name="themes">The registry of the themes.</param>
    public FrontOptionsResolver(FrontThemes themes)
    {
        _themes = themes;
    }

    /// <summary>
    /// Resolves the options of a request.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The options in charge, the state of the consent and the cookies the answer has to
    /// set.</returns>
    public FrontResolution Resolve(FrontRequest request)
    {
        var consentCookie = request.Cookie(FrontOptionsCookie.ConsentName);
        var consent = FrontOptionsCookie.ConsentState(consentCookie);

        var optionsCookie = request.Cookie(FrontOptionsCookie.OptionsName);
        var stored = consent == FrontOptionsCookie.ConsentYes
            ? FrontOptionsCookie.Read(optionsCookie, _themes)
            : null;
        var options = stored ?? FrontOptions.Defaults();

        var chosen = FromQuery(request, options);
        var cookies = new List<string>();
        var consentAnswer = ConsentAnswer(request);

        if (consentAnswer is not null)
        {
            cookies.Add(FrontOptionsCookie.Consent(consentAnswer, request.Secure));
            if (consentAnswer == FrontOptionsCookie.ConsentAccepted)
            {
                // The visitor agreed: the options are written into the cookie of the options.
                cookies.Add(FrontOptionsCookie.Options(chosen, request.Secure));
                return new FrontResolution(chosen, FrontOptionsCookie.ConsentYes, cookies);
            }
            if (!string.IsNullOrEmpty(optionsCookie))
            {
                // The visitor refused: a cookie of the options of an earlier agreement is
                // cleared, so that it does not come back. When there is none, no cookie of the
                // options is set at all: the cookie of the consent is the only one.
                cookies.Add(FrontOptionsCookie.ClearOptions(request.Secure));
            }
            return new FrontResolution(chosen, FrontOptionsCookie.ConsentNo, cookies);
        }

        if (consent == FrontOptionsCookie.ConsentYes)
        {
            // The visitor agreed before: the options of the query are remembered. The cookie is
            // written only when the options differ from the stored ones, so that an ordinary
            // page view does not carry a cookie of its own.
            if (stored is null || !Same(stored, chosen))
            {
                cookies.Add(FrontOptionsCookie.Options(chosen, request.Secure));
            }
            return new FrontResolution(chosen, FrontOptionsCookie.ConsentYes, cookies);
        }

        // No consent yet, or the consent was refused: the options of the query apply to the
        // current view only, and no option cookie is set.
        return new FrontResolution(chosen, consent, cookies);
    }

    /// <summary>
    /// Whether the two sets of the options are the same.
    /// </summary>
    /// <param name="left">The first set.</param>
    /// <param name="right">The second set.</param>
    private static bool Same(FrontOptions left, FrontOptions right) =>
        left.Theme == right.Theme
        && left.FontStep == right.FontStep
        && left.Refresh == right.Refresh;

    /// <summary>
    /// The options the visitor chose in the query, on top of the stored ones.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="options">The options in charge of the page before the query is read.</param>
    private FrontOptions FromQuery(FrontRequest request, FrontOptions options)
    {
        var slug = options.Theme;
        var step = options.FontStep;
        var refresh = options.Refresh;

        if (request.Query.TryGetValue(FrontOptionsPanel.ThemeParameter, out var chosen)
            && chosen.Length > 0)
        {
            slug = chosen;
        }

        if (request.Query.TryGetValue(FrontOptionsPanel.FontParameter, out var font)
            && font.Length > 0
            && font.Length == 1
            && font[0] is >= '1' and <= '5')
        {
            step = font[0] - '0';
        }

        if (request.Query.TryGetValue(FrontOptionsPanel.RefreshParameter, out var interval)
            && interval.Length > 0)
        {
            refresh = interval;
        }

        return FrontOptions.Make(_themes, slug, step, refresh);
    }

    /// <summary>
    /// The answer of the visitor to the banner of the consent, when the request carries one.
    /// </summary>
    /// <param name="request">The request.</param>
    private static string? ConsentAnswer(FrontRequest request)
    {
        if (!request.Query.TryGetValue(FrontOptionsPanel.ConsentParameter, out var answer)
            || answer.Length == 0)
        {
            return null;
        }
        if (answer == FrontOptionsPanel.ConsentAccept) return FrontOptionsCookie.ConsentAccepted;
        if (answer == FrontOptionsPanel.ConsentDecline) return FrontOptionsCookie.ConsentDeclined;
        return null;
    }
}
