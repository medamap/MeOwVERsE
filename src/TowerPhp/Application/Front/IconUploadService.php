<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

use MeOwVERsE\TowerPhp\Domain\Front\FrontIcon;
use MeOwVERsE\TowerPhp\Domain\Front\UserOperator;
use MeOwVERsE\TowerPhp\Infrastructure\Front\IconStore;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccount;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccountStore;

/**
 * The service of the upload of the icons of the front (TOWER-M2 design 5.4 and 5.7).
 *
 * The service is the one entrance of the upload. The API plane
 * (`POST /{repository}.mewmew/api/v1/users/{user_name}/icon`) and the front plane
 * (`POST /{repository}.mewmew/me/icon`) call this one method, and the actor plane of the design
 * 5.7 calls it as well.
 *
 * The service holds the rules of the icon:
 *
 * - only a PNG or a JPEG is accepted, and the bytes are looked at and not the name of the file
 *   the sender sent (design 5.4),
 * - the bytes are at most 512 KiB, and the image is at most 512 by 512 pixels (design 5.4),
 * - the identification of the icon is the first 16 hex digits of the SHA-256 of the bytes, and
 *   the file of the icon lives under `data/icons/{icon_id}.{ext}` (design 5.4),
 * - the database holds the identification and no path (design 5.4),
 * - a caller uploads the icon of itself, and an administrator uploads the icon of anybody
 *   (design 5.7 and 3.3.4).
 *
 * The service holds no rule of the HTTP: it answers in outcomes, and the controllers turn them
 * into responses.
 */
final class IconUploadService
{
    /** The reason code of a file the tower refuses as an icon (design 5.4). */
    public const REASON_INVALID_ICON = 'invalid_icon';

    /** The name of the field of the multipart request that carries the icon (design 5.7). */
    public const FIELD_NAME = 'icon';

    public function __construct(
        private readonly LocalAccountStore $accounts,
        private readonly IconStore $icons,
    ) {
    }

    /**
     * Uploads the icon of a user.
     *
     * The order of the decisions is the rule of the design:
     *
     * 1. the caller is asked whether it may change the icon of that user at all. A caller that
     *    is neither the user itself nor an administrator is refused with a 403
     *    `permission_denied`, and the refusal comes before the account is looked up, so that the
     *    existence of another account is never revealed.
     * 2. the bytes are looked at. A file that is not an image the tower accepts is refused with a
     *    400 `invalid_icon` (design 5.4).
     * 3. the file is written and the identification of it is put into the row of the account.
     *
     * @param UserOperator $operator The caller.
     * @param string $userName The name of the user whose icon is uploaded.
     * @param string $bytes The bytes of the candidate.
     *
     * @return IconUploadOutcome The outcome of the upload.
     */
    public function upload(UserOperator $operator, string $userName, string $bytes): IconUploadOutcome
    {
        $administrator = $operator->mayAdministerUsers();
        $self = $this->isSelf($operator, $userName);
        if (!$administrator && !$self) {
            return IconUploadOutcome::permissionDenied(
                'Only an administrator may change the icon of another user.',
            );
        }

        $account = $this->accounts->find($userName);
        if ($account === null) {
            return IconUploadOutcome::notFound('The tower holds no user of the name ' . $userName . '.');
        }

        $icon = FrontIcon::of($bytes);
        if ($icon === null) {
            return IconUploadOutcome::invalidIcon(
                'The icon is a PNG or a JPEG of at most 512 KiB and at most 512 by 512 pixels.',
            );
        }

        $iconId = $this->icons->write($icon);

        $this->accounts->save(new LocalAccount(
            $account->userId,
            $account->userName,
            $account->passwordHash,
            $account->displayName,
            $account->role,
            $account->domainIds,
            $account->stage,
            $account->bio,
            $iconId,
            $account->locale,
            $account->createdAt,
        ));

        return IconUploadOutcome::ok($iconId);
    }

    /**
     * Uploads the icon of an actor (TOWER-M2 design 5.5 and 5.7).
     *
     * The bytes of the icon of an actor live in the same place as the bytes of the icon of a
     * user (design 5.8), and the identification of them is derived the same way: it is the first
     * 16 hex digits of the SHA-256 of the bytes (design 5.4).
     *
     * The service answers with the identification of the icon and with nothing else. The entry of
     * the actor profile in the ledger is the work of the piece that carries the actor profiles
     * (design 5.5): the icon travels out of the tower with its identification, and the entry of
     * the ledger carries the identification and not the bytes.
     *
     * @param string $bytes The bytes of the candidate.
     *
     * @return IconUploadOutcome The outcome of the upload.
     */
    public function uploadActor(string $bytes): IconUploadOutcome
    {
        $icon = FrontIcon::of($bytes);
        if ($icon === null) {
            return IconUploadOutcome::invalidIcon(
                'The icon is a PNG or a JPEG of at most 512 KiB and at most 512 by 512 pixels.',
            );
        }

        return IconUploadOutcome::ok($this->icons->write($icon));
    }

    /**
     * Whether the caller is the user of that name.
     *
     * The identity of the user is compared, and not its name: the identity is `user:{name}`,
     * and it is the one the session carries.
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
}
