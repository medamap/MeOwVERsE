<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Entries;

/**
 * The identity key of an entry: the key of the object the entry speaks of.
 *
 * The key is defined per kind (spec 2.3). A milestone is the pair of its domain id and its slug,
 * a ticket is its ticket id and a domain is the domain id of its payload. The keys of a milestone
 * and of a ticket are the identities the front counts with (TOWER-7-DISCLOSURE-4).
 *
 * A kind without a key has no key at all, so every entry of it is a new entry. The kinds that
 * carry a key are the ones the content idempotency covers (TOWER-9-REPUBLISH design 2.2): the
 * domain, the milestone and the ticket.
 *
 * The internal form of the key is not a specification: the key never reaches a response. The
 * separator is the NUL character, which no identifier of the tower may hold, so two different
 * pairs cannot be mistaken for one another.
 *
 * The key always has three parts: the kind, the domain id and the third part, which is the slug
 * of a milestone and the ticket id or the domain id of the other kinds. The middle part of a
 * ticket and of a domain is empty, because they are named by one value only.
 */
final class IdentityKey
{
    /**
     * The identity key of an entry, or null when the kind of the entry has no key.
     *
     * @param Entry $entry The entry.
     */
    public static function of(Entry $entry): ?string
    {
        return match ($entry->kind) {
            EntryKind::MILESTONE => self::ofMilestone($entry->declaredDomainId(), $entry->declaredSlug()),
            EntryKind::TICKET => self::ofTicket($entry->ticketId),
            EntryKind::DOMAIN => self::ofDomain($entry->declaredDomainId()),
            default => null,
        };
    }

    /**
     * The identity key of a milestone: its domain id and its slug.
     *
     * A milestone that declares no domain id or no slug has no key: it names no object yet, so
     * it cannot be compared with another entry.
     */
    public static function ofMilestone(?string $domainId, ?string $slug): ?string
    {
        if ($domainId === null || $domainId === '' || $slug === null || $slug === '') {
            return null;
        }
        return 'milestone' . "\0" . $domainId . "\0" . $slug;
    }

    /**
     * The identity key of a ticket: its ticket id.
     */
    public static function ofTicket(?string $ticketId): ?string
    {
        if ($ticketId === null || $ticketId === '') {
            return null;
        }
        return 'ticket' . "\0" . "\0" . $ticketId;
    }

    /**
     * The identity key of a domain: the domain id of its payload.
     */
    public static function ofDomain(?string $domainId): ?string
    {
        if ($domainId === null || $domainId === '') {
            return null;
        }
        return 'domain' . "\0" . "\0" . $domainId;
    }
}
