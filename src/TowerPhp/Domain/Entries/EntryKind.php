<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Entries;

/**
 * The kinds of entry the tower accepts.
 *
 * The list is the one the base specification fixes (spec 2.2) plus the kinds the domain design
 * adds (domain design 2.1 and 7.1). The kind decides how the domain attribution of an entry is
 * derived, so it is a domain rule rather than a free string.
 */
final class EntryKind
{
    public const DOMAIN = 'domain';
    public const MILESTONE = 'milestone';
    public const TICKET = 'ticket';
    public const INSTRUCTION = 'instruction';
    public const QUEUE_ITEM = 'queue-item';
    public const CLAIM = 'claim';
    public const REPORT = 'report';
    public const CLAIM_EVIDENCE = 'claim-evidence';
    public const VERDICT = 'verdict';
    public const EVENT = 'event';
    public const NODE = 'node';
    public const BOUNDARY = 'boundary';
    public const MOUNT = 'mount';
    public const TRANSFER_REQUEST = 'transfer-request';
    public const TRANSFER_APPROVAL = 'transfer-approval';
    public const VISIBILITY_RULE = 'visibility-rule';

    /**
     * The kind of the entries that carry an actor profile (TOWER-M2 design 5.5).
     *
     * The actor profile is a ledger entry: the ledger is the canonical home of the profile and
     * the tower local copy is a cache over it (design 5.5).
     */
    public const ACTOR_PROFILE = 'actor-profile';

    /** @var array<string, true> */
    private const KNOWN = [
        self::DOMAIN => true,
        self::MILESTONE => true,
        self::TICKET => true,
        self::INSTRUCTION => true,
        self::QUEUE_ITEM => true,
        self::CLAIM => true,
        self::REPORT => true,
        self::CLAIM_EVIDENCE => true,
        self::VERDICT => true,
        self::EVENT => true,
        self::NODE => true,
        self::BOUNDARY => true,
        self::MOUNT => true,
        self::TRANSFER_REQUEST => true,
        self::TRANSFER_APPROVAL => true,
        self::VISIBILITY_RULE => true,
        self::ACTOR_PROFILE => true,
    ];

    /** Whether the kind is one the tower knows. */
    public static function isKnown(string $kind): bool
    {
        return isset(self::KNOWN[$kind]);
    }

    /**
     * The kinds whose entries belong to a ticket and therefore take the domain of that ticket.
     *
     * @return array<string, true>
     */
    public static function ticketDependent(): array
    {
        return [
            self::INSTRUCTION => true,
            self::QUEUE_ITEM => true,
            self::CLAIM => true,
            self::REPORT => true,
            self::CLAIM_EVIDENCE => true,
            self::VERDICT => true,
        ];
    }

    /**
     * The kinds that carry a state transition and therefore need an expected version.
     *
     * @return array<string, true>
     */
    public static function stateTransition(): array
    {
        return [
            self::VERDICT => true,
        ];
    }

    /**
     * Whether the kind carries a state transition.
     *
     * A state transition changes the state of a ticket, so it is the kind that the optimistic
     * concurrency of the expected version guards (spec 3.6 and 4.1).
     */
    public static function isStateTransition(string $kind): bool
    {
        return isset(self::stateTransition()[$kind]);
    }
}
