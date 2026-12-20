<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The identity of a human front user (spec 5.5).
 *
 * The identity is the result of an authentication. It says who the user is and what the user may
 * do in the front. The tower never sees a password: the identity comes out of an authentication
 * provider, whichever provider it is.
 *
 * The roles are the ones the permission table of the spec 4.2 uses. Only the boss and the top
 * audit may set the visibility (spec 9.3), so the identity has to carry the role.
 */
final class FrontUser
{
    public const ROLE_BOSS = 'boss';
    public const ROLE_TOP_AUDITOR = 'top-auditor';
    public const ROLE_AUDITOR = 'auditor';
    public const ROLE_OPERATOR = 'operator';
    public const ROLE_WORKER = 'worker';
    public const ROLE_VIEWER = 'viewer';

    /**
     * The role of a delegate owner. It owns its own actors (TOWER-M2 design 3.4).
     *
     * The role is the one the design adds to the existing ones: it sits on top of the worker, so
     * a delegate owner may do everything a worker may do, and it manages its own actors.
     */
    public const ROLE_DELEGATE_OWNER = 'delegate-owner';

    /**
     * Every role the tower knows, in the order of the permission table of the design 3.5.
     *
     * The list is the whole set of the roles. The `boss` role is in the table of the permission,
     * but it is not a role a registration may create: the second administrator is made by a
     * promotion of a PATCH, not by a registration (design 3.3.1 and 3.4). The roles a
     * registration may name are the ones of REGISTERABLE_ROLES.
     */
    public const ROLES = [
        self::ROLE_BOSS,
        self::ROLE_TOP_AUDITOR,
        self::ROLE_DELEGATE_OWNER,
        self::ROLE_AUDITOR,
        self::ROLE_OPERATOR,
        self::ROLE_WORKER,
        self::ROLE_VIEWER,
    ];

    /**
     * The roles a registration of a user may name.
     *
     * The list is the roles of the permission table of the design 3.5 without the `boss`: a
     * registration never makes a second administrator (design 3.3.1 and 3.4).
     */
    public const REGISTERABLE_ROLES = [
        self::ROLE_TOP_AUDITOR,
        self::ROLE_DELEGATE_OWNER,
        self::ROLE_AUDITOR,
        self::ROLE_OPERATOR,
        self::ROLE_WORKER,
        self::ROLE_VIEWER,
    ];

    /**
     * The stages of the accounts of the front (TOWER-11-DISCLOSURE-STAGES design 3.1).
     *
     * The stage is the attribute of the account that says how much of the work the viewer may
     * see. It is a text: the values are the strings `'1'`, `'2'` and `'3'`, and an account without
     * a stage is the stage 1.
     */
    public const STAGE_ONE = '1';

    public const STAGE_TWO = '2';

    public const STAGE_THREE = '3';

    /**
     * Every stage the tower knows.
     *
     * @var array<int, string>
     */
    public const STAGES = [
        self::STAGE_ONE,
        self::STAGE_TWO,
        self::STAGE_THREE,
    ];

    /**
     * @param string $userId The identity of the user inside the tower.
     * @param string $displayName The name the front shows for the user.
     * @param string $role The role of the user.
     * @param array<int, string> $domainIds The domains the user is responsible for. An empty list
     *                                       means the whole repository.
     * @param array<string, string> $attributes The attributes the provider handed over. The tower
     *                                           does not interpret them; it keeps them so that the
     *                                           front can show them.
     * @param string|null $stage The stage of the account (TOWER-11-DISCLOSURE-STAGES). It is
     *                            `'1'`, `'2'` or `'3'`, and null is the stage 1.
     * @param string|null $iconId The identification of the icon of the account (TOWER-M2 design
     *                            5.1 and 5.4). It is null when the account has no icon, and the
     *                            front draws the initial of the viewer in that case (design 5.6).
     */
    public function __construct(
        public readonly string $userId,
        public readonly string $displayName,
        public readonly string $role,
        public readonly array $domainIds = [],
        public readonly array $attributes = [],
        public readonly ?string $stage = null,
        public readonly ?string $iconId = null,
    ) {
    }

    /**
     * Whether the user may set the visibility (spec 4.2 and 9.3).
     *
     * Only the boss and the top audit may set the visibility rules and the publication flag.
     */
    public function maySetVisibility(): bool
    {
        return $this->role === self::ROLE_BOSS || $this->role === self::ROLE_TOP_AUDITOR;
    }

    /** Whether the user may administer the tower (the registration of the nodes and the tokens). */
    public function mayAdminister(): bool
    {
        return $this->maySetVisibility();
    }

    /**
     * Whether the user is an administrator of the tower (TOWER-M2 design 3.3).
     *
     * The administrator is the boss. The registration of the users and the list of the users are
     * the doors of the administrator, and the other roles are refused with a 403
     * `permission_denied` (design 3.3.1 and 3.5).
     */
    public function isAdministrator(): bool
    {
        return $this->role === self::ROLE_BOSS;
    }

    /**
     * Whether a role is one the tower knows.
     *
     * @param string $role The name of the role.
     */
    public static function isKnownRole(string $role): bool
    {
        return in_array($role, self::ROLES, true);
    }

    /**
     * Whether a role is one a registration of a user may name.
     *
     * The `boss` role is not one of them: a registration never makes an administrator
     * (design 3.3.1 and 3.4).
     *
     * @param string $role The name of the role.
     */
    public static function isRegisterableRole(string $role): bool
    {
        return in_array($role, self::REGISTERABLE_ROLES, true);
    }

    /**
     * Whether a stage is one the tower knows.
     *
     * The stages are the three of the design 3.1: `'1'`, `'2'` and `'3'`. A stage the tower does
     * not know is a stage the tower refuses (design 3.5: the reason code `invalid_stage`).
     *
     * @param string $stage The stage.
     */
    public static function isKnownStage(string $stage): bool
    {
        return in_array($stage, self::STAGES, true);
    }

    /**
     * Whether the role of the user is outside the stages.
     *
     * The roles of the administrators are outside the stages (design 3.2): the boss and the top
     * audit see the node at its own level, whatever the stage of the account says. The stage of
     * such an account is not a cap.
     *
     * @param string $role The name of the role.
     */
    public static function isOutsideTheStages(string $role): bool
    {
        return $role === self::ROLE_BOSS || $role === self::ROLE_TOP_AUDITOR;
    }

    /**
     * The stage of the account that caps the view of the user, or null when nothing caps it.
     *
     * The role decides first: the roles of the administrators are outside the stages, and their
     * stage caps nothing. An account without a stage is the stage 1 (design 3.1).
     *
     * @param string $role The role of the user.
     * @param string|null $stage The stage of the account.
     */
    public static function stageCapOf(string $role, ?string $stage): ?string
    {
        if (self::isOutsideTheStages($role)) {
            return null;
        }
        $stage = $stage === null ? '' : trim($stage);
        if ($stage === '' || $stage === self::STAGE_ONE) {
            return self::STAGE_ONE;
        }
        if ($stage === self::STAGE_TWO || $stage === self::STAGE_THREE) {
            return $stage;
        }
        // A stage the tower does not know fails closed to the stage 1: an unknown stage shows no
        // more than the stage 1 shows.
        return self::STAGE_ONE;
    }
}
