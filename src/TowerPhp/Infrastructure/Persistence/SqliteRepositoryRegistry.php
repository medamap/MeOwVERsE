<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Persistence;

use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Repositories\IRepositoryRegistry;
use MeOwVERsE\TowerPhp\Domain\Repositories\RepositoryDescriptor;
use MeOwVERsE\TowerPhp\Domain\Time\IClock;

/**
 * The SQLite implementation of the registry of the repositories.
 *
 * Every repository is an independent ledger. The registry creates a repository the first time it
 * is opened, because the first push of a repository creates it (spec 11.2: the first tenant
 * starts as a single repository that covers every scope).
 */
final class SqliteRepositoryRegistry implements IRepositoryRegistry
{
    /** @var array<string, SqliteLedgerRepository> */
    private array $open = [];

    /**
     * @param TowerDatabase $database The database of the tower.
     * @param IClock $clock The clock of the tower. It judges the expiry of the leases (spec 4.3).
     */
    public function __construct(
        private readonly TowerDatabase $database,
        private readonly IClock $clock,
    ) {
    }

    public function find(string $name): ?RepositoryDescriptor
    {
        $row = $this->rowOf($name);
        if ($row === null) {
            return null;
        }
        return self::toDescriptor($row);
    }

    public function open(string $name): ILedgerRepository
    {
        if (isset($this->open[$name])) {
            return $this->open[$name];
        }
        $repository = new SqliteLedgerRepository($this->database, $name, $this->clock);
        if ($this->rowOf($name) === null) {
            // The repository is created with a root domain node. The identity of the root domain
            // is derived from the name of the repository, so the creation is reproducible and
            // does not need a clock.
            $repository->create(
                $name,
                self::rootDomainIdOf($name),
                'actor:tower',
                '1970-01-01T00:00:00.000Z',
                [],
                [],
                ['v1'],
            );
        }
        $this->open[$name] = $repository;
        return $repository;
    }

    public function all(): array
    {
        $rows = $this->database->connection()
            ->query('SELECT name FROM repositories ORDER BY name')
            ->fetchAll();
        $descriptors = [];
        foreach ($rows as $row) {
            $descriptors[] = $this->open((string) $row['name'])->descriptor();
        }
        return $descriptors;
    }

    /**
     * The raw row of a repository, or null when the repository does not exist.
     *
     * This is the only place the registry reads the repositories table. Both find() and open()
     * use it, so that neither of them calls the other and the pair cannot recurse.
     *
     * @return array<string, mixed>|null
     */
    private function rowOf(string $name): ?array
    {
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM repositories WHERE name = :name'
        );
        $statement->execute([':name' => $name]);
        $row = $statement->fetch();
        return $row === false ? null : $row;
    }

    /**
     * Builds the descriptor of a repository out of its row.
     *
     * @param array<string, mixed> $row The row of the repositories table.
     */
    private static function toDescriptor(array $row): RepositoryDescriptor
    {
        return new RepositoryDescriptor(
            (string) $row['name'],
            (string) $row['display_name'],
            self::decodeList((string) $row['scope_domain_ids']),
            self::decodeList((string) $row['authority_domain_ids']),
            self::decodeList((string) $row['protocol_versions']),
            (string) $row['created_by'],
            (string) $row['created_at'],
            $row['parent_repository'] === null ? null : (string) $row['parent_repository'],
        );
    }

    /**
     * Decodes a list of strings a column stores as JSON.
     *
     * @return array<int, string>
     */
    private static function decodeList(string $json): array
    {
        $decoded = json_decode($json, true);
        if (!is_array($decoded)) {
            return [];
        }
        $values = [];
        foreach ($decoded as $value) {
            if (is_string($value)) {
                $values[] = $value;
            }
        }
        return $values;
    }

    /**
     * The identity of the root domain of a repository.
     *
     * The root domain is created together with the repository (domain design 2.1). The identity
     * is derived from the name of the repository, so that the creation is reproducible.
     */
    public static function rootDomainIdOf(string $name): string
    {
        $digest = hash('sha256', 'tower-root-domain:' . $name);
        return sprintf(
            '%s-%s-4%s-8%s-%s',
            substr($digest, 0, 8),
            substr($digest, 8, 4),
            substr($digest, 13, 3),
            substr($digest, 17, 3),
            substr($digest, 20, 12)
        );
    }
}
