<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Bootstrap;

use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapState;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\TowerDatabase;

/**
 * The store of the state of the bootstrap (TOWER-M2 design 2.5).
 *
 * The store holds one row in the table `tower_bootstrap_state`. The row says that an
 * administrator was registered once. The row is not deleted when the administrator is deleted:
 * the bootstrap credential never comes back (design 2.2 and 2.5).
 */
final class BootstrapStateStore
{
    public function __construct(private readonly TowerDatabase $database)
    {
    }

    /**
     * The state of the bootstrap of the tower.
     *
     * A tower that never registered an administrator holds no row yet, and its state is the
     * empty one.
     */
    public function state(): BootstrapState
    {
        $statement = $this->database->connection()->prepare(
            'SELECT administrator_registered_at, bootstrap_used_at
               FROM tower_bootstrap_state
              WHERE id = :id'
        );
        $statement->execute([':id' => self::ROW_ID]);
        $row = $statement->fetch();
        if (!is_array($row)) {
            return new BootstrapState();
        }
        $registeredAt = $row['administrator_registered_at'] ?? null;
        $usedAt = $row['bootstrap_used_at'] ?? null;
        return new BootstrapState(
            is_string($registeredAt) ? $registeredAt : null,
            is_string($usedAt) ? $usedAt : null,
        );
    }

    /**
     * Writes the instants of the registration of the first administrator.
     *
     * The row is written once. A second call does not move the instants, because the first
     * registration is the one that matters (design 2.5).
     *
     * @param string $registeredAt The instant of the registration.
     */
    public function recordRegistration(string $registeredAt): void
    {
        $this->database->connection()->prepare(
            'INSERT INTO tower_bootstrap_state
                (id, administrator_registered_at, bootstrap_used_at)
             VALUES (:id, :registered_at, :used_at)
             ON CONFLICT (id) DO UPDATE SET
                administrator_registered_at = COALESCE(
                    tower_bootstrap_state.administrator_registered_at, excluded.administrator_registered_at),
                bootstrap_used_at = COALESCE(
                    tower_bootstrap_state.bootstrap_used_at, excluded.bootstrap_used_at)'
        )->execute([
            ':id' => self::ROW_ID,
            ':registered_at' => $registeredAt,
            ':used_at' => $registeredAt,
        ]);
    }

    /** The identifier of the one row the table holds. */
    private const ROW_ID = 1;
}
