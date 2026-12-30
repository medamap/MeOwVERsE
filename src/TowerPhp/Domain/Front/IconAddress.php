<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The address of an icon (TOWER-M2 design 5.4 and 6.3).
 *
 * An icon lives at `/{repository}.mewmew/assets/icon/{icon_id}`, and the address is the same in
 * the projection and in the delivery: the badge of the design 6.3 carries the `icon_url` of the
 * icon of the actor, and the route of the design 5.4 answers it.
 *
 * The class holds the derivation of the address alone, so that the projection and the delivery
 * never drift apart.
 */
final class IconAddress
{
    /** The path of the assets, below the repository. */
    public const ASSET_SEGMENT = 'assets';

    /** The name of the segment of the icons. */
    public const ICON_SEGMENT = 'icon';

    /**
     * The address of an icon of a repository.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param string $iconId The identification of the icon.
     */
    public static function url(string $repository, string $iconId): string
    {
        return '/' . $repository . '.mewmew/' . self::ASSET_SEGMENT . '/' . self::ICON_SEGMENT
            . '/' . $iconId;
    }
}
