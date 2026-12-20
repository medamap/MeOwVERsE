<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Front;

use MeOwVERsE\TowerPhp\Domain\Front\FrontIcon;

/**
 * The store of the icons of the front (TOWER-M2 design 5.4).
 *
 * The icon of an account is a file of the tower, and it lives under the data directory of the
 * repository: `data/icons/{icon_id}.{ext}`. The name of the file is the identification of the
 * icon and nothing else, so the path of the file is a pure function of the identification
 * (design 5.4).
 *
 * The database holds no path: the row of the account holds the identification, and the tower
 * derives the path from it. The identification is the first 16 hex digits of the SHA-256 of the
 * bytes, so the same bytes uploaded twice give the same file, and the icons are shared by every
 * account that holds the same bytes.
 */
final class IconStore
{
    /** The name of the directory of the icons, under the data directory. */
    public const DIRECTORY_NAME = 'icons';

    /** The extension of a file of a PNG icon. */
    public const PNG_EXTENSION = 'png';

    /** The extension of a file of a JPEG icon. */
    public const JPEG_EXTENSION = 'jpg';

    private readonly string $directory;

    /**
     * @param string $directory The directory the icons live in.
     */
    public function __construct(string $directory)
    {
        $this->directory = rtrim($directory, DIRECTORY_SEPARATOR);
    }

    /**
     * The directory the icons live in.
     */
    public function directory(): string
    {
        return $this->directory;
    }

    /**
     * The path of the file of an icon, derived from its identification.
     *
     * The identification is checked before the path is built, so that a path is never guessed
     * from an arbitrary text (design 5.4).
     *
     * @param string $iconId The identification of the icon.
     *
     * @return string|null The path, or null when the identification is not one the tower accepts.
     */
    public function pathOf(string $iconId): ?string
    {
        if (!FrontIcon::isValidId($iconId)) {
            return null;
        }
        foreach ([self::PNG_EXTENSION, self::JPEG_EXTENSION] as $extension) {
            $path = $this->directory . DIRECTORY_SEPARATOR . $iconId . '.' . $extension;
            if (is_file($path)) {
                return $path;
            }
        }
        return null;
    }

    /**
     * Writes an icon and returns the identification of it.
     *
     * The bytes are written to the file of the identification, and the directory is created when
     * it is missing. The bytes of an icon that is already there are the same, so writing them
     * again changes nothing.
     *
     * @param FrontIcon $icon The icon.
     */
    public function write(FrontIcon $icon): string
    {
        $iconId = $icon->id();
        if (!is_dir($this->directory)) {
            @mkdir($this->directory, 0o775, true);
        }
        $path = $this->directory . DIRECTORY_SEPARATOR . $iconId . '.' . $icon->extension();
        $written = @file_put_contents($path, $icon->bytes);
        if ($written === false) {
            throw new \RuntimeException('The tower could not write the icon ' . $iconId . '.');
        }
        return $iconId;
    }

    /**
     * The bytes of an icon and the media type of it, or null when the tower holds no such icon.
     *
     * @param string $iconId The identification of the icon.
     *
     * @return array{bytes: string, contentType: string}|null
     */
    public function read(string $iconId): ?array
    {
        $path = $this->pathOf($iconId);
        if ($path === null) {
            return null;
        }
        $bytes = @file_get_contents($path);
        if ($bytes === false) {
            return null;
        }
        $extension = strtolower((string) pathinfo($path, PATHINFO_EXTENSION));
        $contentType = $extension === self::PNG_EXTENSION ? 'image/png' : 'image/jpeg';
        return ['bytes' => $bytes, 'contentType' => $contentType];
    }
}
