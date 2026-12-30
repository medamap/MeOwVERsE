using System.Text.Json;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The cookies of the display options of the front (MCT-0029, TOWER-6-THEME).
///
/// The boss ruled that no option cookie may be set before the visitor agreed to it. The consent
/// itself is kept in one minimal cookie, so that the banner does not come back on every page:
///
/// - <c>mewmew_cookie_consent</c> holds <c>accepted</c> or <c>declined</c>. It is the only cookie
///   the front sets when the consent was declined.
/// - <c>mewmew_front_options</c> holds the options themselves, and it is set only when the consent
///   was accepted. It lives about a hundred and eighty days, is bound to the whole site and travels
///   only on a same site request.
///
/// The cookie of the session of a signed in user is a functional cookie of the sign in, and it is
/// not a part of this flow: the class never touches it.
/// </summary>
public static class FrontOptionsCookie
{
    /// <summary>The name of the cookie of the consent.</summary>
    public const string ConsentName = "mewmew_cookie_consent";

    /// <summary>The name of the cookie of the options.</summary>
    public const string OptionsName = "mewmew_front_options";

    /// <summary>The value of the consent when the visitor agreed.</summary>
    public const string ConsentAccepted = "accepted";

    /// <summary>The value of the consent when the visitor refused.</summary>
    public const string ConsentDeclined = "declined";

    /// <summary>The number of seconds a cookie of the options lives: about a hundred and eighty days.</summary>
    public const int OptionsMaxAge = 15552000;

    /// <summary>
    /// The state of the consent of a visitor when the visitor did not answer yet.
    /// </summary>
    public const string ConsentUnknown = "unknown";

    /// <summary>
    /// The state of the consent of a visitor when the visitor agreed.
    /// </summary>
    public const string ConsentYes = "yes";

    /// <summary>
    /// The state of the consent of a visitor when the visitor refused.
    /// </summary>
    public const string ConsentNo = "no";

    /// <summary>
    /// Reads the state of the consent out of the cookies of a request.
    ///
    /// The three states are: the visitor did not answer yet, the visitor agreed, and the visitor
    /// refused. The state is read out of the cookie of the consent.
    /// </summary>
    /// <param name="cookie">The value of the cookie of the consent.</param>
    public static string ConsentState(string? cookie)
    {
        if (cookie is null) return ConsentUnknown;
        if (cookie == ConsentAccepted) return ConsentYes;
        if (cookie == ConsentDeclined) return ConsentNo;
        return ConsentUnknown;
    }

    /// <summary>
    /// The value of the header that sets the cookie of the consent.
    /// </summary>
    /// <param name="choice">Either <c>accepted</c> or <c>declined</c>.</param>
    /// <param name="secure">Whether the request came in over HTTPS.</param>
    public static string Consent(string choice, bool secure)
    {
        var value = choice == ConsentAccepted ? ConsentAccepted : ConsentDeclined;
        return ConsentName + "=" + value
            + "; Path=/"
            + "; Max-Age=" + OptionsMaxAge
            + "; SameSite=Lax"
            + (secure ? "; Secure" : string.Empty);
    }

    /// <summary>
    /// The value of the header that sets the cookie of the options.
    /// </summary>
    /// <param name="options">The options the visitor chose.</param>
    /// <param name="secure">Whether the request came in over HTTPS.</param>
    public static string Options(FrontOptions options, bool secure)
    {
        var value = Uri.EscapeDataString(JsonSerializer.Serialize(options.ToArray()));
        return OptionsName + "=" + value
            + "; Path=/"
            + "; Max-Age=" + OptionsMaxAge
            + "; SameSite=Lax"
            + (secure ? "; Secure" : string.Empty);
    }

    /// <summary>
    /// The value of the header that clears the cookie of the options.
    /// </summary>
    /// <param name="secure">Whether the request came in over HTTPS.</param>
    public static string ClearOptions(bool secure) =>
        OptionsName + "="
        + "; Path=/"
        + "; Max-Age=0"
        + "; Expires=Thu, 01 Jan 1970 00:00:00 GMT"
        + "; SameSite=Lax"
        + (secure ? "; Secure" : string.Empty);

    /// <summary>
    /// Reads the options out of the value of the cookie of the options.
    ///
    /// A cookie that names no theme, no step or no interval is read as the default of that kind.
    /// A cookie that is not a JSON object at all is read as no cookie at all, so that the front
    /// falls back to the default look.
    ///
    /// A cookie that was written before the themes replaced the templates carries the theme under
    /// the key `template`. That key is ignored: the theme falls back to the standard one, and the
    /// step and the interval of the cookie are kept.
    /// </summary>
    /// <param name="cookie">The value of the cookie of the options.</param>
    /// <param name="themes">The registry of the themes.</param>
    public static FrontOptions? Read(string? cookie, FrontThemes themes)
    {
        if (string.IsNullOrEmpty(cookie)) return null;

        JsonElement decoded;
        try
        {
            using var document = JsonDocument.Parse(Uri.UnescapeDataString(cookie));
            decoded = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
        catch (UriFormatException)
        {
            return null;
        }
        if (decoded.ValueKind != JsonValueKind.Object) return null;

        var theme = decoded.TryGetProperty("theme", out var declaredTheme)
            && declaredTheme.ValueKind == JsonValueKind.String
            ? declaredTheme.GetString() ?? FrontThemes.DefaultSlug
            : FrontThemes.DefaultSlug;
        var step = decoded.TryGetProperty("font_step", out var declaredStep)
            && declaredStep.ValueKind == JsonValueKind.Number
            && declaredStep.TryGetInt32(out var fontStep)
            ? fontStep
            : FrontOptions.DefaultFontStep;
        var refresh = decoded.TryGetProperty("refresh", out var declaredRefresh)
            && declaredRefresh.ValueKind == JsonValueKind.String
            ? declaredRefresh.GetString() ?? FrontOptions.RefreshOff
            : FrontOptions.RefreshOff;

        return FrontOptions.Make(themes, theme, step, refresh);
    }
}
