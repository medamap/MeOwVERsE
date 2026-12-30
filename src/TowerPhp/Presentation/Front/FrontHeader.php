<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The header of the front of the tower (TOWER-8-HEADER).
 *
 * The header is the same band on every HTML page of the front. It holds three things:
 *
 * - the logo of the tower at the left, wrapped in a link to the top of the repository, so that a
 *   click on the logo always comes home,
 * - the account of the visitor at the right: a "sign in" link for an anonymous visitor, and a
 *   "sign out" link together with the round avatar of the viewer for a signed in one,
 * - the title of the repository and the shape of it, which the renderers add around this band.
 *
 * The class holds the markup and the addresses of the header. It holds no rule of the tower: the
 * viewer is told to it, and it draws what it is told.
 *
 * The sign out uses the route the controller implements (a GET on the segment `logout` of the
 * repository), and the sign in uses the route of the page of the sign in of the same repository.
 * Neither address is invented here: the segments are the ones of the controller.
 */
final class FrontHeader
{
    /** The segment of the route of the page of the sign in. */
    public const LOGIN_SEGMENT = 'login';

    /** The segment of the route of the sign out. */
    public const LOGOUT_SEGMENT = 'logout';

    /** The Japanese label of the link of the sign in. */
    public const SIGN_IN_LABEL = 'サインイン';

    /** The Japanese label of the link of the sign out. */
    public const SIGN_OUT_LABEL = 'サインアウト';

    /**
     * The name of the sign in, in English.
     *
     * The front speaks Japanese, and the label of the link does too. The name in English is the
     * accessible name of the link, so that a reader of the markup may tell the two links of the
     * account apart whatever language the page is drawn in.
     */
    public const SIGN_IN_NAME = 'Sign in';

    /**
     * The name of the sign out, in English.
     */
    public const SIGN_OUT_NAME = 'Sign out';

    /**
     * The markup of the band of the account of the visitor.
     *
     * An anonymous visitor sees the sign in alone. A signed in visitor sees the sign out and the
     * avatar, which carries the initial of the viewer.
     *
     * The avatar is a circle with the letter of the viewer in it. The markup keeps the letter in
     * an element of its own, so that a later ticket, which gives the accounts an image, may put
     * an image there without the header being restructured.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param FrontViewer|null $viewer The viewer of the page, or null when the visitor is anonymous.
     *
     * @return array<int, string>
     */
    public static function account(string $repository, ?FrontViewer $viewer): array
    {
        $lines = [];
        $lines[] = '<div class="header-account">';
        if ($viewer === null) {
            $lines[] = '<a class="header-signin" data-account="sign-in"'
                . ' aria-label="' . self::escape(self::SIGN_IN_NAME) . '"'
                . ' href="' . self::escape(self::loginUrl($repository)) . '">'
                . self::escape(self::SIGN_IN_LABEL) . '</a>';
        } else {
            $lines[] = '<a class="header-signout" data-account="sign-out"'
                . ' aria-label="' . self::escape(self::SIGN_OUT_NAME) . '"'
                . ' href="' . self::escape(self::logoutUrl($repository)) . '">'
                . self::escape(self::SIGN_OUT_LABEL) . '</a>';
            $lines = array_merge($lines, self::avatar($repository, $viewer));
        }
        $lines[] = '</div>';
        return $lines;
    }

    /**
     * The markup of the avatar of the viewer.
     *
     * The avatar is the round icon at the top right of the front. A viewer that has an icon
     * sees the image of it (TOWER-M2 design 5.4 and 5.6); a viewer that has none sees the first
     * character of the name of the viewer in the circle.
     *
     * The two are never drawn at the same time: the image replaces the letter, and the letter
     * replaces the image. The image covers the circle, and the letter is the fallback of the
     * circle (design 5.6).
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param FrontViewer $viewer The viewer of the page.
     *
     * @return array<int, string>
     */
    private static function avatar(string $repository, FrontViewer $viewer): array
    {
        $lines = [];
        $lines[] = '<span class="header-avatar" data-avatar="viewer"'
            . ' aria-hidden="true">';

        $iconId = $viewer->iconId;
        if ($iconId !== null && $iconId !== '') {
            $lines[] = FrontIconAsset::markup($repository, $iconId);
        } else {
            $lines[] = '<span class="header-avatar-letter">'
                . self::escape($viewer->initial()) . '</span>';
        }

        $lines[] = '</span>';
        return $lines;
    }

    /**
     * The markup of the logo of the tower, wrapped in a link to the top of the repository.
     *
     * A click on the logo returns to the top page of the repository.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     *
     * @return array<int, string>
     */
    public static function logo(string $repository): array
    {
        return [
            '<div class="header-logo">',
            '<a class="header-logo-link" data-logo="home" href="' . self::escape(self::topUrl($repository)) . '">'
                . FrontLogo::markup($repository) . '</a>',
            '</div>',
        ];
    }

    /**
     * The address of the top of the repository.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     */
    public static function topUrl(string $repository): string
    {
        return '/' . $repository . '.mewmew';
    }

    /**
     * The address of the page of the sign in of the repository.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     */
    public static function loginUrl(string $repository): string
    {
        return self::topUrl($repository) . '/' . self::LOGIN_SEGMENT;
    }

    /**
     * The address of the sign out of the repository.
     *
     * The route is the one the controller implements: a GET on the segment `logout` of the
     * repository.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     */
    public static function logoutUrl(string $repository): string
    {
        return self::topUrl($repository) . '/' . self::LOGOUT_SEGMENT;
    }

    /**
     * Escapes a text for the HTML document.
     */
    private static function escape(string $text): string
    {
        return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }
}
