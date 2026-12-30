<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

/**
 * The outcome of an upload of an icon (TOWER-M2 design 5.4 and 5.7).
 *
 * The outcome is one of the answers of the design, and the reason codes are the ones the design
 * fixes:
 *
 * - `ok` — the icon was uploaded. The answer carries the identification of the icon.
 * - `unauthorized` — there is no credential at all. The answer is a 401.
 * - `permission_denied` — the credential went through, but the caller may not change the icon of
 *   that user. The answer is a 403.
 * - `invalid_icon` — the bytes are not an image the tower accepts. The answer is a 400
 *   (design 5.4).
 * - `not_found` — the user is not in the tower. The answer is a 404.
 */
final class IconUploadOutcome
{
    /** The outcome of an upload that succeeded. */
    public const OUTCOME_OK = 'ok';

    /** The outcome of an upload whose request carried no credential at all. */
    public const OUTCOME_UNAUTHORIZED = 'unauthorized';

    /** The outcome of an upload the caller is not allowed to do. */
    public const OUTCOME_PERMISSION_DENIED = 'permission_denied';

    /** The outcome of an upload whose bytes the tower refuses (design 5.4). */
    public const OUTCOME_INVALID_ICON = 'invalid_icon';

    /** The outcome of an upload whose user is not in the tower. */
    public const OUTCOME_NOT_FOUND = 'not_found';

    /**
     * @param string $outcome One of the OUTCOME_* constants.
     * @param string $reason The reason code of the refusal, or an empty string when the upload
     *                       succeeded.
     * @param string $detail The message of the refusal, or an empty string.
     * @param string $iconId The identification of the icon that was uploaded, or an empty string.
     */
    private function __construct(
        public readonly string $outcome,
        public readonly string $reason = '',
        public readonly string $detail = '',
        public readonly string $iconId = '',
    ) {
    }

    /**
     * The outcome of an upload that succeeded.
     *
     * @param string $iconId The identification of the icon.
     */
    public static function ok(string $iconId): self
    {
        return new self(self::OUTCOME_OK, '', '', $iconId);
    }

    /**
     * The outcome of an upload whose request carried no credential.
     */
    public static function unauthorized(string $detail = 'The request carries no credential.'): self
    {
        return new self(self::OUTCOME_UNAUTHORIZED, 'unauthorized', $detail);
    }

    /**
     * The outcome of an upload the caller is not allowed to do.
     *
     * @param string $detail The message of the refusal.
     */
    public static function permissionDenied(string $detail): self
    {
        return new self(self::OUTCOME_PERMISSION_DENIED, 'permission_denied', $detail);
    }

    /**
     * The outcome of an upload whose bytes the tower refuses.
     *
     * @param string $detail The message of the refusal.
     */
    public static function invalidIcon(string $detail): self
    {
        return new self(self::OUTCOME_INVALID_ICON, self::REASON_INVALID_ICON, $detail);
    }

    /**
     * The outcome of an upload whose user is not in the tower.
     *
     * @param string $detail The message of the refusal.
     */
    public static function notFound(string $detail): self
    {
        return new self(self::OUTCOME_NOT_FOUND, 'not_found', $detail);
    }

    /**
     * The reason code of the refusal of the upload.
     */
    public const REASON_INVALID_ICON = 'invalid_icon';

    /**
     * Whether the upload succeeded.
     */
    public function succeeded(): bool
    {
        return $this->outcome === self::OUTCOME_OK;
    }

    /**
     * The HTTP status of the outcome.
     */
    public function status(): int
    {
        return match ($this->outcome) {
            self::OUTCOME_OK => 200,
            self::OUTCOME_UNAUTHORIZED => 401,
            self::OUTCOME_PERMISSION_DENIED => 403,
            self::OUTCOME_INVALID_ICON => 400,
            self::OUTCOME_NOT_FOUND => 404,
            default => 400,
        };
    }
}
