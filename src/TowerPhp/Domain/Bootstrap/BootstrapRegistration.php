<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Bootstrap;

/**
 * The outcome of a registration of the first administrator (TOWER-M2 design 3.2.1).
 *
 * The outcome is one of four answers, and the reason codes of the three refusals are the ones
 * the design fixes:
 *
 * - `registered` — the administrator was registered. The answer carries the session token that
 *   was opened for it.
 * - `administrator_exists` — an administrator was registered already. The answer is a 409, and
 *   it is decided BEFORE the credential is read, so that a successful credential is never
 *   leaked (design 3.2.1 and 8.2).
 * - `bootstrap_unavailable` — the credential does not match, or the file is missing, or the file
 *   is turned off. The answer is a 401, and it does not tell which of the three it was.
 * - `invalid_request` — the shape of the request is wrong. The reason tells which part of the
 *   shape it was.
 */
final class BootstrapRegistration
{
    /** The reason code of a registration that succeeded. */
    public const OUTCOME_REGISTERED = 'registered';

    /** The reason code of a registration that found an administrator in the tower already. */
    public const OUTCOME_ADMINISTRATOR_EXISTS = 'administrator_exists';

    /** The reason code of a registration whose bootstrap credential may not be used. */
    public const OUTCOME_UNAVAILABLE = 'bootstrap_unavailable';

    /** The reason code of a registration whose request is malformed. */
    public const OUTCOME_INVALID_REQUEST = 'invalid_request';

    /** The reason code of a registration whose user name is taken already. */
    public const REASON_USER_NAME_TAKEN = 'user_name_taken';

    /**
     * @param string $outcome One of the OUTCOME_* constants.
     * @param string $reason The reason code of the refusal, or an empty string when the
     *                       registration succeeded.
     * @param string $detail The message of the refusal, or an empty string.
     * @param string $userId The identity of the administrator that was registered.
     * @param string $userName The user name of the administrator that was registered.
     * @param string $displayName The display name of the administrator that was registered.
     * @param string $sessionToken The token of the session that was opened for the
     *                             administrator.
     * @param array<int, string> $domainIds The domains the administrator is responsible for.
     */
    private function __construct(
        public readonly string $outcome,
        public readonly string $reason = '',
        public readonly string $detail = '',
        public readonly string $userId = '',
        public readonly string $userName = '',
        public readonly string $displayName = '',
        public readonly string $sessionToken = '',
        public readonly array $domainIds = [],
    ) {
    }

    /**
     * The outcome of a registration that succeeded.
     *
     * @param string $userId The identity of the administrator.
     * @param string $userName The user name of the administrator.
     * @param string $displayName The display name of the administrator.
     * @param string $sessionToken The token of the session that was opened for it.
     * @param array<int, string> $domainIds The domains the administrator is responsible for.
     */
    public static function registered(
        string $userId,
        string $userName,
        string $displayName,
        string $sessionToken,
        array $domainIds = [],
    ): self {
        return new self(
            self::OUTCOME_REGISTERED,
            '',
            '',
            $userId,
            $userName,
            $displayName,
            $sessionToken,
            $domainIds,
        );
    }

    /**
     * The outcome of a registration that found an administrator in the tower already.
     */
    public static function administratorExists(): self
    {
        return new self(
            self::OUTCOME_ADMINISTRATOR_EXISTS,
            self::OUTCOME_ADMINISTRATOR_EXISTS,
            'The tower holds an administrator already.',
        );
    }

    /**
     * The outcome of a registration whose bootstrap credential may not be used.
     *
     * The detail never tells whether the file is missing, turned off or mismatched.
     */
    public static function unavailable(): self
    {
        return new self(
            self::OUTCOME_UNAVAILABLE,
            self::OUTCOME_UNAVAILABLE,
            'The bootstrap credential is not available.',
        );
    }

    /**
     * The outcome of a registration whose request is malformed.
     *
     * @param string $reason The reason code of the refusal.
     * @param string $detail The message of the refusal.
     */
    public static function invalidRequest(string $reason, string $detail): self
    {
        return new self(self::OUTCOME_INVALID_REQUEST, $reason, $detail);
    }

    /** Whether the registration succeeded. */
    public function succeeded(): bool
    {
        return $this->outcome === self::OUTCOME_REGISTERED;
    }

    /** The wire form of a registration that succeeded. */
    public function toWire(): array
    {
        return [
            'status' => 'ok',
            'user_id' => $this->userId,
            'user_name' => $this->userName,
            'role' => \MeOwVERsE\TowerPhp\Domain\Front\FrontUser::ROLE_BOSS,
            'display_name' => $this->displayName,
            'session_token' => $this->sessionToken,
            'bootstrap_consumed' => true,
        ];
    }
}
