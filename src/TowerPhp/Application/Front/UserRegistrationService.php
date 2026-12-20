<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

use MeOwVERsE\TowerPhp\Domain\Front\ActorNamespace;
use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;
use MeOwVERsE\TowerPhp\Domain\Front\UserOperationOutcome;
use MeOwVERsE\TowerPhp\Domain\Front\UserOperator;
use MeOwVERsE\TowerPhp\Domain\Front\UserSummary;
use MeOwVERsE\TowerPhp\Domain\Repositories\IRepositoryRegistry;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccount;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccountStore;

/**
 * The service of the registration and of the administration of the users of the front
 * (TOWER-M2 design 3.3, 3.4 and 3.5).
 *
 * The service holds the rules of the users:
 *
 * - only an administrator registers a user, and only an administrator reads the list of the
 *   users (design 3.3.1 and 3.3.2),
 * - a registration never makes a second administrator: the second one is made by a promotion
 *   with a PATCH (design 3.3.1 and 3.4),
 * - a plain member without a role does not exist: the roles of the design 3.4 are the whole
 *   list,
 * - the hash of a password never leaves the store of the accounts (design 3.3.2 and 8.1),
 * - the last administrator is never taken away (design 3.3.4 and 3.3.5),
 * - the deletion of a user takes its sessions away with it (design 3.3.5 and 8.7).
 *
 * The service holds no rule of the HTTP: it answers in outcomes, and the controller turns them
 * into responses.
 */
final class UserRegistrationService
{
    /** The reason code of a user name that is taken already. */
    public const REASON_USER_NAME_TAKEN = 'user_name_taken';

    /** The reason code of a role the tower does not know. */
    public const REASON_INVALID_ROLE = 'invalid_role';

    /** The reason code of a stage the tower does not know (TOWER-11-DISCLOSURE-STAGES). */
    public const REASON_INVALID_STAGE = 'invalid_stage';

    /** The reason code of a user that may not delete itself. */
    public const REASON_SELF_DELETE_FORBIDDEN = 'self_delete_forbidden';

    /** The reason code of an operation that would take the last administrator away. */
    public const REASON_LAST_ADMINISTRATOR = 'last_administrator';

    /** The least number of characters a password of a user holds. */
    public const PASSWORD_MINIMUM = 8;

    /** The most number of characters a password of a user holds. */
    public const PASSWORD_MAXIMUM = 128;

    /** The least number of characters a user name of a user holds. */
    public const USER_NAME_MINIMUM = 3;

    /** The most number of characters a user name of a user holds. */
    public const USER_NAME_MAXIMUM = 32;

    /** The most number of characters a self introduction of a user holds (TOWER-M2 design 5.1). */
    public const BIO_MAXIMUM = 500;

    /** The role a registration names when the request does not name one. */
    public const DEFAULT_ROLE = FrontUser::ROLE_DELEGATE_OWNER;

    public function __construct(
        private readonly LocalAccountStore $accounts,
        private readonly ?ActorProfileService $actors = null,
        private readonly ?IRepositoryRegistry $repositories = null,
    ) {
    }

    /**
     * Registers a user (design 3.3.1).
     *
     * The order of the decisions is the rule of the design:
     *
     * 1. the caller is asked whether it may register a user at all. A caller that is not an
     *    administrator is refused with a 403 `permission_denied`, and not with a 401: the
     *    credential went through, and the difference between the two is the difference between
     *    an authentication and an authorization (design 3.3.1 and 3.6).
     * 2. the shape of the request is checked. The role must be one a registration may name, and
     *    the `boss` role is not one of them (design 3.3.1 and 3.4).
     * 3. the user name must not be taken. A taken user name is a 400 `user_name_taken` and not a
     *    409: the 409 is the one of the administrator that is registered already (design 3.3.1).
     * 4. the account is written and the answer carries no session token: the user that was
     *    registered signs in on its own (design 3.3.1).
     *
     * @param UserOperator $operator The caller.
     * @param array<string, mixed> $request The body of the request.
     */
    public function register(UserOperator $operator, array $request): UserOperationOutcome
    {
        if (!$operator->mayAdministerUsers()) {
            return UserOperationOutcome::permissionDenied(
                'Only an administrator may register a user.',
            );
        }

        $userName = self::text($request, 'user_name');
        $password = self::text($request, 'password');
        $displayName = self::text($request, 'display_name');
        $role = self::text($request, 'role');
        $domainIds = self::textList($request, 'domain_ids') ?? [];
        $stage = self::stageOf($request);
        // The bio is one of the fields of the profile (TOWER-M2 design 5.1): a registration that
        // does not name it registers the user without a bio.
        $bio = self::text($request, 'bio') ?? '';

        if ($userName === null || !self::isValidUserName($userName)) {
            return UserOperationOutcome::invalidRequest(
                'invalid_request',
                'The user name holds 3 to 32 characters of lowercase letters, digits, hyphens and underscores.',
            );
        }
        if ($password === null || !self::isValidPassword($password)) {
            return UserOperationOutcome::invalidRequest(
                'invalid_request',
                'The password holds 8 to 128 characters.',
            );
        }
        if ($role === null || trim($role) === '') {
            $role = self::DEFAULT_ROLE;
        }
        if (!FrontUser::isRegisterableRole($role)) {
            // The `boss` role is not one of them. A registration never makes an administrator:
            // the second one is made by a promotion with a PATCH (design 3.3.1 and 3.4).
            return UserOperationOutcome::invalidRole();
        }
        if ($stage === false) {
            // The stage is one the tower does not know (TOWER-11-DISCLOSURE-STAGES design 3.5).
            return UserOperationOutcome::invalidStage();
        }
        if (mb_strlen($bio) > self::BIO_MAXIMUM) {
            // The bio is one of the fields of the profile (TOWER-M2 design 5.1): it holds at most
            // 500 characters, and a bio that is longer is refused with `invalid_request`.
            return UserOperationOutcome::invalidRequest(
                'invalid_request',
                'The bio holds at most 500 characters.',
            );
        }
        if ($displayName !== null && trim($displayName) === '') {
            $displayName = null;
        }
        if ($displayName === null) {
            $displayName = $userName;
        }

        if ($this->accounts->find($userName) !== null) {
            return UserOperationOutcome::userNameTaken();
        }

        $userId = 'user:' . $userName;
        $this->accounts->save(new LocalAccount(
            $userId,
            $userName,
            LocalAccount::hashPassword($password),
            $displayName,
            $role,
            $domainIds,
            $stage === null ? null : $stage,
            $bio,
            null,
            'ja',
            gmdate('Y-m-d\TH:i:s\Z', time()),
        ));

        return UserOperationOutcome::ok($this->summaryOf($userName));
    }

    /**
     * The list of the users of the tower (design 3.3.2).
     *
     * Only an administrator reads the list. The answer holds no hash of a password and no
     * session (design 3.3.2 and 8.4).
     *
     * @param UserOperator $operator The caller.
     */
    public function list(UserOperator $operator): UserOperationOutcome
    {
        if (!$operator->mayAdministerUsers()) {
            return UserOperationOutcome::permissionDenied(
                'Only an administrator may read the list of the users.',
            );
        }
        $summaries = [];
        foreach ($this->accounts->all() as $account) {
            $summaries[] = $this->summaryOf($account->userName);
        }
        return UserOperationOutcome::listOf($summaries);
    }

    /**
     * The detail of one user (design 3.3.3).
     *
     * An administrator reads any user, and a user reads itself. A user that asks about somebody
     * else is refused with a 403 before the tower looks the user up, so that the existence of
     * another user is never leaked (design 3.3.3 and 3.6).
     *
     * @param UserOperator $operator The caller.
     * @param string $userName The name of the user.
     */
    public function detail(UserOperator $operator, string $userName): UserOperationOutcome
    {
        if (!$operator->mayAdministerUsers() && !$this->isSelf($operator, $userName)) {
            return UserOperationOutcome::permissionDenied(
                'Only an administrator may read the detail of another user.',
            );
        }
        if ($this->accounts->find($userName) === null) {
            return UserOperationOutcome::notFound();
        }
        return UserOperationOutcome::ok($this->summaryOf($userName));
    }

    /**
     * Changes a user (design 3.3.4).
     *
     * An administrator changes any user, and a user changes itself. A user that changes itself
     * may change its own display name and its own password only: the role and the domains are
     * the business of the administrator (design 3.3.4).
     *
     * The role may be taken away from an administrator, but the last administrator keeps its
     * role: the request is refused with a 409 `last_administrator` (design 3.3.4).
     *
     * @param UserOperator $operator The caller.
     * @param string $userName The name of the user.
     * @param array<string, mixed> $request The body of the request.
     */
    public function update(UserOperator $operator, string $userName, array $request): UserOperationOutcome
    {
        $administrator = $operator->mayAdministerUsers();
        $self = $this->isSelf($operator, $userName);
        if (!$administrator && !$self) {
            // The refusal comes before the user is looked up, so that the existence of another
            // user is never leaked (design 3.3.3 and 3.6).
            return UserOperationOutcome::permissionDenied(
                'Only an administrator may change another user.',
            );
        }

        $account = $this->accounts->find($userName);
        if ($account === null) {
            return UserOperationOutcome::notFound();
        }

        $displayName = self::text($request, 'display_name');
        $password = self::text($request, 'password');
        $role = self::text($request, 'role');
        $domainIds = self::textList($request, 'domain_ids');
        // The stage is a partial change: a request that does not name it at all leaves the stage
        // of the account alone, and a request that names it as null puts it back to the stage 1
        // (TOWER-11-DISCLOSURE-STAGES design 3.5).
        $stageNamed = array_key_exists('stage', $request);
        $stage = $stageNamed ? self::stageOf($request) : null;
        // The bio is a partial change: a request that does not name it leaves the bio of the
        // account alone (TOWER-M2 design 5.1 and 5.7).
        $bio = self::text($request, 'bio');

        if (!$administrator) {
            // A user that changes itself touches its own display name and its own password only
            // (design 3.3.4).
            if ($role !== null || $domainIds !== null) {
                return UserOperationOutcome::permissionDenied(
                    'Only an administrator may change the role or the domains of a user.',
                );
            }
            if ($stageNamed) {
                // The stage of an account is the business of the administrator: the stage says
                // how much the account may see, and a user may not raise its own stage
                // (TOWER-11-DISCLOSURE-STAGES design 3.5).
                return UserOperationOutcome::permissionDenied(
                    'Only an administrator may change the stage of a user.',
                );
            }
        }

        if ($password !== null && !self::isValidPassword($password)) {
            return UserOperationOutcome::invalidRequest(
                'invalid_request',
                'The password holds 8 to 128 characters.',
            );
        }
        if ($role !== null) {
            if (!FrontUser::isKnownRole($role)) {
                return UserOperationOutcome::invalidRole();
            }
            if ($role !== $account->role
                && $account->role === FrontUser::ROLE_BOSS
                && $this->administratorCount() <= 1) {
                // The last administrator keeps its role (design 3.3.4).
                return UserOperationOutcome::lastAdministrator();
            }
        }
        if ($stage === false) {
            // The stage is one the tower does not know (TOWER-11-DISCLOSURE-STAGES design 3.5).
            return UserOperationOutcome::invalidStage();
        }
        if ($bio !== null && mb_strlen($bio) > self::BIO_MAXIMUM) {
            // The bio is one of the fields of the profile (TOWER-M2 design 5.1): it holds at most
            // 500 characters, and a bio that is longer is refused with `invalid_request`.
            return UserOperationOutcome::invalidRequest(
                'invalid_request',
                'The bio holds at most 500 characters.',
            );
        }

        $newDisplayName = $displayName !== null && trim($displayName) !== ''
            ? $displayName
            : $account->displayName;
        $newPasswordHash = $password !== null
            ? LocalAccount::hashPassword($password)
            : $account->passwordHash;
        $newRole = $role ?? $account->role;
        $newDomainIds = $domainIds ?? $account->domainIds;
        // The stage is a partial change: a stage the request does not name is the stage the
        // account keeps, and a stage of null is the stage 1 (TOWER-11-DISCLOSURE-STAGES design
        // 3.5).
        $newStage = $stageNamed ? $stage : $account->stage;
        // The bio is a partial change: a bio the request does not name is the bio the account
        // keeps (TOWER-M2 design 5.1 and 5.7).
        $newBio = $bio ?? $account->bio;

        $this->accounts->save(new LocalAccount(
            $account->userId,
            $account->userName,
            $newPasswordHash,
            $newDisplayName,
            $newRole,
            $newDomainIds,
            $newStage,
            $newBio,
            $account->iconId,
            $account->locale,
            $account->createdAt,
        ));

        return UserOperationOutcome::ok($this->summaryOf($userName));
    }

    /**
     * Deletes a user (design 3.3.5).
     *
     * Only an administrator deletes a user. A user never deletes itself, and the last
     * administrator is never deleted: the request is refused with a 409 `last_administrator`
     * (design 3.3.5).
     *
     * The deletion takes the sessions of the user away with it, and there is no way back: a
     * user that is registered again is a different user (design 3.3.5 and 8.7).
     *
     * @param UserOperator $operator The caller.
     * @param string $userName The name of the user.
     */
    public function delete(UserOperator $operator, string $userName): UserOperationOutcome
    {
        if (!$operator->mayAdministerUsers()) {
            return UserOperationOutcome::permissionDenied(
                'Only an administrator may delete a user.',
            );
        }

        $account = $this->accounts->find($userName);
        if ($account === null) {
            return UserOperationOutcome::notFound();
        }

        if ($this->isSelf($operator, $userName)) {
            return UserOperationOutcome::selfDeleteForbidden();
        }
        if ($account->role === FrontUser::ROLE_BOSS && $this->administratorCount() <= 1) {
            // The last administrator is never deleted (design 3.3.5).
            return UserOperationOutcome::lastAdministrator();
        }

        $this->accounts->delete($account->userId);

        return UserOperationOutcome::deleted($account->userId);
    }

    /**
     * Whether the caller is the user of that name.
     *
     * The identity of the user is compared, and not its name: the identity is `user:{name}`, and
     * it is the one the session carries (design 3.3.3).
     *
     * @param UserOperator $operator The caller.
     * @param string $userName The name of the user.
     */
    private function isSelf(UserOperator $operator, string $userName): bool
    {
        if ($operator->user === null) {
            return false;
        }
        return $operator->user->userId === 'user:' . $userName;
    }

    /**
     * The number of the administrators the tower holds.
     */
    private function administratorCount(): int
    {
        $count = 0;
        foreach ($this->accounts->all() as $account) {
            if ($account->role === FrontUser::ROLE_BOSS) {
                $count++;
            }
        }
        return $count;
    }

    /**
     * The summary of a user of the tower.
     *
     * The summary carries no hash of a password and no session (design 3.3.2).
     *
     * The number of the actors of the user is the real count of the actors the registry ledger
     * holds for the user (TOWER-M2-4D, design 3.3.2 and 5.5).
     *
     * @param string $userName The name of the user.
     */
    private function summaryOf(string $userName): UserSummary
    {
        $account = $this->accounts->find($userName);
        if ($account === null) {
            throw new \RuntimeException('The tower holds no user of the name ' . $userName . '.');
        }
        return new UserSummary(
            $account->userId,
            $account->userName,
            $account->displayName,
            $account->role,
            $account->domainIds,
            $this->actorCountOf($account->userId),
            $account->stage,
            $account->bio,
        );
    }

    /**
     * The number of the actors the registry ledger holds for a user.
     *
     * The count is the number of the distinct identities of the actors of the namespace of the
     * user across every repository of the registry: one identity in two ledgers is one actor.
     * The count is zero when the actors are not wired or the user has no namespace.
     *
     * @param string $userId The identity of the user.
     */
    private function actorCountOf(string $userId): int
    {
        if ($this->actors === null || $this->repositories === null) {
            return 0;
        }

        $namespace = ActorNamespace::ofUser($userId);
        if ($namespace === '') {
            return 0;
        }

        $identities = [];
        foreach ($this->repositories->all() as $descriptor) {
            foreach ($this->actors->profilesOf($this->repositories->open($descriptor->name), $namespace) as $profile) {
                $identities[$profile->identity()] = true;
            }
        }
        return count($identities);
    }

    /**
     * Reads the stage of the request body (TOWER-11-DISCLOSURE-STAGES design 3.5).
     *
     * The member is optional: a request that does not name it leaves the stage of the account
     * alone. A stage of null is the stage 1: it is a change and not an absence. A stage the tower
     * does not know is false, and the caller refuses the request with the reason code
     * `invalid_stage`.
     *
     * @param array<string, mixed> $body The decoded request body.
     *
     * @return string|null|false The stage, null when the request names the stage 1 (or names it
     *                            as null), and false when the request names a stage the tower does
     *                            not know.
     */
    private static function stageOf(array $body): string|null|false
    {
        if (!array_key_exists('stage', $body)) {
            return null;
        }
        $value = $body['stage'];
        if ($value === null) {
            // A stage of null is the stage 1: the account without a stage.
            return null;
        }
        if (!is_string($value)) {
            return false;
        }
        $value = trim($value);
        if ($value === '') {
            return null;
        }
        if (!FrontUser::isKnownStage($value)) {
            return false;
        }
        return $value;
    }

    /**
     * Whether a user name holds the grammar of a user name.
     *
     * The grammar is the one the design fixes (design 3.2.1 and 3.3.1): lowercase letters,
     * digits, hyphens and underscores, 3 to 32 characters, and the plain id without the `user:`
     * prefix.
     *
     * @param string $userName The user name.
     */
    public static function isValidUserName(string $userName): bool
    {
        $length = strlen($userName);
        if ($length < self::USER_NAME_MINIMUM || $length > self::USER_NAME_MAXIMUM) {
            return false;
        }
        return preg_match('/^[a-z0-9][a-z0-9_-]*$/', $userName) === 1;
    }

    /**
     * Whether a password holds the length the design fixes.
     *
     * @param string $password The password.
     */
    public static function isValidPassword(string $password): bool
    {
        $length = strlen($password);
        return $length >= self::PASSWORD_MINIMUM && $length <= self::PASSWORD_MAXIMUM;
    }

    /**
     * Reads a text member of the request body.
     *
     * A member that is present but is not a text is read as absent: the caller decides what an
     * absent member means.
     *
     * @param array<string, mixed> $body The decoded request body.
     * @param string $name The name of the member.
     */
    private static function text(array $body, string $name): ?string
    {
        $value = $body[$name] ?? null;
        return is_string($value) ? $value : null;
    }

    /**
     * Reads a list of texts out of the request body.
     *
     * A member that is not there is null, so that the caller can tell an absent list from an
     * empty one. A member that is present but is not a list of texts is read as an empty list:
     * the domains of a user are a narrowing, and an unclear list is no narrowing.
     *
     * @param array<string, mixed> $body The decoded request body.
     * @param string $name The name of the member.
     *
     * @return array<int, string>|null
     */
    private static function textList(array $body, string $name): ?array
    {
        if (!array_key_exists($name, $body)) {
            return null;
        }
        $value = $body[$name];
        if (!is_array($value)) {
            return [];
        }
        $values = [];
        foreach ($value as $item) {
            if (is_string($item)) {
                $values[] = $item;
            }
        }
        return $values;
    }
}
