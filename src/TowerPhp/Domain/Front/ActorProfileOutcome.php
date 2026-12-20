<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The outcome of an operation on the actor profiles (TOWER-M2 design 5.7).
 *
 * The outcome is one of the answers of the design 3.6, and the reason codes are the ones the
 * design fixes:
 *
 * - `ok` — the operation succeeded. The answer carries the profile.
 * - `unauthorized` — there is no credential at all. The answer is a 401.
 * - `permission_denied` — the credential went through, but the caller is not allowed to do this.
 *   The answer is a 403, and it is not a 401: the difference between the two is the difference
 *   between an authentication and an authorization (design 3.3.1 and 3.6).
 * - `invalid_request` — the shape of the request is wrong. The reason tells which part of it was
 *   wrong.
 * - `not_found` — the actor profile is not in the ledger. The answer is a 404.
 *
 * The service holds no rule of the HTTP: it answers in outcomes, and the controller turns them
 * into responses.
 */
final class ActorProfileOutcome
{
    /** The outcome of an operation that succeeded. */
    public const OUTCOME_OK = 'ok';

    /** The outcome of an operation whose request carried no credential at all. */
    public const OUTCOME_UNAUTHORIZED = 'unauthorized';

    /** The outcome of an operation the caller is not allowed to do. */
    public const OUTCOME_PERMISSION_DENIED = 'permission_denied';

    /** The outcome of an operation whose request is malformed. */
    public const OUTCOME_INVALID_REQUEST = 'invalid_request';

    /** The outcome of an operation whose actor profile is not in the ledger. */
    public const OUTCOME_NOT_FOUND = 'not_found';

    /**
     * @param string $outcome One of the OUTCOME_* constants.
     * @param string $reason The reason code of the refusal, or an empty string when the
     *                       operation succeeded.
     * @param string $detail The message of the refusal, or an empty string.
     * @param ActorProfile|null $profile The profile the operation was about, or null when the
     *                                  operation was refused before the profile was read.
     * @param array<int, ActorProfile> $profiles The profiles the operation was about, or an empty
     *                                           list.
     */
    private function __construct(
        public readonly string $outcome,
        public readonly string $reason = '',
        public readonly string $detail = '',
        public readonly ?ActorProfile $profile = null,
        public readonly array $profiles = [],
    ) {
    }

    /**
     * The outcome of an operation that succeeded.
     *
     * @param ActorProfile $profile The profile the operation was about.
     */
    public static function ok(ActorProfile $profile): self
    {
        return new self(self::OUTCOME_OK, '', '', $profile);
    }

    /**
     * The outcome of an operation that read a list of profiles.
     *
     * @param array<int, ActorProfile> $profiles The profiles.
     */
    public static function listOf(array $profiles): self
    {
        return new self(self::OUTCOME_OK, '', '', null, $profiles);
    }

    /**
     * The outcome of an operation whose request carried no credential at all.
     */
    public static function unauthorized(): self
    {
        return new self(
            self::OUTCOME_UNAUTHORIZED,
            'unauthorized',
            'The request carries no credential of a user.',
        );
    }

    /**
     * The outcome of an operation the caller is not allowed to do.
     *
     * @param string $detail The message of the refusal.
     */
    public static function permissionDenied(string $detail): self
    {
        return new self(self::OUTCOME_PERMISSION_DENIED, 'permission_denied', $detail);
    }

    /**
     * The outcome of an operation whose request is malformed.
     *
     * @param string $reason The reason code of the refusal.
     * @param string $detail The message of the refusal.
     */
    public static function invalidRequest(string $reason, string $detail): self
    {
        return new self(self::OUTCOME_INVALID_REQUEST, $reason, $detail);
    }

    /**
     * The outcome of an operation whose actor profile is not in the ledger.
     */
    public static function notFound(): self
    {
        return new self(
            self::OUTCOME_NOT_FOUND,
            'not_found',
            'The ledger holds no actor profile of that identity.',
        );
    }

    /** Whether the operation succeeded. */
    public function succeeded(): bool
    {
        return $this->outcome === self::OUTCOME_OK;
    }

    /**
     * The HTTP status the outcome answers with.
     */
    public function status(): int
    {
        return match ($this->outcome) {
            self::OUTCOME_OK => 200,
            self::OUTCOME_UNAUTHORIZED => 401,
            self::OUTCOME_PERMISSION_DENIED => 403,
            self::OUTCOME_NOT_FOUND => 404,
            default => 400,
        };
    }
}
