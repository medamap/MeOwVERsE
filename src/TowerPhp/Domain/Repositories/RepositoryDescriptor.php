<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Repositories;

/**
 * The descriptor of a repository (domain design 1.2).
 *
 * The descriptor holds the name, the display name, the scope, the domains the repository is the
 * authority of, the protocol versions it speaks and the creation information. The scope of the
 * repository is the range of the domain responsibility tree that the repository may hold and
 * read. The authority domains are the domains whose single writer the repository is.
 */
final class RepositoryDescriptor
{
    /**
     * @param string $name The name of the repository without the .mewmew suffix.
     * @param string $displayName The display name of the repository.
     * @param array<int, string> $scopeDomainIds The domains the scope covers. The root domain
     *                                            alone means every domain of the repository.
     * @param array<int, string> $authorityDomainIds The domains the repository is the authority
     *                                               of. It is a subset of the scope.
     * @param array<int, string> $protocolVersions The protocol versions the repository speaks.
     * @param string $createdBy The actor that created the repository.
     * @param string $createdAt The instant the repository was created at.
     * @param string|null $parentRepository The repository this one was split from.
     */
    public function __construct(
        public readonly string $name,
        public readonly string $displayName,
        public readonly array $scopeDomainIds,
        public readonly array $authorityDomainIds,
        public readonly array $protocolVersions,
        public readonly string $createdBy,
        public readonly string $createdAt,
        public readonly ?string $parentRepository = null,
    ) {
    }

    /** The full name of the repository, with the .mewmew suffix. */
    public function fullName(): string
    {
        return $this->name . '.mewmew';
    }

    /** The domains of the authority that the scope does not cover. */
    public function authorityOutsideScope(): array
    {
        return array_values(array_diff($this->authorityDomainIds, $this->scopeDomainIds));
    }
}
