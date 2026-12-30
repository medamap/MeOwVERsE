<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Persistence;

use MeOwVERsE\TowerPhp\Domain\Auth\Node;
use MeOwVERsE\TowerPhp\Domain\Repositories\INodeRegistry;

/**
 * The SQLite implementation of the registry of the nodes (spec 5.3).
 *
 * The registry holds the scope of every node and the instant the node was seen last. The last
 * seen instant is the survival signal of the tower: there is no dedicated heartbeat traffic
 * (spec 5.4).
 */
final class SqliteNodeRegistry implements INodeRegistry
{
    public function __construct(private readonly TowerDatabase $database)
    {
    }

    public function find(string $nodeId): ?Node
    {
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM nodes WHERE node_id = :node'
        );
        $statement->execute([':node' => $nodeId]);
        $row = $statement->fetch();
        return $row === false ? null : self::toNode($row);
    }

    public function findByActor(string $actorId): ?Node
    {
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM nodes WHERE actor_id = :actor ORDER BY node_id LIMIT 1'
        );
        $statement->execute([':actor' => $actorId]);
        $row = $statement->fetch();
        return $row === false ? null : self::toNode($row);
    }

    public function register(
        string $nodeId,
        string $actorId,
        string $machine,
        array $scopeDomainIds,
        \DateTimeImmutable $now,
    ): Node {
        $this->database->connection()->prepare(
            'INSERT INTO nodes (node_id, actor_id, machine, scope_domain_ids, state, last_seen)
             VALUES (:node, :actor, :machine, :scope, :state, :last_seen)
             ON CONFLICT (node_id) DO UPDATE SET
                actor_id = excluded.actor_id,
                machine = excluded.machine,
                scope_domain_ids = excluded.scope_domain_ids,
                state = excluded.state'
        )->execute([
            ':node' => $nodeId,
            ':actor' => $actorId,
            ':machine' => $machine,
            ':scope' => json_encode(array_values($scopeDomainIds)),
            ':state' => Node::STATE_ACTIVE,
            ':last_seen' => $now->format('Y-m-d\TH:i:s.v\Z'),
        ]);
        $node = $this->find($nodeId);
        if ($node === null) {
            throw new \RuntimeException('The node ' . $nodeId . ' could not be registered.');
        }
        return $node;
    }

    public function revoke(string $nodeId, \DateTimeImmutable $now): void
    {
        $this->database->connection()->prepare(
            'UPDATE nodes SET state = :state WHERE node_id = :node'
        )->execute([
            ':state' => Node::STATE_REVOKED,
            ':node' => $nodeId,
        ]);
    }

    public function touch(string $nodeId, \DateTimeImmutable $now): void
    {
        $this->database->connection()->prepare(
            'UPDATE nodes SET last_seen = :last_seen WHERE node_id = :node'
        )->execute([
            ':last_seen' => $now->format('Y-m-d\TH:i:s.v\Z'),
            ':node' => $nodeId,
        ]);
    }

    public function all(): array
    {
        $rows = $this->database->connection()
            ->query('SELECT * FROM nodes ORDER BY node_id')
            ->fetchAll();
        $nodes = [];
        foreach ($rows as $row) {
            $nodes[] = self::toNode($row);
        }
        return $nodes;
    }

    /**
     * Reads a node from a row of the nodes table.
     *
     * @param array<string, mixed> $row The row.
     */
    private static function toNode(array $row): Node
    {
        $scope = json_decode((string) $row['scope_domain_ids'], true);
        $scopeDomainIds = [];
        if (is_array($scope)) {
            foreach ($scope as $value) {
                if (is_string($value)) {
                    $scopeDomainIds[] = $value;
                }
            }
        }
        return new Node(
            (string) $row['node_id'],
            (string) $row['actor_id'],
            (string) $row['machine'],
            $scopeDomainIds,
            (string) $row['state'],
            $row['last_seen'] === null ? null : new \DateTimeImmutable((string) $row['last_seen']),
        );
    }
}
