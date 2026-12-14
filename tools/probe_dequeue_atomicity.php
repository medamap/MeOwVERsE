<?php

declare(strict_types=1);

/**
 * The atomicity probe of the select-and-lease of a work item.
 *
 * The probe opens the ledger of one repository from several processes at the same time and lets
 * them claim the work items of the queue at the same time. Every work item must be claimed
 * exactly once and every claim must carry its own claim epoch: a tower that reads the candidate
 * and writes the lease in two steps would hand the same work item to two processes.
 *
 * The probe is a development tool. It is not part of the tower and it is not part of the
 * conformance suite.
 *
 * Usage:
 *     php tools/probe_dequeue_atomicity.php <repository> <workers> <items>
 */

$root = dirname(__DIR__);
require_once $root . '/src/TowerPhp/Bootstrap/Autoloader.php';

use MeOwVERsE\TowerPhp\Bootstrap\Autoloader;
use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;
use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Scope\Lease;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\SqliteLedgerRepository;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\SqliteRepositoryRegistry;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\TowerDatabase;
use MeOwVERsE\TowerPhp\Infrastructure\Time\SystemClock;

$autoloader = new Autoloader($root . '/src/TowerPhp');
$autoloader->register();

$repositoryName = $argv[1] ?? 'atomicity';
$workers = (int) ($argv[2] ?? 8);
$items = (int) ($argv[3] ?? 8);
$databasePath = getenv('TOWER_DATABASE_PATH') ?: ($root . '/data/tower-atomicity.sqlite');

// The child process claims one work item and reports what it claimed.
if (in_array('--child', $argv, true)) {
    $database = new TowerDatabase($databasePath);
    $clock = new SystemClock();
    $registry = new SqliteRepositoryRegistry($database, $clock);
    $repository = $registry->open($repositoryName);

    $claimed = $repository->claimOldestCandidate(
        static function (Entry $candidate, int $epoch): Entry {
            $payload = ['claim_epoch' => $epoch, 'queue_item_id' => $candidate->id];
            // The identity of a claim entry is its own id, and it must be unique.
            $bytes = random_bytes(16);
            $bytes[6] = chr((ord($bytes[6]) & 0x0f) | 0x70);
            $bytes[8] = chr((ord($bytes[8]) & 0x3f) | 0x80);
            $hex = bin2hex($bytes);
            return new Entry(
                sprintf(
                    '%s-%s-%s-%s-%s',
                    substr($hex, 0, 8),
                    substr($hex, 8, 4),
                    substr($hex, 12, 4),
                    substr($hex, 16, 4),
                    substr($hex, 20, 12)
                ),
                EntryKind::CLAIM,
                $candidate->ticketId,
                'actor:worker:probe',
                '2026-12-14T00:00:00.000Z',
                $payload,
                CanonicalJson::sha256($payload),
            );
        },
        static fn (Entry $item): bool => true,
    );

    if ($claimed !== null) {
        [$candidate, $lease, ] = $claimed;
        echo $candidate->id . ' ' . $lease->claimEpoch . "\n";
    }
    exit(0);
}

$database = new TowerDatabase($databasePath);
$clock = new SystemClock();
$registry = new SqliteRepositoryRegistry($database, $clock);
$repository = $registry->open($repositoryName);

// The work items of the queue. They are appended once, by the process that starts the probe.
if ($database->connection()->query(
    "SELECT COUNT(*) FROM entries WHERE repository = '{$repositoryName}' AND kind = 'queue-item'"
)->fetchColumn() === 0) {
    for ($index = 1; $index <= $items; $index++) {
        $payload = ['target_role' => 'worker'];
        $repository->append(new Entry(
            sprintf('018f4c6c-1000-7a3e-9c55-2b8e1f0d6%04d', $index),
            EntryKind::QUEUE_ITEM,
            null,
            'actor:operator:kk',
            '2026-12-14T00:00:00.000Z',
            $payload,
            CanonicalJson::sha256($payload),
        ));
    }
}

$directory = sys_get_temp_dir() . '/tower-atomicity-' . getmypid();
@mkdir($directory, 0700, true);

$processes = [];
for ($worker = 0; $worker < $workers; $worker++) {
    $command = sprintf(
        '%s %s %s %s %s %s',
        escapeshellarg(PHP_BINARY),
        escapeshellarg(__FILE__),
        escapeshellarg($repositoryName),
        escapeshellarg((string) $workers),
        escapeshellarg((string) $items),
        escapeshellarg($databasePath)
    );
    $process = proc_open(
        $command . ' --child ' . escapeshellarg((string) $worker),
        [1 => ['pipe', 'w'], 2 => ['pipe', 'w']],
        $pipes
    );
    if (!is_resource($process)) {
        fwrite(STDERR, "The worker process could not be started.\n");
        exit(2);
    }
    $processes[] = [$process, $pipes];
}

// The parent process waits for the workers and collects what they claimed.
$claimed = [];
foreach ($processes as [$process, $pipes]) {
    $output = stream_get_contents($pipes[1]);
    $errors = stream_get_contents($pipes[2]);
    fclose($pipes[1]);
    fclose($pipes[2]);
    proc_close($process);
    if (trim((string) $errors) !== '') {
        fwrite(STDERR, (string) $errors);
    }
    foreach (array_filter(explode("\n", trim((string) $output))) as $line) {
        $claimed[] = $line;
    }
}

$itemsClaimed = [];
$epochs = [];
foreach ($claimed as $line) {
    [$itemId, $epoch] = explode(' ', $line);
    $itemsClaimed[] = $itemId;
    $epochs[] = $epoch;
}

$duplicateItems = array_diff_assoc($itemsClaimed, array_unique($itemsClaimed));
$duplicateEpochs = array_diff_assoc($epochs, array_unique($epochs));

printf("claims: %d\n", count($itemsClaimed));
printf("distinct work items: %d (expected %d)\n", count(array_unique($itemsClaimed)), $items);
printf("distinct claim epochs: %d (expected %d)\n", count(array_unique($epochs)), count($epochs));

$ok = count(array_unique($itemsClaimed)) === $items && count($duplicateEpochs) === 0;
if (!$ok) {
    printf("DUPLICATE WORK ITEM: %s\n", implode(', ', $duplicateItems));
    printf("DUPLICATE CLAIM EPOCH: %s\n", implode(', ', $duplicateEpochs));
    printf("the select-and-lease is not atomic.\n");
    exit(1);
}
printf("the select-and-lease is atomic: no work item was claimed twice and no epoch was reused.\n");
exit(0);
