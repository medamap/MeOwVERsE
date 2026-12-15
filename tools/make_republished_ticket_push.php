<?php

declare(strict_types=1);

/**
 * The builder of a push body that re-publishes a ticket (MCT-0034, TOWER-7-DISCLOSURE-3).
 *
 * The smoke test of the disclosure levels uses it to publish a ticket that already exists, in a
 * second entry. The tower holds two entries of the ticket then: the entry that registered it and
 * the entry that re-publishes it. The instruction of a ticket is the one of the newest entry
 * that carries one, the same way the state is read, so the page of the ticket shows the
 * instruction that came last.
 *
 * The shape is the one of the production ledger: the measurement of 2026-12-16 found the entry of
 * TEM-0407 at watermark 866 to be of the kind `ticket`, whose payload carries the whole state of
 * the ticket plus the instruction (`domain_id`, `kind`, `status`, `title`, `labels`,
 * `instruction`). The node publishes it with `kk tower hold ticket`. The re-publish carries **no**
 * milestone key, so the milestone of the ticket still resolves from the entry that registered it.
 *
 *     php tools/make_republished_ticket_push.php <entry-id> <ticket-id> <domain-id> <instruction>
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

if ($argc !== 5 && $argc !== 6) {
    fwrite(
        STDERR,
        "usage: php tools/make_republished_ticket_push.php <entry-id> <ticket-id> <domain-id> <instruction> [status]\n"
    );
    exit(2);
}

[, $entryId, $ticketId, $domainId, $instruction] = $argv;
// The state the re-publish carries. The production re-publish kept the state of the ticket, so
// the default is the state the ticket already has. A re-publish may also move the ticket to
// another state (TOWER-7-DISCLOSURE-4): the state of a ticket is the state of the newest entry
// that carries one, so the re-publish wins.
$status = $argc === 6 ? $argv[5] : 'new';

// The re-publish carries the whole state of the ticket plus the instruction. The milestone key
// is absent, exactly as the production re-publish omitted it.
$payload = [
    'domain_id' => $domainId,
    'instruction' => $instruction,
    'kind' => 'implement',
    'labels' => ['republished'],
    'status' => $status,
    'title' => 'The ticket that was published again',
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
