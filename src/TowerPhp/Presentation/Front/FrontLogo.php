<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The logo of the tower (MCT-0029, TOWER-6-THEME).
 *
 * The official logo is a static asset of the tower. The front serves it from a route of its own,
 * `/{repository}.mewmew/assets/logo`, and every page of the front shows it in its header.
 *
 * The themes may change the presentation of the logo through the style sheet alone: a dark theme
 * may put a white plate behind it. The artwork itself is never redrawn and never recoloured by
 * the tower.
 *
 * The class holds no rule of the tower. It is the place where the address and the markup of the
 * logo live, so that the renderers and the controller agree on them.
 */
final class FrontLogo
{
    /** The path of the asset, below the repository. */
    public const ASSET_SEGMENT = 'assets';

    /** The name of the file of the asset. */
    public const ASSET_NAME = 'logo';

    /** The media type of the asset. */
    public const CONTENT_TYPE = 'image/png';

    /** The alternative text of the logo. */
    public const ALT_TEXT = 'MeOwVERsE';

    /** The number of seconds the browser may keep the asset. */
    public const MAX_AGE = 31536000;

    /** The intrinsic width of the artwork, in pixels. */
    public const WIDTH = 720;

    /** The intrinsic height of the artwork, in pixels. */
    public const HEIGHT = 252;

    /**
     * The address of the logo of a repository.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     */
    public static function url(string $repository): string
    {
        return '/' . $repository . '.mewmew/' . self::ASSET_SEGMENT . '/' . self::ASSET_NAME;
    }

    /**
     * Whether the segments of a path address the logo.
     *
     * @param array<int, string> $segments The segments below the repository.
     */
    public static function addresses(array $segments): bool
    {
        return count($segments) === 2
            && $segments[0] === self::ASSET_SEGMENT
            && $segments[1] === self::ASSET_NAME;
    }

    /**
     * The markup of the logo of a repository.
     *
     * The intrinsic size of the artwork is 720 by 252 pixels, and the attributes of the image
     * carry it, so that the browser reserves the right place before the bytes arrive.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     */
    public static function markup(string $repository): string
    {
        return '<img class="logo" src="' . self::escape(self::url($repository)) . '"'
            . ' alt="' . self::escape(self::ALT_TEXT) . '"'
            . ' width="' . self::WIDTH . '" height="' . self::HEIGHT . '"'
            . ' loading="eager" decoding="async">';
    }

    /**
     * Escapes a text for the HTML document.
     */
    private static function escape(string $text): string
    {
        return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }
}
