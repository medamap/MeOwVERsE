#!/usr/bin/env php
<?php

declare(strict_types=1);

/**
 * The replay of a differential ledger patch (MCT-0026, TOWER-5, deliverable 3).
 *
 * The script is the helper of tools/tower_backup.sh. It reads a differential patch (the JSON lines
 * the diff subcommand writes) and replays its entries into a target database, in watermark order.
 *
 * The replay goes through the tower's own code: the entries are appended with
 * SqliteLedgerRepository::append(), which is the very operation the tower uses when it accepts a
 * push. The watermark of an entry is therefore not copied by hand: the tower assigns it, and the
 * assignment reproduces the watermark of the original run, because the counter of the repository is
 * rolled back to the value it had before the patch was taken and the entries are appended in
 * watermark order.
 *
 * Because the append is the operation of the tower, the derived tables of the ledger (the names,
 * the nodes of the domains, the domains of the tickets, the visibility rules and the versions of
 * the tickets) are rebuilt by the tower and not by a copy of the rules of the tower.
 *
 *     php tools/tower_backup_replay.php <target-db> <diff-file>
 *
 * The script is framework free and runs on PHP 8.3.
 */

use MeOwVERsE\TowerPhp\Bootstrap\Autoloader;
use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\SqliteLedgerRepository;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\SqliteRepositoryRegistry;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\TowerDatabase;
use MeOwVERsE\TowerPhp\Infrastructure\Time\SystemClock;

if (PHP_SAPI !== 'cli') {
    fwrite(STDERR, "The replay is a command line tool.\n");
    exit(2);
}

$repositoryRoot = dirname(__DIR__);

require_once $repositoryRoot . '/src/TowerPhp/Bootstrap/Autoloader.php';

(new Autoloader($repositoryRoot . '/src/TowerPhp'))->register();

/**
 * The replay of a patch into a database.
 */
final class LedgerReplay
{
    public function __construct(private readonly TowerDatabase $database)
    {
    }

    /**
     * Replays the patch into the database.
     *
     * @param string $diffPath The path of the patch.
     *
     * @return array{repositories: int, entries: int} What was replayed.
     */
    public function replay(string $diffPath): array
    {
        $header = null;
        $entries = [];

        $handle = fopen($diffPath, 'rb');
        if ($handle === false) {
            throw new RuntimeException('The patch could not be read: ' . $diffPath);
        }
        try {
            $lineNumber = 0;
            while (($line = fgets($handle)) !== false) {
                $lineNumber++;
                $line = trim($line);
                if ($line === '') {
                    continue;
                }
                $decoded = json_decode($line, true);
                if (!is_array($decoded)) {
                    throw new RuntimeException(
                        'The patch is not JSON lines: line ' . $lineNumber . ' of ' . $diffPath . '.'
                    );
                }
                $type = $decoded['type'] ?? '';
                if ($type === 'diff-header') {
                    $header = $decoded;
                    continue;
                }
                if ($type !== 'entry') {
                    throw new RuntimeException(
                        'The patch holds an unknown line type at line ' . $lineNumber . '.'
                    );
                }
                $entries[] = $decoded;
            }
        } finally {
            fclose($handle);
        }

        if ($header === null) {
            throw new RuntimeException('The patch holds no header: ' . $diffPath . '.');
        }

        $repositories = $header['repositories'] ?? [];
        if (!is_array($repositories)) {
            throw new RuntimeException('The header of the patch holds no repositories.');
        }

        // The entries are replayed in watermark order, per repository. The order of the appends is
        // the order the tower saw them in, so the derived tables are rebuilt the same way.
        usort($entries, static function (array $left, array $right): int {
            $byRepository = strcmp((string) $left['repository'], (string) $right['repository']);
            if ($byRepository !== 0) {
                return $byRepository;
            }
            return (int) $left['watermark'] <=> (int) $right['watermark'];
        });

        $registry = new SqliteRepositoryRegistry($this->database, new SystemClock());
        $connection = $this->database->connection();
        $replayed = 0;

        foreach ($entries as $record) {
            $name = (string) $record['repository'];
            $repository = $registry->open($name);
            $entry = self::toEntry($record);
            $expected = (int) $record['watermark'];

            // An entry that the target already holds is not appended again. The replay is
            // idempotent: a patch that overlaps the full backup changes nothing. An entry that
            // the target holds under a different watermark is a conflict, and the replay refuses
            // it instead of overwriting the ledger.
            $existing = $repository->findById($entry->id);
            if ($existing !== null) {
                if ((int) $existing->watermark !== $expected) {
                    throw new RuntimeException(
                        'The target database already holds the entry ' . $entry->id
                            . ' under the watermark ' . $existing->watermark
                            . ', and the patch expects the watermark ' . $expected . '.'
                    );
                }
                $this->raiseCounter($connection, $name, $expected);
                $replayed++;
                continue;
            }

            // The counter of the repository is moved to the watermark the entry must get, and the
            // append of the tower assigns it. The counter is therefore not copied by hand: the
            // tower assigns the watermark, exactly as it did in the original run.
            //
            // The counter of the repository must stand exactly at the watermark that precedes
            // the entry. A patch whose watermarks are not the continuation of the ledger of the
            // target is refused: the tower never leaves a gap in the watermarks of a repository,
            // so a gap means that the patch and the target do not belong to the same history.
            $current = $this->counterOf($connection, $name);
            if ($current !== $expected - 1) {
                throw new RuntimeException(
                    'The watermark of the entry ' . $entry->id . ' of the repository ' . $name
                        . ' is ' . $expected . ', and the ledger of the target stands at '
                        . $current . '. The patch and the target do not continue each other.'
                );
            }
            $accepted = $repository->append($entry);

            if ((int) $accepted->watermark !== $expected) {
                throw new RuntimeException(
                    'The replay assigned the watermark ' . $accepted->watermark
                        . ' to the entry ' . $entry->id . ', and the patch expects ' . $expected . '.'
                );
            }
            $replayed++;
        }

        // The counter of every repository ends at the watermark of its newest entry.
        foreach ($repositories as $name => $state) {
            $base = is_array($state) ? (int) ($state['base_head_watermark'] ?? 0) : 0;
            $this->raiseCounter($connection, (string) $name, $base);
        }

        return ['repositories' => count($repositories), 'entries' => $replayed];
    }

    /**
     * Moves the counter of a repository forward, never backward.
     *
     * @param \PDO $connection The connection to the database.
     * @param string $name The name of the repository.
     * @param int $watermark The watermark the counter moves to.
     */
    private function raiseCounter(\PDO $connection, string $name, int $watermark): void
    {
        $statement = $connection->prepare(
            'UPDATE repositories SET head_watermark = :watermark
              WHERE name = :name AND head_watermark < :watermark'
        );
        $statement->execute([':watermark' => $watermark, ':name' => $name]);
    }

    /**
     * The watermark the counter of a repository stands at.
     *
     * @param \PDO $connection The connection to the database.
     * @param string $name The name of the repository.
     */
    private function counterOf(\PDO $connection, string $name): int
    {
        $statement = $connection->prepare(
            'SELECT head_watermark FROM repositories WHERE name = :name'
        );
        $statement->execute([':name' => $name]);
        $value = $statement->fetchColumn();
        return $value === false ? 0 : (int) $value;
    }

    /**
     * Reads an entry out of a line of the patch.
     *
     * @param array<string, mixed> $record The line of the patch.
     */
    private static function toEntry(array $record): Entry
    {
        $payload = $record['payload'] ?? [];
        if (!is_array($payload)) {
            throw new RuntimeException('The payload of an entry of the patch is not a JSON object.');
        }
        $ticketId = $record['ticket_id'] ?? null;
        $actorId = $record['actor_id'] ?? null;
        $createdAt = $record['created_at'] ?? null;

        return new Entry(
            (string) $record['id'],
            (string) $record['kind'],
            is_string($ticketId) ? $ticketId : null,
            is_string($actorId) ? $actorId : null,
            is_string($createdAt) ? $createdAt : null,
            $payload,
            (string) $record['sha256'],
        );
    }
}

$arguments = array_slice($argv, 1);
if (count($arguments) !== 2) {
    fwrite(STDERR, "Usage: php tools/tower_backup_replay.php <target-db> <diff-file>\n");
    exit(2);
}

[$targetPath, $diffPath] = $arguments;

try {
    $database = new TowerDatabase($targetPath);
    $replay = new LedgerReplay($database);
    $outcome = $replay->replay($diffPath);
    printf(
        "replayed %d entries into %d repositories\n",
        $outcome['entries'],
        $outcome['repositories']
    );
} catch (Throwable $failure) {
    fwrite(STDERR, 'The replay failed: ' . $failure->getMessage() . "\n");
    exit(1);
}

exit(0);
