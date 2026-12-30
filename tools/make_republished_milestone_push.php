<?php

declare(strict_types=1);

/**
 * The builder of a push body that re-publishes a milestone (MCT-0035, TOWER-7-DISCLOSURE-4).
 *
 * The smoke test of the disclosure levels uses it to publish a milestone that already exists, in a
 * second entry. The tower holds two entries of the milestone then: the entry that registered it
 * and the entry that re-publishes it. The note of a milestone is the note of the newest entry that
 * carries one, the same way the state of a ticket is read, so the page of the milestone shows the
 * note that came last.
 *
 * The shape is the one of the production ledger: the re-publish carries the whole state of the
 * milestone plus the note. The node publishes it with `kk tower hold milestone`.
 *
 *     php tools/make_republished_milestone_push.php <entry-id> <domain-id> <slug> <note>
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
        "usage: php tools/make_republished_milestone_push.php <entry-id> <domain-id> <slug> <note>\n"
    );
    exit(2);
}

[, $entryId, $domainId, $slug, $note] = $argv;

// The re-publish carries the whole state of the milestone plus the note.
$payload = [
    'display_name' => 'Collapsed milestone',
    'domain_id' => $domainId,
    'note' => $note,
    'slug' => $slug,
    'title' => 'Collapsed milestone',
];

$body = [
    'entries' => [
        [
            'id' => $entryId,
            'kind' => 'milestone',
            'actor_id' => 'actor:auditor:tetra',
            'created_at' => '2026-12-16T00:00:00.000Z',
            'ticket_id' => null,
            'payload' => $payload,
            'sha256' => CanonicalJson::sha256($payload),
        ],
    ],
];

echo json_encode($body, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
