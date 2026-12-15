#!/usr/bin/env php
<?php

declare(strict_types=1);

/**
 * The builder of a push body that binds a milestone-less ticket to a milestone.
 *
 * The smoke test of the disclosure levels uses it to publish a ticket that carries no milestone
 * again, in a second entry. The second entry DOES carry a milestone, so the ticket leaves the
 * section of the unassigned tickets, and its canonical address becomes the milestone one
 * (TOWER-8-UNASSIGNED).
 *
 * The binding of a ticket is read through the identity aggregation (MCT-0035): the milestone of a
 * ticket is the value of the newest entry of the ticket that CARRIES a milestone. An entry
 * without the key does not clear an earlier binding, and an entry that carries one wins over the
 * entries before it.
 *
 *     php tools/make_bound_ticket_push.php <entry-id> <ticket-id> <domain-id> <milestone-slug>
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

if ($argc !== 5) {
    fwrite(
        STDERR,
        "usage: php tools/make_bound_ticket_push.php <entry-id> <ticket-id> <domain-id> <milestone-slug>\n"
    );
    exit(2);
}

[, $entryId, $ticketId, $domainId, $milestoneSlug] = $argv;

// The second entry of the ticket. It carries the whole state of the ticket plus the milestone,
// which is what binds the ticket to the milestone.
$payload = [
    'domain_id' => $domainId,
    'instruction' => 'The instruction of the bound ticket: LEVELMARKER-7b3f9c2a',
    'kind' => 'implement',
    'labels' => ['unassigned'],
    'milestone' => $milestoneSlug,
    'status' => 'new',
    'title' => 'The ticket that carries no milestone',
];

$body = [
    'entries' => [
        [
            'id' => $entryId,
            'kind' => 'ticket',
            'actor_id' => 'actor:operator:kk',
            'created_at' => '2026-12-16T00:02:00.000Z',
            'ticket_id' => $ticketId,
            'payload' => $payload,
            'sha256' => CanonicalJson::sha256($payload),
        ],
    ],
];

echo json_encode($body, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
