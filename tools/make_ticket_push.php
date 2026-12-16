<?php

declare(strict_types=1);

/**
 * The builder of a push body that publishes a new ticket (TOWER-10-FRONT-CACHE).
 *
 * The smoke test of the cache of the front uses it to publish a ticket into a warm cache, so that
 * it can show that the answer after the push holds the new entry and not the cached one.
 *
 * The sha256 of the entry is computed out of the canonical form of the payload, the way the tower
 * computes it, so that the entry is accepted.
 *
 *     php tools/make_ticket_push.php <entry-id> <ticket-id> <domain-id> <milestone> <title> [status]
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

if ($argc !== 6 && $argc !== 7) {
    fwrite(
        STDERR,
        "usage: php tools/make_ticket_push.php <entry-id> <ticket-id> <domain-id> <milestone> <title> [status]\n"
    );
    exit(2);
}

[, $entryId, $ticketId, $domainId, $milestone, $title] = $argv;
$status = $argc === 7 ? $argv[6] : 'new';

$payload = [
    'domain_id' => $domainId,
    'kind' => 'implement',
    'labels' => ['cache-test'],
    'milestone' => $milestone,
    'status' => $status,
    'title' => $title,
];

$body = [
    'entries' => [
        [
            'id' => $entryId,
            'kind' => 'ticket',
            'actor_id' => 'actor:operator:kk',
            'created_at' => '2026-12-16T00:00:00.000Z',
            'ticket_id' => $ticketId,
            'payload' => $payload,
            'sha256' => CanonicalJson::sha256($payload),
        ],
    ],
];

echo json_encode($body, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
