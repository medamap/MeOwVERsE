<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The outcome of an operation on the users of the front (TOWER-M2 design 3.3).
 *
 * The outcome is one of the answers of the design 3.6, and the reason codes are the ones the
 * design fixes:
 *
 * - `ok` — the operation succeeded. The answer carries the summary of the user.
 * - `unauthorized` — there is no credential at all. The answer is a 401.
 * - `permission_denied` — the credential went through, but the caller is not allowed to do this.
 *   The answer is a 403, and it is not a 401: the difference between the two is the difference
 *   between an authentication and an authorization (design 3.3.1 and 3.6).
 * - `invalid_request` — the shape of the request is wrong. The reason tells which part of it
 *   was wrong.
 * - `user_name_taken` — the user name is taken already. The answer is a 400.
 * - `invalid_role` — the role is one the tower does not know. The answer is a 400.
 * - `invalid_stage` — the stage is one the tower does not know. The answer is a 400
 *   (TOWER-11-DISCLOSURE-STAGES design 3.5).
 * - `not_found` — the user is not in the tower. The answer is a 404.
 * - `last_administrator` — the operation would take the last administrator away. The answer is a
 *   409.
 * - `self_delete_forbidden` — the administrator tried to delete itself. The answer is a 400.
 */
final class UserOperationOutcome
{
    /** The outcome of an operation that succeeded. */
    public const OUTCOME_OK = 'ok';

    /** The outcome of an operation whose request carried no credential at all. */
    public const OUTCOME_UNAUTHORIZED = 'unauthorized';

    /** The outcome of an operation the caller is not allowed to do. */
    public const OUTCOME_PERMISSION_DENIED = 'permission_denied';

    /** The outcome of an operation whose request is malformed. */
    public const OUTCOME_INVALID_REQUEST = 'invalid_request';

    /** The outcome of an operation whose user name is taken already. */
    public const OUTCOME_USER_NAME_TAKEN = 'user_name_taken';

    /** The outcome of an operation whose role is unknown. */
    public const OUTCOME_INVALID_ROLE = 'invalid_role';

    /** The outcome of an operation whose stage is unknown. */
    public const OUTCOME_INVALID_STAGE = 'invalid_stage';

    /** The outcome of an operation whose user is not in the tower. */
    public const OUTCOME_NOT_FOUND = 'not_found';

    /** The outcome of an operation that would take the last administrator away. */
    public const OUTCOME_LAST_ADMINISTRATOR = 'last_administrator';

    /** The outcome of an operation that tried to delete the administrator itself. */
    public const OUTCOME_SELF_DELETE_FORBIDDEN = 'self_delete_forbidden';

    /**
     * @param string $outcome One of the OUTCOME_* constants.
     * @param string $reason The reason code of the refusal, or an empty string when the
     *                       operation succeeded.
     * @param string $detail The message of the refusal, or an empty string.
     * @param UserSummary|null $user The summary of the user the operation was about, or null when
     *                                the operation was refused before the user was read.
     * @param string $deleted The identity of the user that was deleted, or an empty string.
     * @param array<int, UserSummary> $users The summaries of the users the operation was about,
     *                                       or an empty list.
     */
    private function __construct(
        public readonly string $outcome,
        public readonly string $reason = '',
        public readonly string $detail = '',
        public readonly ?UserSummary $user = null,
        public readonly string $deleted = '',
        public readonly array $users = [],
    ) {
    }

    /**
     * The outcome of an operation that succeeded.
     *
     * @param UserSummary $user The summary of the user.
     */
    public static function ok(UserSummary $user): self
    {
        return new self(self::OUTCOME_OK, '', '', $user);
    }

    /**
     * The outcome of an operation that read a list of users.
     *
     * @param array<int, UserSummary> $users The summaries of the users.
     */
    public static function listOf(array $users): self
    {
        return new self(self::OUTCOME_OK, '', '', null, '', $users);
    }

    /**
     * The outcome of an operation that deleted a user.
     *
     * @param string $userId The identity of the user that was deleted.
     */
    public static function deleted(string $userId): self
    {
        return new self(self::OUTCOME_OK, '', '', null, $userId);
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
     * The outcome of an operation whose user name is taken already.
     */
    public static function userNameTaken(): self
    {
        return new self(
            self::OUTCOME_USER_NAME_TAKEN,
            'user_name_taken',
            'The user name is taken already.',
        );
    }

    /**
     * The outcome of an operation whose role is unknown.
     */
    public static function invalidRole(): self
    {
        return new self(
            self::OUTCOME_INVALID_ROLE,
            'invalid_role',
            'The role is not one the tower knows.',
        );
    }

    /**
     * The outcome of an operation whose stage is unknown.
     */
    public static function invalidStage(): self
    {
        return new self(
            self::OUTCOME_INVALID_STAGE,
            'invalid_stage',
            'The stage is not one the tower knows.',
        );
    }

    /**
     * The outcome of an operation whose user is not in the tower.
     */
    public static function notFound(): self
    {
        return new self(
            self::OUTCOME_NOT_FOUND,
            'not_found',
            'The tower holds no user of that name.',
        );
    }

    /**
     * The outcome of an operation that would take the last administrator away.
     */
    public static function lastAdministrator(): self
    {
        return new self(
            self::OUTCOME_LAST_ADMINISTRATOR,
            'last_administrator',
            'The tower must hold an administrator.',
        );
    }

    /**
     * The outcome of an operation that tried to delete the administrator itself.
     */
    public static function selfDeleteForbidden(): self
    {
        return new self(
            self::OUTCOME_SELF_DELETE_FORBIDDEN,
            'self_delete_forbidden',
            'A user may not delete itself.',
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
            self::OUTCOME_LAST_ADMINISTRATOR => 409,
            default => 400,
        };
    }
}
