<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;

/**
 * The viewer of a page of the front (TOWER-8-HEADER).
 *
 * The header of the front has to know whether the visitor is signed in, and who they are. The
 * controller knows that: it authenticates the credential of the request and it holds the identity
 * of the front user. The renderers do not authenticate anything, so the controller hands the
 * result of the authentication to them through this value.
 *
 * The value carries what the header draws and nothing more: the name the front shows for the
 * viewer and the name the viewer logs in with. The header holds no rule of the tower, and neither
 * does this class: it is a bag of values.
 *
 * The accounts of the front carry no image yet (the user profiles are a later ticket), so the
 * avatar of the header carries the initial of the viewer. The markup of the avatar is built so
 * that an image may replace the letter without the header being restructured.
 */
final class FrontViewer
{
    /**
     * @param string $displayName The name the front shows for the viewer.
     * @param string $userName The name the viewer signs in with.
     */
    public function __construct(
        public readonly string $displayName,
        public readonly string $userName,
    ) {
    }

    /**
     * The viewer out of the identity of an authenticated front user.
     *
     * The name the front shows is the display name of the account. The name the viewer signs in
     * with is the last part of the identity of the account, because the identity of the tower is
     * not a name a human reads.
     *
     * @param FrontUser $user The identity of the front user.
     */
    public static function of(FrontUser $user): self
    {
        return new self($user->displayName, self::userNameOf($user));
    }

    /**
     * The name the viewer signs in with.
     *
     * The identity of a front user is namespaced (`user:boss`), and the name a human signs in
     * with is the part behind the colon. An identity without a namespace is its own name.
     *
     * @param FrontUser $user The identity of the front user.
     */
    private static function userNameOf(FrontUser $user): string
    {
        $position = strrpos($user->userId, ':');
        if ($position === false) {
            return $user->userId;
        }
        return substr($user->userId, $position + 1);
    }

    /**
     * The initial the avatar of the viewer carries.
     *
     * The initial is the first character of the display name of the viewer, and the first
     * character of the name they sign in with when the display name is empty. The letter is taken
     * as it is written, so that a Japanese name keeps its own first character.
     */
    public function initial(): string
    {
        $source = $this->displayName !== '' ? $this->displayName : $this->userName;
        if ($source === '') {
            return '';
        }
        $character = mb_substr($source, 0, 1, 'UTF-8');
        return $character === false ? '' : $character;
    }
}
