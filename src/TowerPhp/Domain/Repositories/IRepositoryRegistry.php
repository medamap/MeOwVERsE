<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Repositories;

/**
 * The registry of the repositories of the tower.
 *
 * Every repository is an independent ledger. The registry holds the descriptors and creates a
 * repository that does not exist yet, because the first push of a repository creates it.
 */
interface IRepositoryRegistry
{
    /** The descriptor of the repository with the given name, or null when it does not exist. */
    public function find(string $name): ?RepositoryDescriptor;

    /** The ledger of the repository with the given name. The repository is created if needed. */
    public function open(string $name): ILedgerRepository;

    /** Every descriptor the registry holds. */
    public function all(): array;
}
