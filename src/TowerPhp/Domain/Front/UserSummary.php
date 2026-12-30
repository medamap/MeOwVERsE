<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The summary of a user of the front (TOWER-M2 design 3.3.2).
 *
 * The summary is the shape the API of the users answers with. It holds the identity of the user,
 * the role, the domains the user is responsible for and the number of the actors the user owns.
 *
 * The summary holds no hash of a password and no session. The hash of the password is a secret
 * of the account and it never leaves the store of the accounts (design 3.3.2 and 8.1).
 */
final class UserSummary
{
    /**
     * @param string $userId The identity of the user inside the tower.
     * @param string $userName The name the user logs in with.
     * @param string $displayName The name the front shows for the user.
     * @param string $role The role of the user.
     * @param array<int, string> $domainIds The domains the user is responsible for. An empty list
     *                                       means the whole repository.
     * @param int $actorCount The number of the actors the user owns.
     * @param string|null $stage The stage of the account (TOWER-11-DISCLOSURE-STAGES). It is
     *                            `'1'`, `'2'` or `'3'`, and null is the stage 1.
     * @param string $bio The self introduction of the user (TOWER-M2 design 5.1). It holds at most
     *                    500 characters, and the empty string is the user without a bio.
     */
    public function __construct(
        public readonly string $userId,
        public readonly string $userName,
        public readonly string $displayName,
        public readonly string $role,
        public readonly array $domainIds = [],
        public readonly int $actorCount = 0,
        public readonly ?string $stage = null,
        public readonly string $bio = '',
    ) {
    }

    /**
     * The wire form of the summary.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        return [
            'user_id' => $this->userId,
            'user_name' => $this->userName,
            'display_name' => $this->displayName,
            'role' => $this->role,
            'domain_ids' => array_values($this->domainIds),
            'has_actors' => $this->actorCount,
            'stage' => $this->stage,
            'bio' => $this->bio,
        ];
    }
}
