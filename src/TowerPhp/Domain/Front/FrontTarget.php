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
 * - /{name}.mewmew/{domain}/{milestone} is a milestone of a domain.
 *
 * The server walks the registered domain tree greedily and resolves the remaining last segment
 * as a milestone when it matches the milestone slug of the node it stands on. A milestone is only
 * ever the last segment: nothing hangs below a milestone (domain design 3.2).
 *
 * The target is the answer of the resolution. It is a value: the resolution holds no rule of its
 * own, and the front of the tower reads the target to build its view.
 */
final class FrontTarget
{
    public const KIND_REPOSITORY = 'repository';
    public const KIND_DOMAIN = 'domain';
    public const KIND_MILESTONE = 'milestone';

    /**
     * @param string $kind The kind of the target: repository, domain or milestone.
     * @param string $repository The name of the repository without the .mewmew suffix.
     * @param string|null $domainId The identity of the domain the target is in, null for the
     *                              repository itself.
     * @param string|null $domainSlug The slug of the domain the target is in.
     * @param string|null $domainPath The slug path of the domain, from the root down.
     * @param string|null $milestoneSlug The slug of the milestone, null when the target is not a
     *                                   milestone.
     * @param array<int, string> $segments The segments the target was resolved from.
     */
    public function __construct(
        public readonly string $kind,
        public readonly string $repository,
        public readonly ?string $domainId = null,
        public readonly ?string $domainSlug = null,
        public readonly ?string $domainPath = null,
        public readonly ?string $milestoneSlug = null,
        public readonly array $segments = [],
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
