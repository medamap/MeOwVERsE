<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Persistence;

use MeOwVERsE\TowerPhp\Domain\Auth\ActorToken;
use MeOwVERsE\TowerPhp\Domain\Repositories\ITokenRegistry;

/**
 * The SQLite implementation of the registry of the actor tokens (spec 5.2).
 *
 * The tower keeps the SHA-256 hash of the token and never the value itself. The lookup hashes
 * the value the request carries and compares the hashes.
 */
final class SqliteTokenRegistry implements ITokenRegistry
{
    public function __construct(private readonly TowerDatabase $database)
    {
    }

    public function findByValue(string $value): ?ActorToken
    {
        $hash = ActorToken::hashOf($value);
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM actor_tokens WHERE token_hash = :hash'
        );
        $statement->execute([':hash' => $hash]);
        $row = $statement->fetch();
        if ($row === false) {
            return null;
        }
        return new ActorToken(
            (string) $row['actor_id'],
            (string) $row['token_hash'],
            (string) $row['node_id'],
            new \DateTimeImmutable((string) $row['expires_at']),
            (int) $row['revoked'] === 1,
        );
    }

    public function issue(string $actorId, string $nodeId, \DateTimeImmutable $now): array
    {
        $issued = ActorToken::issue($actorId, $nodeId, $now);
        $this->database->connection()->prepare(
            'INSERT INTO actor_tokens (token_hash, actor_id, node_id, expires_at, revoked)
             VALUES (:hash, :actor, :node, :expires, 0)'
        )->execute([
            ':hash' => $issued['token']->tokenHash,
            ':actor' => $actorId,
            ':node' => $nodeId,
            ':expires' => $issued['token']->expiresAt->format('Y-m-d\TH:i:s.v\Z'),
        ]);
        return $issued;
    }

    /**
     * Stores the hash of a token value that is already known.
     *
     * The tower never issues a token value it knows in advance: the value is generated when the
     * token is issued. The seeding of a test tower is the one exception, because the client of a
     * seeded tower must know the value beforehand. The tower still keeps only the hash.
     *
     * @param string $value The value of the token.
     * @param string $actorId The actor the token belongs to.
     * @param string $nodeId The node the token belongs to.
     * @param \DateTimeImmutable $now The instant the token is issued at.
     */
    public function adopt(string $value, string $actorId, string $nodeId, \DateTimeImmutable $now): void
    {
        $this->database->connection()->prepare(
            'INSERT INTO actor_tokens (token_hash, actor_id, node_id, expires_at, revoked)
             VALUES (:hash, :actor, :node, :expires, 0)
             ON CONFLICT (token_hash) DO UPDATE SET
                actor_id = excluded.actor_id,
                node_id = excluded.node_id,
                expires_at = excluded.expires_at,
                revoked = 0'
        )->execute([
            ':hash' => ActorToken::hashOf($value),
            ':actor' => $actorId,
            ':node' => $nodeId,
            ':expires' => $now->add(new \DateInterval('P' . ActorToken::VALIDITY_DAYS . 'D'))
                ->format('Y-m-d\TH:i:s.v\Z'),
        ]);
    }

    public function revokeNode(string $nodeId, \DateTimeImmutable $now): void
    {
        $this->database->connection()->prepare(
            'UPDATE actor_tokens SET revoked = 1 WHERE node_id = :node'
        )->execute([':node' => $nodeId]);
    }

    public function all(): array
    {
        $rows = $this->database->connection()
            ->query('SELECT * FROM actor_tokens ORDER BY token_hash')
            ->fetchAll();
        $tokens = [];
        foreach ($rows as $row) {
            $tokens[] = new ActorToken(
                (string) $row['actor_id'],
                (string) $row['token_hash'],
                (string) $row['node_id'],
                new \DateTimeImmutable((string) $row['expires_at']),
                (int) $row['revoked'] === 1,
            );
        }
        return $tokens;
    }
}
