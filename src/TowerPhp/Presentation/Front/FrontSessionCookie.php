<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The cookie of the session of the human front user.
 *
 * The cookie carries the token of the session of the authentication provider. It is the browser
 * way of presenting the credential that the API clients present in the authorization header.
 *
 * The cookie is:
 *
 * - HttpOnly, so that a script of the page cannot read it,
 * - SameSite=Lax, so that it does not travel with a request that comes from another site,
 * - Secure when the request came in over HTTPS, so that it does not travel in the clear,
 * - bound to the whole site with Path=/, because the front of a repository lives below the root
 *   of the tower and the domain views of the same repository have to be reachable with it.
 *
 * The class holds the rules of the cookie and nothing else: the token itself comes from the
 * authentication provider, and the tower keeps only its hash.
 */
final class FrontSessionCookie
{
    /** The name of the cookie of the session of the front. */
    public const NAME = 'mewmew_front_session';

    /** The number of seconds a session of the front stays valid. */
    public const MAX_AGE = 43200;

    /**
     * The value of the Set-Cookie header that opens a session.
     *
     * @param string $token The token of the session.
     * @param bool $secure Whether the request came in over HTTPS.
     */
    public static function open(string $token, bool $secure): string
    {
        return self::NAME . '=' . rawurlencode($token)
            . '; Path=/'
            . '; Max-Age=' . self::MAX_AGE
            . '; HttpOnly'
            . '; SameSite=Lax'
            . ($secure ? '; Secure' : '');
    }

    /**
     * The value of the Set-Cookie header that clears a session.
     *
     * The cookie is expired at once, so that the browser drops it. The attributes are the ones
     * of the cookie that opened the session: a browser only removes a cookie when the attributes
     * of the removal match the ones of the cookie.
     *
     * @param bool $secure Whether the request came in over HTTPS.
     */
    public static function clear(bool $secure): string
    {
        return self::NAME . '='
            . '; Path=/'
            . '; Max-Age=0'
            . '; Expires=Thu, 01 Jan 1970 00:00:00 GMT'
            . '; HttpOnly'
            . '; SameSite=Lax'
            . ($secure ? '; Secure' : '');
    }
}
