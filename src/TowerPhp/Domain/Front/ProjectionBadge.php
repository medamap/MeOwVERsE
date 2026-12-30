<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * One badge of a ticket (TOWER-M2 design 6.3 and 6.4).
 *
 * A badge is one of the five roles of a ticket: the creator, the operator, the worker, the
 * auditor and the top auditor. The badge carries the role, the complete identity of the actor
 * that holds it, the name the front shows for the actor and the address of the icon of the actor.
 *
 * A role that nobody holds is a badge too: it is the empty badge, and it holds no actor and no
 * icon (design 6.4). The order of the badges is fixed by the design 6.4: the creator, the
 * operator, the worker, the auditor and the top auditor.
 *
 * The badge is a carried field: it appears only in the projection of a ticket and only for an
 * authenticated viewer (design 6.3). A badge is a face: the identity and the name of an actor are
 * internal information, and the existence of a report or of a verdict is evidence of the state
 * transition of the ticket.
 */
final class ProjectionBadge
{
    /** The role of the creator: the actor that registered the ticket. */
    public const ROLE_CREATOR = 'creator';

    /** The role of the operator: the actor that routed the ticket. */
    public const ROLE_OPERATOR = 'operator';

    /** The role of the worker: the actor that reported on the ticket. */
    public const ROLE_WORKER = 'worker';

    /** The role of the auditor: the actor that judged the ticket. */
    public const ROLE_AUDITOR = 'auditor';

    /** The role of the top auditor: the actor that accepted the ticket. */
    public const ROLE_TOP_AUDITOR = 'top-auditor';

    /**
     * The five roles of a ticket, in the order the badges are shown in (design 6.4).
     *
     * @var array<int, string>
     */
    public const ROLES = [
        self::ROLE_CREATOR,
        self::ROLE_OPERATOR,
        self::ROLE_WORKER,
        self::ROLE_AUDITOR,
        self::ROLE_TOP_AUDITOR,
    ];

    /** The Japanese label of every role (design 6.1). */
    private const LABELS = [
        self::ROLE_CREATOR => '起票者',
        self::ROLE_OPERATOR => 'オペレータ',
        self::ROLE_WORKER => 'ワーカー',
        self::ROLE_AUDITOR => '監査者',
        self::ROLE_TOP_AUDITOR => 'トップ監査者',
    ];

    /**
     * @param string $role The role the badge carries. It is one of the five roles.
     * @param string|null $actorId The complete identity of the actor that holds the role. It is
     *                              null when nobody holds the role.
     * @param string|null $displayName The name the front shows for the actor. It is null when
     *                                 nobody holds the role.
     * @param string|null $iconUrl The address of the icon of the actor. It is null when the actor
     *                              has no icon, and it is null when nobody holds the role.
     */
    public function __construct(
        public readonly string $role,
        public readonly ?string $actorId = null,
        public readonly ?string $displayName = null,
        public readonly ?string $iconUrl = null,
    ) {
    }

    /**
     * The Japanese label of the role.
     */
    public function label(): string
    {
        return self::LABELS[$this->role] ?? $this->role;
    }

    /**
     * Whether nobody holds the role of the badge.
     *
     * The empty badge is the grey circle of the design 6.4: it has no icon, and its label is the
     * name of the role alone.
     */
    public function isEmpty(): bool
    {
        return $this->actorId === null || $this->actorId === '';
    }

    /**
     * The wire form of the badge.
     *
     * The `icon_url` is carried only when the actor of the tower has an icon. The absence of the
     * icon is the null of the field, and the drawing of the fallback is the work of the display
     * side (design 6.3).
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        return [
            'role' => $this->role,
            'actor_id' => $this->actorId,
            'label' => $this->label(),
            'display_name' => $this->displayName,
            'icon_url' => $this->iconUrl,
        ];
    }

    /**
     * Builds a badge out of its wire form (TOWER-10-FRONT-CACHE).
     *
     * @param array<string, mixed> $wire The wire form of the badge.
     *
     * @return ProjectionBadge|null The badge, or null when the wire form is broken.
     */
    public static function fromWire(array $wire): ?self
    {
        $role = $wire['role'] ?? null;
        if (!is_string($role) || $role === '') {
            return null;
        }
        $actorId = $wire['actor_id'] ?? null;
        $displayName = $wire['display_name'] ?? null;
        $iconUrl = $wire['icon_url'] ?? null;
        return new self(
            $role,
            is_string($actorId) && $actorId !== '' ? $actorId : null,
            is_string($displayName) && $displayName !== '' ? $displayName : null,
            is_string($iconUrl) && $iconUrl !== '' ? $iconUrl : null,
        );
    }
}
