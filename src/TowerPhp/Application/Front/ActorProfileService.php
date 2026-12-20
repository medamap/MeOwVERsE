<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

use MeOwVERsE\TowerPhp\Domain\Auth\AuthenticatedCaller;
use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;
use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Front\ActorNamespace;
use MeOwVERsE\TowerPhp\Domain\Front\ActorProfile;
use MeOwVERsE\TowerPhp\Domain\Front\ActorProfileOutcome;
use MeOwVERsE\TowerPhp\Domain\Front\UserOperator;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Application\Push\PushResult;
use MeOwVERsE\TowerPhp\Application\Push\PushService;

/**
 * The service of the actor profiles (TOWER-M2 design 5.3, 5.5 and 5.7).
 *
 * The service is the one entrance of the actor profiles. The registration
 * (`POST /{repository}.mewmew/api/v1/actors`), the change
 * (`PATCH /{repository}.mewmew/api/v1/actors/{namespace}/{actor_id}`) and the list of the actors
 * of an owner go through this service, and so does the screen of piece D.
 *
 * The service holds the rules of the actor profile:
 *
 * - the namespace of an actor is derived from its owner and never from the request (design 4.2
 *   and 5.7). A registration outside the namespace of the caller is refused with a 403
 *   `permission_denied`,
 * - the actor id holds lowercase letters, digits, hyphens and underscores, and it is 1 to 32
 *   characters long (design 4.1),
 * - the registration goes through the Push of the tower, and the answer of the API is the answer of
 *   that Push (design 5.7). The profile is therefore an entry of the ledger of the kind
 *   `actor-profile`, and it is the canonical home of the profile (design 5.5),
 * - the profile is append only: a change is a new entry and the old one stays in the ledger
 *   (design 5.5). The current profile is the **merged** view of the entries of one identity, and
 *   every field is taken from the newest entry that carries it (design 5.5).
 *
 * The service holds no rule of the HTTP: it answers in outcomes, and the controller turns them
 * into responses.
 */
final class ActorProfileService
{
    /** The reason code of a request whose shape the tower refuses. */
    public const REASON_INVALID_REQUEST = 'invalid_request';

    /** The most number of characters a self introduction of an actor holds (design 5.1). */
    public const BIO_MAXIMUM = 500;

    /**
     * The prefix of the id of the entry of an actor profile.
     *
     * The id of the entry is derived from the identity of the actor and from the moment of the
     * entry, so that two entries of the same actor never share an id: the ledger is append only
     * and the id of an entry is unique in the repository (spec 2.3).
     */
    public const ENTRY_ID_PREFIX = 'actor-profile:';

    public function __construct(private readonly PushService $push)
    {
    }

    /**
     * Registers an actor (TOWER-M2 design 5.7).
     *
     * The order of the decisions is the rule of the design:
     *
     * 1. the caller is asked whether it may register an actor at all. The credential that went
     *    through is not enough: the actor has to be registered inside the namespace of the
     *    caller, and a caller that is not a user of the front owns no namespace at all. The
     *    refusal is a 403 `permission_denied`, and not a 401 (design 3.3.1 and 3.6).
     * 2. the shape of the request is checked. The actor id has to hold the grammar of the design
     *    4.1, and the display name is required (design 5.3).
     * 3. the entry is pushed into the ledger. The answer of the API is the answer of that Push
     *    (design 5.7).
     *
     * @param UserOperator $operator The caller.
     * @param ILedgerRepository $repository The ledger the profile is registered in.
     * @param array<string, mixed> $request The body of the request.
     */
    public function register(
        UserOperator $operator,
        ILedgerRepository $repository,
        array $request,
    ): ActorProfileOutcome {
        $ownerUserId = $operator->userId();
        $namespace = ActorNamespace::ofUser($ownerUserId);
        if ($namespace === '') {
            // A caller that is not a user of the front owns no namespace. The namespace of an
            // actor comes from its owner (design 4.2), and the request never names one
            // (design 5.7).
            return ActorProfileOutcome::permissionDenied(
                'The caller owns no namespace of its own.',
            );
        }

        // A request that names a namespace is refused: the namespace comes from the owner and it
        // is not the request that decides it (design 5.7).
        $named = self::text($request, 'namespace');
        if ($named !== null && trim($named) !== '' && trim($named) !== $namespace) {
            return ActorProfileOutcome::permissionDenied(
                'The namespace of an actor comes from its owner and is not named by the request.',
            );
        }

        $actorId = self::text($request, 'actor_id');
        if ($actorId === null || !ActorNamespace::isValidActorId($actorId)) {
            return ActorProfileOutcome::invalidRequest(
                self::REASON_INVALID_REQUEST,
                'The actor id holds 1 to 32 characters of lowercase letters, digits, hyphens and underscores.',
            );
        }

        $displayName = self::text($request, 'display_name');
        if ($displayName === null || trim($displayName) === '') {
            return ActorProfileOutcome::invalidRequest(
                self::REASON_INVALID_REQUEST,
                'The actor profile names its display name.',
            );
        }

        $bio = self::text($request, 'bio') ?? '';
        if (mb_strlen($bio) > self::BIO_MAXIMUM) {
            return ActorProfileOutcome::invalidRequest(
                self::REASON_INVALID_REQUEST,
                'The bio holds at most 500 characters.',
            );
        }

        $profile = new ActorProfile(
            $namespace,
            $actorId,
            $displayName,
            $bio,
            self::text($request, 'icon_id'),
            self::text($request, 'kind') ?? '',
            $ownerUserId,
        );

        return $this->pushProfile($operator, $repository, $profile, $operator->actorId);
    }

    /**
     * Changes an actor (TOWER-M2 design 5.7).
     *
     * The order of the decisions is the rule of the design:
     *
     * 1. the caller is asked whether it may change that actor at all. The actor lives in the
     *    namespace of its owner, so only the owner (or an administrator) may change it. The
     *    refusal is a 403 `permission_denied`, and it comes before the ledger is read, so that the
     *    existence of another actor is never revealed (design 3.6).
     * 2. the shape of the request is checked. The actor id of the address has to hold the grammar
     *    of the design 4.1, and the fields the request names are checked one by one.
     * 3. the new entry is pushed into the ledger. The change is append only: the old entry stays
     *    in the ledger (design 5.5).
     *
     * @param UserOperator $operator The caller.
     * @param ILedgerRepository $repository The ledger the profile lives in.
     * @param string $namespace The namespace of the address.
     * @param string $actorId The actor id of the address.
     * @param array<string, mixed> $request The body of the request.
     */
    public function update(
        UserOperator $operator,
        ILedgerRepository $repository,
        string $namespace,
        string $actorId,
        array $request,
    ): ActorProfileOutcome {
        if (!ActorNamespace::isValidActorId($actorId)) {
            return ActorProfileOutcome::invalidRequest(
                self::REASON_INVALID_REQUEST,
                'The actor id holds 1 to 32 characters of lowercase letters, digits, hyphens and underscores.',
            );
        }
        if (!ActorNamespace::isValid($namespace)) {
            return ActorProfileOutcome::invalidRequest(
                self::REASON_INVALID_REQUEST,
                'The namespace of an actor is a list of slugs.',
            );
        }
        if (!$this->mayChange($operator, $namespace)) {
            // The refusal comes before the ledger is read, so that the existence of another actor
            // is never revealed (design 3.6).
            return ActorProfileOutcome::permissionDenied(
                'Only the owner of the namespace may change an actor of it.',
            );
        }

        $current = $this->profileOf($repository, $namespace, $actorId);
        if ($current === null) {
            return ActorProfileOutcome::notFound();
        }

        $displayName = self::text($request, 'display_name');
        if ($displayName !== null && trim($displayName) === '') {
            return ActorProfileOutcome::invalidRequest(
                self::REASON_INVALID_REQUEST,
                'The actor profile names its display name.',
            );
        }
        $bio = self::text($request, 'bio');
        if ($bio !== null && mb_strlen($bio) > self::BIO_MAXIMUM) {
            return ActorProfileOutcome::invalidRequest(
                self::REASON_INVALID_REQUEST,
                'The bio holds at most 500 characters.',
            );
        }

        // Every field of the change is a partial change: a field the request does not name keeps
        // the value the current profile holds (design 5.7).
        $profile = new ActorProfile(
            $namespace,
            $actorId,
            $displayName ?? $current->displayName,
            $bio ?? $current->bio,
            array_key_exists('icon_id', $request)
                ? self::text($request, 'icon_id')
                : $current->iconId,
            array_key_exists('kind', $request)
                ? (self::text($request, 'kind') ?? '')
                : $current->kind,
            $current->ownerUserId !== '' ? $current->ownerUserId : $operator->userId(),
            $current->createdAt,
        );

        return $this->pushProfile($operator, $repository, $profile, $operator->actorId);
    }

    /**
     * The list of the actors of an owner (TOWER-M2 design 5.5).
     *
     * The list is the merged view of the ledger: one profile per identity, and every field of
     * the profile is taken from the newest entry that carries it (design 5.5).
     *
     * @param ILedgerRepository $repository The ledger the profiles live in.
     * @param string $namespace The namespace of the owner. An empty namespace lists every actor
     *                          of the repository.
     */
    public function list(ILedgerRepository $repository, string $namespace = ''): ActorProfileOutcome
    {
        return ActorProfileOutcome::listOf($this->profilesOf($repository, $namespace));
    }

    /**
     * The current profile of one actor, or null when the ledger holds none.
     *
     * The profile is the merged view of the entries of the identity: the pair of the namespace
     * and the actor id is the identity (design 5.5).
     *
     * @param ILedgerRepository $repository The ledger the profiles live in.
     * @param string $namespace The namespace of the owner.
     * @param string $actorId The actor id inside the namespace.
     */
    public function profileOf(
        ILedgerRepository $repository,
        string $namespace,
        string $actorId,
    ): ?ActorProfile {
        $entries = $this->entriesOf($repository);
        $profile = $this->merge($entries, $namespace, $actorId);
        return $profile;
    }

    /**
     * The current profiles of the actors of a namespace.
     *
     * @param ILedgerRepository $repository The ledger the profiles live in.
     * @param string $namespace The namespace of the owner. An empty namespace lists every actor
     *                          of the repository.
     *
     * @return array<int, ActorProfile>
     */
    public function profilesOf(ILedgerRepository $repository, string $namespace = ''): array
    {
        $entries = $this->entriesOf($repository);

        // The identities of the ledger, in the order they came in. The order of the list is the
        // order of the ledger, so that the front shows the actors in the order they were made.
        $order = [];
        $grouped = [];
        foreach ($entries as $entry) {
            $profile = ActorProfile::ofEntry($entry);
            if ($profile === null) {
                continue;
            }
            $key = $profile->namespace . "\0" . $profile->actorId;
            if (!isset($grouped[$key])) {
                $grouped[$key] = [];
                $order[] = $key;
            }
            $grouped[$key][] = $entry;
        }

        $profiles = [];
        foreach ($order as $key) {
            $profile = $this->merge($grouped[$key], null, null);
            if ($profile === null) {
                continue;
            }
            if ($namespace !== '' && $profile->namespace !== $namespace) {
                continue;
            }
            $profiles[] = $profile;
        }
        return $profiles;
    }

    /**
     * The entries of the ledger that carry an actor profile, oldest first.
     *
     * @param ILedgerRepository $repository The ledger.
     *
     * @return array<int, Entry>
     */
    private function entriesOf(ILedgerRepository $repository): array
    {
        $entries = [];
        foreach ($repository->entriesAfter(0) as $entry) {
            if ($entry->kind !== EntryKind::ACTOR_PROFILE) {
                continue;
            }
            $entries[] = $entry;
        }
        return $entries;
    }

    /**
     * The merged view of the entries of one identity.
     *
     * The rule is the one of the design 5.5: every field is taken from the newest entry that
     * carries it, and an entry that omits a field does not erase it.
     *
     * The entries are walked from the oldest to the newest, so the last entry that carries a field
     * is the newest one that carries it. The carrying of a field is decided by the **key** of the
     * payload and not by its value: an entry that carries `bio` with an empty string carries the
     * field, and it clears the bio of the older entry.
     *
     * @param array<int, Entry> $entries The entries of the identity, oldest first.
     * @param string|null $namespace The namespace to look for, or null when the identity is
     *                               already known.
     * @param string|null $actorId The actor id to look for, or null when the identity is already
     *                             known.
     */
    private function merge(array $entries, ?string $namespace, ?string $actorId): ?ActorProfile
    {
        $namespaceValue = null;
        $actorIdValue = null;
        $displayName = null;
        $bio = null;
        $iconId = null;
        $kind = null;
        $ownerUserId = null;
        $createdAt = null;
        $newest = null;
        $found = false;

        foreach ($entries as $entry) {
            $candidate = ActorProfile::ofEntry($entry);
            if ($candidate === null) {
                continue;
            }
            if ($namespace !== null && $candidate->namespace !== $namespace) {
                continue;
            }
            if ($actorId !== null && $candidate->actorId !== $actorId) {
                continue;
            }
            $found = true;
            $newest = $entry;

            $payload = $entry->payload;
            $namespaceValue = $candidate->namespace;
            $actorIdValue = $candidate->actorId;
            if (array_key_exists('display_name', $payload) && is_string($payload['display_name'])) {
                $displayName = $payload['display_name'];
            }
            if (array_key_exists('bio', $payload) && is_string($payload['bio'])) {
                $bio = $payload['bio'];
            }
            if (array_key_exists('icon_id', $payload)) {
                $iconId = is_string($payload['icon_id']) ? $payload['icon_id'] : null;
            }
            if (array_key_exists('kind', $payload) && is_string($payload['kind'])) {
                $kind = $payload['kind'];
            }
            if (array_key_exists('owner_user_id', $payload) && is_string($payload['owner_user_id'])) {
                $ownerUserId = $payload['owner_user_id'];
            }
            if ($createdAt === null) {
                // The moment the profile was made at is the moment of the oldest entry: it is the
                // moment the identity came to be (TOWER-7-DISCLOSURE-4).
                $createdAt = $entry->createdAt;
            }
        }

        if (!$found) {
            return null;
        }

        return new ActorProfile(
            (string) $namespaceValue,
            (string) $actorIdValue,
            $displayName ?? '',
            $bio ?? '',
            $iconId,
            $kind ?? '',
            $ownerUserId ?? '',
            $createdAt,
            // The moment the profile was changed at is the moment of the newest entry: the ledger
            // is the authority of the moments (spec 4.1).
            $newest?->createdAt,
        );
    }

    /**
     * Pushes the entry of the profile into the ledger.
     *
     * The registration of an actor goes through the Push of the tower, and the answer of the API
     * is the answer of that Push (design 5.7). The Push of the tower is the entrance, so the
     * entries of the actor profile go through the same checks as every other entry.
     *
     * @param UserOperator $operator The caller.
     * @param ILedgerRepository $repository The ledger.
     * @param ActorProfile $profile The profile to record.
     * @param string $actorId The identity of the actor that pushes the entry.
     */
    private function pushProfile(
        UserOperator $operator,
        ILedgerRepository $repository,
        ActorProfile $profile,
        string $actorId,
    ): ActorProfileOutcome {
        $payload = $profile->toPayload();
        $entry = new Entry(
            self::newEntryId($profile),
            EntryKind::ACTOR_PROFILE,
            null,
            $actorId !== '' ? $actorId : $profile->identity(),
            gmdate('Y-m-d\TH:i:s\Z', time()),
            $payload,
            CanonicalJson::sha256($payload),
        );

        $caller = $this->callerOf($operator, $repository, $entry);
        $results = $this->push->push($repository, $caller, [$entry]);
        $result = $results[0] ?? null;
        if ($result === null || $result->status === PushResult::STATUS_REJECTED) {
            return ActorProfileOutcome::invalidRequest(
                self::REASON_INVALID_REQUEST,
                $result?->detail ?? 'The tower refused the entry of the actor profile.',
            );
        }

        return ActorProfileOutcome::ok($profile);
    }

    /**
     * The caller of the Push of the entry of the profile.
     *
     * The caller is the operator of the request. A caller of the front plane is a user of the
     * front, and the Push needs a caller of the machine plane, so the identity of the caller is
     * the actor identity of the owner of the profile. The scope is the whole repository: the
     * entries of the actor profile belong to no domain (domain design 2.3).
     *
     * @param UserOperator $operator The operator of the request.
     * @param ILedgerRepository $repository The ledger.
     * @param Entry $entry The entry that is pushed.
     */
    private function callerOf(
        UserOperator $operator,
        ILedgerRepository $repository,
        Entry $entry,
    ): AuthenticatedCaller {
        $actorId = $entry->actorId ?? '';
        return new AuthenticatedCaller(
            'node:' . $actorId,
            $actorId,
            [],
        );
    }

    /**
     * Whether the caller may change the actors of a namespace.
     *
     * The owner of the namespace may change its actors, and an administrator may change the
     * actors of anybody (design 3.5). The actor of the machine plane is not a user of the front,
     * so it owns no namespace of its own: the actors of the front are the business of the users
     * of the front.
     *
     * @param UserOperator $operator The caller.
     * @param string $namespace The namespace of the actor.
     */
    private function mayChange(UserOperator $operator, string $namespace): bool
    {
        if ($operator->mayAdministerUsers()) {
            return true;
        }
        if ($operator->user === null) {
            return false;
        }
        return ActorNamespace::ofUser($operator->user->userId) === $namespace;
    }

    /**
     * The id of the entry of an actor profile.
     *
     * The id is derived from the identity of the actor and from the moment of the entry, so that
     * two entries of the same actor never share an id: the ledger is append only and the id of
     * an entry is unique in the repository (spec 2.3).
     *
     * @param ActorProfile $profile The profile the entry carries.
     */
    private static function newEntryId(ActorProfile $profile): string
    {
        $moment = gmdate('Y-m-d\TH:i:s\Z', time());
        $nonce = bin2hex(random_bytes(8));
        return self::ENTRY_ID_PREFIX . $profile->namespace . ':' . $profile->actorId . ':'
            . $moment . ':' . $nonce;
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
}
