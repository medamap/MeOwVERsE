<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The path of the front, read as the grammar of the sigils (the URI grammar of the boss, 2026-12-15).
 *
 * After /{repository}.mewmew the path is a list of segments joined by a slash. The grammar of a
 * path is:
 *
 * - a domain segment is a bare slug. It never contains the characters the sigils use, so the
 *   reading of a segment is unambiguous,
 * - the LAST segment may carry the suffixes of a milestone and of a ticket, in this order:
 *   [domain-slug][@milestone-slug][!ticket-number],
 * - a path may consist of only `@slug`, only `!number` or `@slug!number`: the milestones may lead,
 *   and the position of a part never decides its type. The sigils do.
 *
 * A path whose last segment carries no sigil at all is the BARE path: the domain tree decides
 * what it addresses, by the greedy descent of the domain design 3.2. Such a path is read as a
 * plain chain of domain slugs here, and the resolver walks it.
 *
 * The reading of the path is a pure matter of the shape of the text. It decides nothing about what
 * the path addresses: the resolver walks the tree and answers that question. A path that does not
 * fit the grammar is not a path of the front at all, and the caller answers it with a 404.
 */
final class FrontPath
{
    /** The sigil that names a milestone. */
    public const MILESTONE_SIGIL = '@';

    /** The sigil that names a ticket. */
    public const TICKET_SIGIL = '!';

    /**
     * @param array<int, string> $domains The slugs of the domains the path addresses, from the
     *                                    root down. It is empty when the path names no domain.
     * @param string|null $milestone The slug of the milestone the path addresses, null when it
     *                               names none.
     * @param int|null $ticket The number of the ticket the path addresses, null when it names none.
     * @param bool $sigils Whether the last segment of the path carried a sigil. A path whose last
     *                     segment carries no sigil is a bare path, and the tree decides what it
     *                     addresses.
     */
    public function __construct(
        public readonly array $domains,
        public readonly ?string $milestone = null,
        public readonly ?int $ticket = null,
        public readonly bool $sigils = false,
    ) {
    }

    /**
     * Reads a path out of its segments.
     *
     * The segments are the ones below the repository, in the order the path carries them.
     *
     * @param array<int, string> $segments The segments of the path.
     *
     * @return self|null The path, or null when the segments do not fit the grammar.
     */
    public static function read(array $segments): ?self
    {
        if ($segments === []) {
            // The top of the repository is a path of its own: it names no domain, no milestone and
            // no ticket.
            return new self([]);
        }

        $last = count($segments) - 1;

        $domains = [];
        foreach ($segments as $index => $segment) {
            if ($index === $last) {
                break;
            }
            // Every segment but the last one is a pure domain slug. A sigil in one of them is a
            // path that does not fit the grammar, because the sigils belong to the last segment.
            if (!self::isDomainSlug($segment)) {
                return null;
            }
            $domains[] = $segment;
        }

        $lastSegment = $segments[$last];
        $tail = self::readTail($lastSegment);
        if ($tail === null) {
            return null;
        }

        if ($tail['milestone'] === null && $tail['ticket'] === null) {
            // A bare last segment: the chain of the domain slugs, and the tree decides what it
            // addresses (the domain design 3.2).
            return new self(array_merge($domains, [$tail['domain']]), null, null, false);
        }

        return new self(
            $tail['domain'] === '' ? $domains : array_merge($domains, [$tail['domain']]),
            $tail['milestone'],
            $tail['ticket'],
            true,
        );
    }

    /**
     * Reads the last segment of a path.
     *
     * The segment carries an optional domain slug, an optional milestone slug behind the sigil
     * `@` and an optional ticket number behind the sigil `!`, in that order.
     *
     * @param string $segment The last segment of the path.
     *
     * @return array{domain: string, milestone: string|null, ticket: int|null}|null The reading of
     *                                                                               the segment, or
     *                                                                               null when it
     *                                                                               does not fit
     *                                                                               the grammar.
     */
    private static function readTail(string $segment): ?array
    {
        $domain = '';
        $milestone = null;
        $ticket = null;

        $milestoneAt = strpos($segment, self::MILESTONE_SIGIL);
        $ticketAt = strpos($segment, self::TICKET_SIGIL);

        if ($milestoneAt !== false && $ticketAt !== false && $milestoneAt > $ticketAt) {
            // The order of the sigils is fixed: the milestone comes before the ticket.
            return null;
        }

        $domainEnd = $milestoneAt !== false
            ? $milestoneAt
            : ($ticketAt !== false ? $ticketAt : strlen($segment));
        $domainPart = substr($segment, 0, $domainEnd);

        if ($domainPart !== '') {
            if (!self::isDomainSlug($domainPart)) {
                return null;
            }
            $domain = $domainPart;
        }

        if ($milestoneAt !== false) {
            $milestoneEnd = $ticketAt !== false ? $ticketAt : strlen($segment);
            $milestonePart = substr($segment, $milestoneAt + 1, $milestoneEnd - $milestoneAt - 1);
            if (!self::isMilestoneSlug($milestonePart)) {
                return null;
            }
            $milestone = $milestonePart;
        }

        if ($ticketAt !== false) {
            $ticketPart = substr($segment, $ticketAt + 1);
            if (!self::isTicketNumber($ticketPart)) {
                return null;
            }
            $ticket = (int) $ticketPart;
        }

        return ['domain' => $domain, 'milestone' => $milestone, 'ticket' => $ticket];
    }

    /**
     * Whether the text is a slug of a domain.
     *
     * The slug of a domain never carries a sigil, so the grammar of the domain is the grammar of
     * the slug itself.
     */
    private static function isDomainSlug(string $text): bool
    {
        return preg_match('/^[a-z0-9][a-z0-9_-]*$/', $text) === 1;
    }

    /**
     * Whether the text is a slug of a milestone.
     */
    private static function isMilestoneSlug(string $text): bool
    {
        return preg_match('/^[a-z0-9][a-z0-9_-]*$/', $text) === 1;
    }

    /**
     * Whether the text is the number of a ticket.
     *
     * The number is a run of digits. The leading zeros are allowed, because the number is read as
     * an integer, and the number of a ticket is the number it names, not the way it is written.
     */
    private static function isTicketNumber(string $text): bool
    {
        return $text !== '' && preg_match('/^[0-9]+$/', $text) === 1;
    }

    /** Whether the path names a milestone. */
    public function hasMilestone(): bool
    {
        return $this->milestone !== null;
    }

    /** Whether the path names a ticket. */
    public function hasTicket(): bool
    {
        return $this->ticket !== null;
    }

    /** Whether the path names a domain. */
    public function hasDomain(): bool
    {
        return $this->domains !== [];
    }

    /**
     * The slugs of the domains the path addresses, from the root down.
     *
     * @return array<int, string>
     */
    public function domainSlugs(): array
    {
        return $this->domains;
    }

    /**
     * The path of the domains, joined by a slash. It is empty when the path names no domain.
     */
    public function domainPath(): string
    {
        return implode('/', $this->domains);
    }
}
