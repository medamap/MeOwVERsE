<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The target of a front request (spec 9.2, domain design 3).
 *
 * The URL structure is the domain responsibility tree itself:
 *
 * - /{name}.mewmew is the top of the repository,
 * - /{name}.mewmew/api is the API entry,
 * - /{name}.mewmew/{domain} is a domain,
 * - /{name}.mewmew/{domain}/{milestone} is a milestone of a domain,
 * - /{name}.mewmew/{domain}/@{milestone} is the same milestone, named by its sigil,
 * - /{name}.mewmew/{domain}/!{number} is a ticket of that domain,
 * - /{name}.mewmew/{domain}/@{milestone}!{number} is a ticket of that milestone.
 *
 * The sigils are the URI grammar of the boss (2026-12-15): the last segment of a path may carry
 * a milestone behind `@` and a ticket behind `!`, and a path may consist of only `@slug`, only
 * `!number` or `@slug!number`. The position of a part never decides its type: the sigils do.
 *
 * The target is the answer of the resolution. It is a value: the resolution holds no rule of its
 * own, and the front of the tower reads the target to build its view.
 */
final class FrontTarget
{
    public const KIND_REPOSITORY = 'repository';
    public const KIND_DOMAIN = 'domain';
    public const KIND_MILESTONE = 'milestone';
    public const KIND_TICKET = 'ticket';

    /**
     * @param string $kind The kind of the target: repository, domain, milestone or ticket.
     * @param string $repository The name of the repository without the .mewmew suffix.
     * @param string|null $domainId The identity of the domain the target is in, null for the
     *                              repository itself.
     * @param string|null $domainSlug The slug of the domain the target is in.
     * @param string|null $domainPath The slug path of the domain, from the root down.
     * @param string|null $milestoneSlug The slug of the milestone, null when the target is not a
     *                                   milestone.
     * @param array<int, string> $segments The segments the target was resolved from.
     * @param string|null $ticketId The identity of the ticket, null when the target is not a ticket.
     * @param int|null $ticketNumber The number of the ticket the path named, null when the path
     *                               named no ticket.
     * @param bool $addressed Whether the path addressed the target with a sigil. A target that
     *                        was addressed by a sigil is hidden from the unauthenticated view
     *                        when the rules do not publish it: the front must not tell that the
     *                        node exists.
     * @param bool $rootTicket Whether the path addressed the ticket by the ROOT address: the
     *                          form `/{repository}.mewmew/!{number}`, which carries no milestone
     *                          segment. The root address names a ticket whose current milestone
     *                          binding is null. A ticket that carries a milestone is addressed by
     *                          the milestone form, and the root address of it answers a 404
     *                          (TOWER-8-UNASSIGNED).
     */
    public function __construct(
        public readonly string $kind,
        public readonly string $repository,
        public readonly ?string $domainId = null,
        public readonly ?string $domainSlug = null,
        public readonly ?string $domainPath = null,
        public readonly ?string $milestoneSlug = null,
        public readonly array $segments = [],
        public readonly ?string $ticketId = null,
        public readonly ?int $ticketNumber = null,
        public readonly bool $addressed = false,
        public readonly bool $rootTicket = false,
    ) {
    }

    /** Whether the target is the top of the repository. */
    public function isRepository(): bool
    {
        return $this->kind === self::KIND_REPOSITORY;
    }

    /** Whether the target is a domain. */
    public function isDomain(): bool
    {
        return $this->kind === self::KIND_DOMAIN;
    }

    /** Whether the target is a milestone. */
    public function isMilestone(): bool
    {
        return $this->kind === self::KIND_MILESTONE;
    }

    /** Whether the target is a ticket. */
    public function isTicket(): bool
    {
        return $this->kind === self::KIND_TICKET;
    }

    /**
     * The path of the target, relative to the repository.
     *
     * The path is the slug path of the domain and, for a milestone, the slug of the milestone
     * after it. The repository top has an empty path.
     */
    public function relativePath(): string
    {
        if ($this->isRepository()) {
            return '';
        }
        $path = $this->domainPath ?? '';
        if ($this->isMilestone() && $this->milestoneSlug !== null) {
            $path = $path === '' ? $this->milestoneSlug : $path . '/' . $this->milestoneSlug;
        }
        return $path;
    }
}
