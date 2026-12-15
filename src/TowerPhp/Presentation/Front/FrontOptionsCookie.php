<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The cookies of the display options of the front (MCT-0029, TOWER-6-THEME).
 *
 * The boss ruled that no option cookie may be set before the visitor agreed to it. The consent
 * itself is kept in one minimal cookie, so that the banner does not come back on every page:
 *
 * - `mewmew_cookie_consent` holds `accepted` or `declined`. It is the only cookie the front
 *   sets when the consent was declined.
 * - `mewmew_front_options` holds the options themselves, and it is set only when the consent was
 *   accepted. It lives about a hundred and eighty days, is bound to the whole site and travels
 *   only on a same site request.
 *
 * The cookie of the session of a signed in user is a functional cookie of the sign in, and it is
 * not a part of this flow: the class never touches it.
 */
final class FrontOptionsCookie
{
    /** The name of the cookie of the consent. */
    public const CONSENT_NAME = 'mewmew_cookie_consent';

    /** The name of the cookie of the options. */
    public const OPTIONS_NAME = 'mewmew_front_options';

    /** The value of the consent when the visitor agreed. */
    public const CONSENT_ACCEPTED = 'accepted';

    /** The value of the consent when the visitor refused. */
    public const CONSENT_DECLINED = 'declined';

    /** The number of seconds a cookie of the options lives: about a hundred and eighty days. */
    public const OPTIONS_MAX_AGE = 15552000;

    /**
     * The state of the consent of a visitor.
     *
     * The three states are: the visitor did not answer yet, the visitor agreed, and the visitor
     * refused. The state is read out of the cookie of the consent.
     */
    public const CONSENT_UNKNOWN = 'unknown';
    public const CONSENT_YES = 'yes';
    public const CONSENT_NO = 'no';

    /**
     * Reads the state of the consent out of the cookies of a request.
     *
     * @param string|null $cookie The value of the cookie of the consent.
     */
    public static function consentState(?string $cookie): string
    {
        if ($cookie === null) {
            return self::CONSENT_UNKNOWN;
        }
        if ($cookie === self::CONSENT_ACCEPTED) {
            return self::CONSENT_YES;
        }
        if ($cookie === self::CONSENT_DECLINED) {
            return self::CONSENT_NO;
        }
        return self::CONSENT_UNKNOWN;
    }

    /**
     * The value of the header that sets the cookie of the consent.
     *
     * @param string $choice Either `accepted` or `declined`.
     * @param bool $secure Whether the request came in over HTTPS.
     */
    public static function consent(string $choice, bool $secure): string
    {
        $value = $choice === self::CONSENT_ACCEPTED ? self::CONSENT_ACCEPTED : self::CONSENT_DECLINED;
        return self::CONSENT_NAME . '=' . $value
            . '; Path=/'
            . '; Max-Age=' . self::OPTIONS_MAX_AGE
            . '; SameSite=Lax'
            . ($secure ? '; Secure' : '');
    }

    /**
     * The value of the header that sets the cookie of the options.
     *
     * @param FrontOptions $options The options the visitor chose.
     * @param bool $secure Whether the request came in over HTTPS.
     */
    public static function options(FrontOptions $options, bool $secure): string
    {
        $value = rawurlencode((string) json_encode($options->toArray()));
        return self::OPTIONS_NAME . '=' . $value
            . '; Path=/'
            . '; Max-Age=' . self::OPTIONS_MAX_AGE
            . '; SameSite=Lax'
            . ($secure ? '; Secure' : '');
    }

    /**
     * The value of the header that clears the cookie of the options.
     *
     * @param bool $secure Whether the request came in over HTTPS.
     */
    public static function clearOptions(bool $secure): string
    {
        return self::OPTIONS_NAME . '='
            . '; Path=/'
            . '; Max-Age=0'
            . '; Expires=Thu, 01 Jan 1970 00:00:00 GMT'
            . '; SameSite=Lax'
            . ($secure ? '; Secure' : '');
    }

    /**
     * Reads the options out of the value of the cookie of the options.
     *
     * A cookie that names no theme, no step or no interval is read as the default of that kind.
     * A cookie that is not a JSON object at all is read as no cookie at all, so that the front
     * falls back to the default look.
     *
     * A cookie that was written before the themes replaced the templates carries the theme under
     * the key `template`. That key is ignored: the theme falls back to the standard one, and the
     * step and the interval of the cookie are kept.
     *
     * @param string|null $cookie The value of the cookie of the options.
     * @param FrontThemes $themes The registry of the themes.
     */
    public static function read(?string $cookie, FrontThemes $themes): ?FrontOptions
    {
        if ($cookie === null || $cookie === '') {
            return null;
        }

        $decoded = json_decode(rawurldecode($cookie), true);
        if (!is_array($decoded)) {
            return null;
        }

        $theme = isset($decoded['theme']) && is_string($decoded['theme'])
            ? $decoded['theme']
            : FrontThemes::DEFAULT_SLUG;
        $step = isset($decoded['font_step']) && is_int($decoded['font_step'])
            ? $decoded['font_step']
            : FrontOptions::DEFAULT_FONT_STEP;
        $refresh = isset($decoded['refresh']) && is_string($decoded['refresh'])
            ? $decoded['refresh']
            : FrontOptions::REFRESH_OFF;

        return FrontOptions::make($themes, $theme, $step, $refresh);
    }
}
