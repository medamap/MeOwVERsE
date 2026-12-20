<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;

/**
 * The profile of an actor (TOWER-M2 design 5.3 and 5.5).
 *
 * The profile is the shape the API of the actors answers with. It holds the identity of the
 * actor inside the namespace of its owner, the name the front shows, the self introduction, the
 * identification of the icon, the kind of the actor and the identity of the owner.
 *
 * The canonical home of the profile is the ledger: the entries of the kind `actor-profile` carry
 * it, and the ledger is the canonical home because the profile travels with the repository
 * (design 5.5). The profile of this class is the **merged** view of those entries: every field
 * is taken from the newest entry that carries it, the rule of `LedgerIdentity` applied to the
 * actor profile (design 5.5).
 *
 * The class holds no rule of the HTTP: it is the value, and the service decides what may be done
 * with it.
 */
final class ActorProfile
{
    /**
     * @param string $namespace The namespace of the owner (TOWER-M2 design 4.2).
     * @param string $actorId The identifier of the actor inside the namespace.
     * @param string $displayName The name the front shows for the actor.
     * @param string $bio The self introduction of the actor. It holds at most 500 characters, and
     *                    the empty string is an actor without a bio.
     * @param string|null $iconId The identification of the icon of the actor (design 5.4). It is
     *                            null when the actor has no icon.
     * @param string $kind The kind of the actor (design 5.3). It is a free text, and the empty
     *                     string is an actor without a kind.
     * @param string $ownerUserId The identity of the owner of the actor (design 5.3).
     * @param string|null $createdAt The moment the profile was made at.
     * @param string|null $updatedAt The moment the profile was changed at.
     */
    public function __construct(
        public readonly string $namespace,
        public readonly string $actorId,
        public readonly string $displayName,
        public readonly string $bio = '',
        public readonly ?string $iconId = null,
        public readonly string $kind = '',
        public readonly string $ownerUserId = '',
        public readonly ?string $createdAt = null,
        public readonly ?string $updatedAt = null,
    ) {
    }

    /**
     * The complete identity of the actor (TOWER-M2 design 4.1).
     *
     * The identity is `actor:{namespace}:{actor_id}`. It is the identity the machine plane
     * carries and it is the identity the JSON projection carries: the display form and the
     * identity are never mixed (design 4.3).
     */
    public function identity(): string
    {
        return ActorNamespace::identityOf($this->namespace, $this->actorId);
    }

    /**
     * The wire form of the profile.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        return [
            'namespace' => $this->namespace,
            'actor_id' => $this->actorId,
            'display_name' => $this->displayName,
            'bio' => $this->bio,
            'icon_id' => $this->iconId,
            'kind' => $this->kind,
            'owner_user_id' => $this->ownerUserId,
        ];
    }

    /**
     * The payload of the ledger entry that carries the profile (TOWER-M2 design 5.5).
     *
     * The payload carries the seven members of the design 5.5: the namespace, the actor id, the
     * display name, the bio, the identification of the icon, the kind and the identity of the
     * owner. The bytes of the icon are not in the payload: the icon is an image and the ledger
     * is a text (design 5.5).
     *
     * @return array<string, mixed>
     */
    public function toPayload(): array
    {
        return [
            'namespace' => $this->namespace,
            'actor_id' => $this->actorId,
            'display_name' => $this->displayName,
            'bio' => $this->bio,
            'icon_id' => $this->iconId,
            'kind' => $this->kind,
            'owner_user_id' => $this->ownerUserId,
        ];
    }

    /**
     * The profile an entry of the ledger carries, or null when the entry carries none.
     *
     * The entry is an entry of the kind `actor-profile`. Its payload holds the seven members of
     * the design 5.5. An entry that names no namespace or no actor id names no actor, so it
     * carries no profile.
     *
     * @param Entry $entry The entry of the ledger.
     */
    public static function ofEntry(Entry $entry): ?self
    {
        $payload = $entry->payload;
        $namespace = self::text($payload, 'namespace');
        $actorId = self::text($payload, 'actor_id');
        if ($namespace === null || $namespace === '' || $actorId === null || $actorId === '') {
            return null;
        }

        return new self(
            $namespace,
            $actorId,
            self::text($payload, 'display_name') ?? '',
            self::text($payload, 'bio') ?? '',
            self::text($payload, 'icon_id'),
            self::text($payload, 'kind') ?? '',
            self::text($payload, 'owner_user_id') ?? '',
            $entry->createdAt,
        );
    }

    /**
     * Reads a text member out of the payload of an entry.
     *
     * @param array<string, mixed> $payload The payload of the entry.
     * @param string $name The name of the member.
     */
    private static function text(array $payload, string $name): ?string
    {
        $value = $payload[$name] ?? null;
        return is_string($value) ? $value : null;
    }
}
