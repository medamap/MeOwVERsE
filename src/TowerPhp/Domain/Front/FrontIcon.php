<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The icon of an account of the front (TOWER-M2 design 5.4).
 *
 * The icon is an image the tower keeps as a file of its own. The tower keeps the bytes in the
 * data directory and keeps the identification of it in the row of the account: the `icon_id` is
 * the first 16 hex digits of the SHA-256 of the bytes, and the path of the file is derived from
 * that identification alone (design 5.4).
 *
 * The value holds the bytes of the icon and the format they are in. The format is decided by the
 * bytes themselves and not by the name of the file the sender sent: the tower looks at the magic
 * number and at the image header, and it refuses everything that is neither a PNG nor a JPEG
 * (design 5.4).
 */
final class FrontIcon
{
    /** The format of an icon that is a PNG. */
    public const FORMAT_PNG = 'png';

    /** The format of an icon that is a JPEG. */
    public const FORMAT_JPEG = 'jpeg';

    /** The magic number of a PNG. */
    public const PNG_MAGIC = "\x89PNG\r\n\x1a\n";

    /** The magic number of a JPEG. */
    public const JPEG_MAGIC = "\xFF\xD8\xFF";

    /** The most number of bytes an icon may hold. */
    public const MAXIMUM_BYTES = 524288;

    /** The most number of pixels the width of an icon may hold. */
    public const MAXIMUM_WIDTH = 512;

    /** The most number of pixels the height of an icon may hold. */
    public const MAXIMUM_HEIGHT = 512;

    /** The number of hex digits of an icon id. */
    public const ID_LENGTH = 16;

    /**
     * @param string $bytes The bytes of the icon.
     * @param string $format The format of the icon: `png` or `jpeg`.
     */
    private function __construct(
        public readonly string $bytes,
        public readonly string $format,
    ) {
    }

    /**
     * The identification of an icon: the first 16 hex digits of the SHA-256 of its bytes.
     *
     * The identification is a pure function of the bytes, so the same bytes uploaded twice give
     * the same identification and the same file (design 5.4).
     *
     * @param string $bytes The bytes of the icon.
     */
    public static function idOf(string $bytes): string
    {
        return substr(hash('sha256', $bytes), 0, self::ID_LENGTH);
    }

    /**
     * The identification of this icon.
     */
    public function id(): string
    {
        return self::idOf($this->bytes);
    }

    /**
     * The extension of the file of this icon: `png` or `jpg`.
     *
     * The extension follows the format the bytes are in, and not the name of the file the sender
     * sent (design 5.4).
     */
    public function extension(): string
    {
        return $this->format === self::FORMAT_PNG ? 'png' : 'jpg';
    }

    /**
     * The media type of this icon: `image/png` or `image/jpeg`.
     */
    public function contentType(): string
    {
        return $this->format === self::FORMAT_PNG ? 'image/png' : 'image/jpeg';
    }

    /**
     * Whether the bytes are an icon the tower accepts.
     *
     * The tower looks at the bytes and at nothing else (design 5.4):
     *
     * 1. the size is at most 512 KiB,
     * 2. the magic number says PNG or JPEG,
     * 3. the image header of the format is readable, and it says the size is at most 512 by 512.
     *
     * A GIF and an SVG are refused: a GIF buys the trouble of the normalization, and an SVG may
     * carry a script.
     *
     * @param string $bytes The bytes of the candidate.
     */
    public static function isAcceptable(string $bytes): bool
    {
        if ($bytes === '' || strlen($bytes) > self::MAXIMUM_BYTES) {
            return false;
        }
        if (!self::hasKnownMagic($bytes)) {
            return false;
        }
        $size = @getimagesizefromstring($bytes);
        if ($size === false || !is_array($size)) {
            return false;
        }
        $width = (int) ($size[0] ?? 0);
        $height = (int) ($size[1] ?? 0);
        if ($width <= 0 || $height <= 0) {
            return false;
        }
        return $width <= self::MAXIMUM_WIDTH && $height <= self::MAXIMUM_HEIGHT;
    }

    /**
     * The icon of the bytes, or null when the bytes are not an icon the tower accepts.
     *
     * @param string $bytes The bytes of the candidate.
     */
    public static function of(string $bytes): ?self
    {
        if (!self::isAcceptable($bytes)) {
            return null;
        }
        return new self($bytes, self::formatOf($bytes));
    }

    /**
     * The format of the bytes, by their magic number.
     *
     * @param string $bytes The bytes of the image.
     */
    public static function formatOf(string $bytes): string
    {
        return self::hasMagic($bytes, self::PNG_MAGIC) ? self::FORMAT_PNG : self::FORMAT_JPEG;
    }

    /**
     * Whether the bytes carry the magic number of a format the tower knows.
     *
     * @param string $bytes The bytes of the image.
     */
    public static function hasKnownMagic(string $bytes): bool
    {
        return self::hasMagic($bytes, self::PNG_MAGIC) || self::hasMagic($bytes, self::JPEG_MAGIC);
    }

    /**
     * Whether the bytes carry the given magic number.
     *
     * @param string $bytes The bytes of the image.
     * @param string $magic The magic number to look for.
     */
    private static function hasMagic(string $bytes, string $magic): bool
    {
        return str_starts_with($bytes, $magic);
    }

    /**
     * Whether an identification is one the tower accepts.
     *
     * The identification is 16 hex digits, and nothing else: the shape is checked before the file
     * is opened, so that a path is never guessed (design 5.4).
     *
     * @param string $iconId The identification of an icon.
     */
    public static function isValidId(string $iconId): bool
    {
        return preg_match('/^[0-9a-f]{' . self::ID_LENGTH . '}$/', $iconId) === 1;
    }
}
