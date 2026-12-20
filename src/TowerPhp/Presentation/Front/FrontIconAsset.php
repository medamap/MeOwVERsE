<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Domain\Front\IconAddress;

/**
 * The delivery of the icons of the front (TOWER-M2 design 5.4).
 *
 * The tower serves an icon from a route of its own, `/{repository}.mewmew/assets/icon/{icon_id}`,
 * and the icon is answered without an authentication: an icon is a face, and not a secret (design
 * 5.4).
 *
 * The identification of an icon is 16 hex digits, and the route checks the shape of it before it
 * opens a file: a path is never guessed from an arbitrary text (design 5.4).
 *
 * The class holds the address and the markup of the icon, so that the controller and the renderers
 * agree on them. The address itself is derived by `IconAddress`, so that the projection of the
 * badges of the design 6.3 carries the very same address (design 6.3).
 */
final class FrontIconAsset
{
    /** The path of the assets, below the repository. */
    public const ASSET_SEGMENT = IconAddress::ASSET_SEGMENT;

    /** The name of the segment of the icons. */
    public const ICON_SEGMENT = IconAddress::ICON_SEGMENT;

    /** The number of seconds the browser may keep an icon. */
    public const MAX_AGE = 86400;

    /**
     * The address of an icon of a repository.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param string $iconId The identification of the icon.
     */
    public static function url(string $repository, string $iconId): string
    {
        return IconAddress::url($repository, $iconId);
    }

    /**
     * Whether the segments of a path address an icon.
     *
     * The path of an icon has three segments below the repository: `assets`, `icon` and the
     * identification. The logo has two, so the two are told apart by their shape.
     *
     * @param array<int, string> $segments The segments below the repository.
     */
    public static function addresses(array $segments): bool
    {
        return count($segments) === 3
            && $segments[0] === self::ASSET_SEGMENT
            && $segments[1] === self::ICON_SEGMENT;
    }

    /**
     * The identification of the icon the segments address, or null when they address none.
     *
     * @param array<int, string> $segments The segments below the repository.
     */
    public static function iconIdOf(array $segments): ?string
    {
        if (!self::addresses($segments)) {
            return null;
        }
        return $segments[2];
    }

    /**
     * The markup of the image of an icon.
     *
     * The image fills the round of the avatar, and it hides the letter behind it: the two are
     * never drawn at the same time (design 5.6).
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param string $iconId The identification of the icon.
     */
    public static function markup(string $repository, string $iconId): string
    {
        return '<img class="header-avatar-image" src="' . self::escape(self::url($repository, $iconId))
            . '" alt="" width="32" height="32" loading="lazy" decoding="async">';
    }

    /**
     * Escapes a text for the HTML document.
     */
    private static function escape(string $text): string
    {
        return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }
}
