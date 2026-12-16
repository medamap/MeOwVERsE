<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Bootstrap;

use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapConfig;
use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapRegistration;
use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapState;
use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapStatus;
use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;
use MeOwVERsE\TowerPhp\Domain\Time\IClock;
use MeOwVERsE\TowerPhp\Infrastructure\Bootstrap\BootstrapStateStore;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccount;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccountStore;

/**
 * The service of the bootstrap of a tower (TOWER-M2 design 2.2 and 3.2).
 *
 * The service holds the rules of the initialization:
 *
 * - the bootstrap credential works only while the tower holds no administrator (design 2.2),
 * - the credential dies the moment the first administrator is registered, and it never comes
 *   back, not even when the administrator is deleted (design 2.2 and 2.5),
 * - the credential is stored nowhere: it lives in the configuration file and nowhere else
 *   (design 8.2),
 * - the credential opens one door only: the registration of the first administrator
 *   (design 2.2 and 3.5).
 *
 * The service holds no rule of the HTTP: it answers in values, and the controller turns them
 * into responses.
 */
final class BootstrapService
{
    /** The reason code of a user name that is taken already. */
    public const REASON_USER_NAME_TAKEN = BootstrapRegistration::REASON_USER_NAME_TAKEN;

    /** The least number of characters a password of an administrator holds. */
    public const PASSWORD_MINIMUM = 8;

    /** The most number of characters a password of an administrator holds. */
    public const PASSWORD_MAXIMUM = 128;

    /** The least number of characters a user name of an administrator holds. */
    public const USER_NAME_MINIMUM = 3;

    /** The most number of characters a user name of an administrator holds. */
    public const USER_NAME_MAXIMUM = 32;

    public function __construct(
        private readonly BootstrapStateStore $state,
        private readonly LocalAccountStore $accounts,
        private readonly IClock $clock,
    ) {
    }

    /**
     * The status of the bootstrap of the tower.
     *
     * The status holds two facts and nothing else (design 3.2.2).
     *
     * `bootstrap_available` says whether the bootstrap credential may be used. That is the case
     * when the configuration file exists, it is enabled and the tower holds no administrator
     * (design 3.2.2 and 2.2). The credential is dead for good once an administrator was
     * registered, so the answer is false from then on (design 2.5).
     *
     * `administrator_registered` says whether an administrator was registered already. It is the
     * memory of the tower, and it stays true even when that administrator was deleted
     * (design 2.5).
     */
    public function status(BootstrapConfig $config): BootstrapStatus
    {
        $registered = $this->administratorRegistered();
        $available = $config->holdsCredential() && !$registered && !$this->administratorExists();
        return new BootstrapStatus($available, $registered);
    }

    /**
     * Whether an administrator was registered already.
     *
     * The state of the tower decides it, and not the configuration file: an operator who writes
     * `bootstrap_enabled = true` back into the file after the first registration does not bring
     * the credential back (design 2.2 and 8.2).
     */
    public function administratorRegistered(): bool
    {
        return $this->state->state()->administratorRegistered();
    }

    /**
     * Whether an administrator is in the tower right now.
     *
     * The tower holds the administrators in its accounts, and the administrator is the account
     * whose role is `boss` (design 2.2). This is the state the answer of a 409 speaks about: the
     * administrator is there, so the registration of another one is refused.
     */
    public function administratorExists(): bool
    {
        foreach ($this->accounts->all() as $account) {
            if ($account->role === FrontUser::ROLE_BOSS) {
                return true;
            }
        }
        return false;
    }

    /**
     * The state of the bootstrap of the tower.
     */
    public function state(): BootstrapState
    {
        return $this->state->state();
    }

    /**
     * Registers the first administrator of the tower.
     *
     * The order of the decisions is the rule of the design (design 3.2.1 and 8.2):
     *
     * 1. the administrator is looked for FIRST, and the answer is a 409 without any reading of
     *    the credential. A request that found an administrator learns nothing about the
     *    credential, so the fact that a credential was right never leaks.
     * 2. the credential is compared in constant time. A missing user name still runs a
     *    comparison, so that a probe cannot tell the two apart by its timing.
     * 3. the shape of the request is checked, and the user name must not be taken.
     * 4. the account is written, the session is opened and the state of the tower records the
     *    registration.
     *
     * @param BootstrapConfig $config The configuration of the bootstrap.
     * @param array<string, mixed> $request The body of the request.
     */
    public function register(BootstrapConfig $config, array $request): BootstrapRegistration
    {
        // The administrator is decided before the credential is read.
        if ($this->administratorExists()) {
            return BootstrapRegistration::administratorExists();
        }

        // The credential of the request is compared in constant time. A comparison runs even
        // when the request carries no user name, so that the timing of the answer does not tell
        // whether the user name was right.
        if (!$this->credentialMatches($config, $request)) {
            return BootstrapRegistration::unavailable();
        }

        $userName = self::text($request, 'user_name');
        $password = self::text($request, 'password');
        $displayName = self::text($request, 'display_name');
        $domainIds = self::textList($request, 'domain_ids');

        if ($userName === null || !self::isValidUserName($userName)) {
            return BootstrapRegistration::invalidRequest(
                'invalid_request',
                'The user name holds 3 to 32 characters of lowercase letters, digits, hyphens and underscores.',
            );
        }
        if ($password === null || !self::isValidPassword($password)) {
            return BootstrapRegistration::invalidRequest(
                'invalid_request',
                'The password holds 8 to 128 characters.',
            );
        }
        if ($displayName !== null && trim($displayName) === '') {
            $displayName = null;
        }
        if ($displayName === null) {
            $displayName = $userName;
        }

        if ($this->accounts->find($userName) !== null) {
            return BootstrapRegistration::invalidRequest(
                self::REASON_USER_NAME_TAKEN,
                'The user name is taken already.',
            );
        }

        $userId = 'user:' . $userName;
        $account = new LocalAccount(
            $userId,
            $userName,
            LocalAccount::hashPassword($password),
            $displayName,
            FrontUser::ROLE_BOSS,
            $domainIds,
        );
        $this->accounts->save($account);
        $sessionToken = $this->accounts->openSession($userId);

        // The tower remembers that an administrator was registered. The row is never deleted,
        // so the credential never comes back (design 2.5).
        $this->state->recordRegistration($this->now());

        return BootstrapRegistration::registered(
            $userId,
            $userName,
            $displayName,
            $sessionToken,
            $domainIds,
        );
    }

    /**
     * Whether the credential of the request is the bootstrap credential.
     *
     * The comparison is in constant time, and it runs even when the request carries no user
     * name: a missing user name and a wrong password take the same time (design 2.2).
     *
     * The credential is dead when the configuration file is missing or turned off, and it is
     * dead for good once an administrator was registered: the state of the tower remembers that
     * an administrator was there, even after that administrator was deleted (design 2.2 and
     * 2.5). There is no path that brings it back.
     *
     * @param BootstrapConfig $config The configuration of the bootstrap.
     * @param array<string, mixed> $request The body of the request.
     */
    private function credentialMatches(BootstrapConfig $config, array $request): bool
    {
        if (!$config->holdsCredential()) {
            // A tower without a usable configuration file holds no credential at all. The
            // default of the file is NOT a credential that works without the file (design 2.1).
            return false;
        }
        if ($this->administratorRegistered()) {
            // The credential died with the registration of the first administrator. It does not
            // come back, not even when the file is written again (design 2.2 and 2.5).
            return false;
        }

        $user = self::text($request, 'bootstrap_user');
        $password = self::text($request, 'bootstrap_password');

        $userMatches = hash_equals($config->user, $user ?? '');
        $passwordMatches = hash_equals($config->password, $password ?? '');
        return $userMatches && $passwordMatches;
    }

    /**
     * Whether a user name holds the grammar of a user name.
     *
     * The grammar is the one the design fixes (design 3.2.1): lowercase letters, digits, hyphens
     * and underscores, 3 to 32 characters, and the plain id without the `user:` prefix.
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
     * The instant of the tower, in the shape the state table holds.
     */
    private function now(): string
    {
        return $this->clock->now()->format('Y-m-d\TH:i:s\Z');
    }

    /**
     * Reads a text member of the request body.
     *
     * A member that is present but is not a text is read as absent: the caller decides what an
     * absent member means.
     *
     * @param array<string, mixed> $body The body of the request.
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
     * A member that is present but is not a list of texts is read as an empty list: the domains
     * of an administrator are a narrowing, and an unclear list is no narrowing.
     *
     * @param array<string, mixed> $body The body of the request.
     * @param string $name The name of the member.
     *
     * @return array<int, string>
     */
    private static function textList(array $body, string $name): array
    {
        $value = $body[$name] ?? null;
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
