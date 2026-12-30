<?php

declare(strict_types=1);

/**
 * The builder of a push body that carries one visibility rule (MCT-0031, TOWER-7-DISCLOSURE-2).
 *
 * The smoke test of the re-setting uses it to push a newer rule for a subject that already has
 * one, so that the tower holds two rules for the same subject and the newest one wins.
 *
 * Only the boss and the top audit may set the visibility (spec 4.2 and 9.3), so the entry
 * carries the actor of the boss. The caller pushes it with the token of the boss.
 *
 *     php tools/make_visibility_rule_push.php <entry-id> <subject-type> <subject-value> <rule-value>
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

if ($argc !== 5) {
    fwrite(STDERR, "usage: php tools/make_visibility_rule_push.php <entry-id> <subject-type> <subject-value> <rule-value>\n");
    exit(2);
}

[, $entryId, $subjectType, $subjectValue, $ruleValue] = $argv;

$payload = [
    'subject' => ['type' => $subjectType, 'value' => $subjectValue],
    'value' => $ruleValue,
];

$body = [
    'entries' => [
        [
            'id' => $entryId,
            'kind' => 'visibility-rule',
            'actor_id' => 'actor:boss',
            'created_at' => '2026-12-16T00:00:00.000Z',
            'ticket_id' => null,
            'payload' => $payload,
            'sha256' => CanonicalJson::sha256($payload),
        ],
    ],
];

echo json_encode($body, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
