<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Bootstrap\Seed;

use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccount;

/**
 * The plan of the front accounts of the tower.
 *
 * The plan names the human accounts of the front and the token of the session that the
 * conformance harness uses. The token of the session is fixed by the plan, so that the harness
 * can drive the front without a sign in of its own. The tower still keeps only the hash of the
 * token, exactly as it does for the token of a node.
 *
 * The account is the first provider of the front authentication. When a company deploys the
 * tower, an OIDC, SAML or LDAP provider takes its place, and the plan is not used at all
 * (spec 5.5).
 */
final class FrontSeedPlan
{
    /**
     * The account of the boss. It is the only account that may set the visibility in the plan.
     */
    public const BOSS_USER_NAME = 'boss';

    /** The password of the seeded account. The account of the conformance run only. */
    public const BOSS_PASSWORD = 'tower-boss';

    /**
     * The token of the session of the seeded boss. The conformance harness uses it as the front
     * credential of the authenticated cases.
     */
    public const BOSS_SESSION_TOKEN = 'front-session-boss';

    /**
     * The account of a viewer. It may read the front, but it may not set the visibility.
     */
    public const VIEWER_USER_NAME = 'viewer';

    /** The password of the seeded viewer. */
    public const VIEWER_PASSWORD = 'tower-viewer';

    /**
     * The identity of the boss inside the tower.
     */
    public const BOSS_USER_ID = 'user:boss';

    /**
     * The identity of the viewer inside the tower.
     */
    public const VIEWER_USER_ID = 'user:viewer';

    /**
     * The accounts of the stages (TOWER-11-DISCLOSURE-STAGES).
     *
     * The conformance harness drives the front of the stages with one session token per stage.
     * The account of the stage 1 has no stage at all: an account without a stage is the stage 1.
     *
     * @var array<string, array{user_name: string, user_id: string, password: string, display_name: string, stage: string|null, token: string}>
     */
    public const STAGE_ACCOUNTS = [
        'one' => [
            'user_name' => 'stage-one',
            'user_id' => 'user:stage-one',
            'password' => 'tower-stage-one',
            'display_name' => 'Stage One',
            'stage' => null,
            'token' => 'front-session-stage-one',
        ],
        'two' => [
            'user_name' => 'stage-two',
            'user_id' => 'user:stage-two',
            'password' => 'tower-stage-two',
            'display_name' => 'Stage Two',
            'stage' => FrontUser::STAGE_TWO,
            'token' => 'front-session-stage-two',
        ],
        'three' => [
            'user_name' => 'stage-three',
            'user_id' => 'user:stage-three',
            'password' => 'tower-stage-three',
            'display_name' => 'Stage Three',
            'stage' => FrontUser::STAGE_THREE,
            'token' => 'front-session-stage-three',
        ],
    ];

    /**
     * Applies the plan to the tower.
     *
     * The seeding is idempotent: it may be run against a database that is already seeded.
     */
    public static function apply(\MeOwVERsE\TowerPhp\Bootstrap\TowerBootstrap $bootstrap): void
    {
        $store = $bootstrap->accountStore();

        $store->save(new LocalAccount(
            self::BOSS_USER_ID,
            self::BOSS_USER_NAME,
            self::fixedHash(self::BOSS_PASSWORD),
            'Boss',
            FrontUser::ROLE_BOSS,
            [],
            null,
            '',
            null,
            'ja',
            null,
        ));
        $store->save(new LocalAccount(
            self::VIEWER_USER_ID,
            self::VIEWER_USER_NAME,
            self::fixedHash(self::VIEWER_PASSWORD),
            'Viewer',
            FrontUser::ROLE_VIEWER,
            [],
            null,
            '',
            null,
            'ja',
            null,
        ));

        // The accounts of the stages. The account of the stage 1 carries no stage: an account
        // without a stage is the stage 1 (TOWER-11-DISCLOSURE-STAGES design 3.1).
        foreach (self::STAGE_ACCOUNTS as $account) {
            $store->save(new LocalAccount(
                $account['user_id'],
                $account['user_name'],
                self::fixedHash($account['password']),
                $account['display_name'],
                FrontUser::ROLE_VIEWER,
                [],
                $account['stage'],
            ));
        }

        // The session of the conformance run. The tower keeps only the hash of the token, so the
        // session is opened with the fixed value and the store keeps its hash.
        $store->openSessionWithToken(self::BOSS_USER_ID, self::BOSS_SESSION_TOKEN);
        foreach (self::STAGE_ACCOUNTS as $account) {
            $store->openSessionWithToken($account['user_id'], $account['token']);
        }
    }

    /**
     * The hash of a password, in the form the accounts store.
     *
     * The salt of the seeded accounts is fixed, so that the seeding of the tower is idempotent:
     * running it twice does not change the hash of the password and the account keeps working.
     *
     * @param string $password The password.
     */
    private static function fixedHash(string $password): string
    {
        $salt = 'towerseed00000000';
        return $salt . ':' . hash('sha256', $salt . $password . $salt);
    }
}
