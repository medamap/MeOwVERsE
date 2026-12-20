<?php

declare(strict_types=1);

/**
 * The builder of the seed of the smoke test of the badges of the tickets (MCT-0041, TOWER-M2-5).
 *
 * The script writes the setup of the smoke test as a JSON document, so that the smoke test may
 * push it into a throwaway tower the same way the other front smoke tests push their seed.
 *
 * The tower of the smoke test holds:
 *
 * - a domain and a milestone, so that the tickets have a place and a list,
 * - the ticket `BADGES-0001`, whose newest entry carries the `operator`, the `report` and the
 *   `verdicts`: all the five roles are filled,
 * - the ticket `BADGES-0002`, whose newest entry carries none of them: the four roles that come
 *   from the payload are left unset (the backward compatibility of the design 6.2),
 * - the ticket `BADGES-0003`, whose creator is the same actor as its top auditor: the actor holds
 *   two roles, and the two roles have two badges (the design 6.4),
 * - the actor profiles of the actors of the tickets, so that the badges carry the name and the
 *   icon of their actor.
 *
 * The sha256 of every entry is computed with the canonical form of the tower itself, so that the
 * entries are accepted exactly as the entries of the conformance fixture are.
 *
 * The identification of the icon of the actor is an argument of the script: the icon is uploaded
 * before the seed is built, because the identification of an icon is the hash of its bytes. When
 * no identification is named, the actor carries no icon.
 *
 *     php tools/build_front_ticket_badges_seed.php [icon_id] > tools/out/front-ticket-badges-setup.json
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

/** The domain of the root of the tree. */
const ROOT_DOMAIN = '018f4c60-0000-7a3e-9c55-2b8e1f0d3a61';
/** The domain of the milestone. */
const WORK_DOMAIN = '018f4c60-1111-7a3e-9c55-2b8e1f0d3a61';

/**
 * Builds an entry of the seed.
 *
 * @param array<string, mixed> $payload The payload of the entry.
 */
function entry(string $id, string $kind, array $payload, ?string $ticketId, string $actorId, string $createdAt): array
{
    return [
        'id' => $id,
        'kind' => $kind,
        'actor_id' => $actorId,
        'created_at' => $createdAt,
        'ticket_id' => $ticketId,
        'payload' => $payload,
        'sha256' => CanonicalJson::sha256($payload),
    ];
}

$at = '2026-12-20T00:00:00.000Z';
$later = '2026-12-20T01:00:00.000Z';

// The identification of the icon of the actor that has one. It is the argument of the script, and
// it is empty when the script is run without one.
$iconId = $argv[1] ?? '';
if ($iconId !== '' && preg_match('/^[0-9a-f]{16}$/', $iconId) !== 1) {
    fwrite(STDERR, "the identification of an icon is 16 hex digits.\n");
    exit(1);
}

$creator = 'actor:delegate-1:creator';
$operator = 'actor:delegate-1:operator';
$worker = 'actor:delegate-1:worker';
$auditor = 'actor:delegate-1:auditor';
$topAuditor = 'actor:delegate-1:chief';

$entries = [
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d5001',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Front',
            'domain_id' => ROOT_DOMAIN,
            'parent_domain_id' => null,
            'slug' => '',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d5002',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Work',
            'domain_id' => WORK_DOMAIN,
            'parent_domain_id' => ROOT_DOMAIN,
            'slug' => 'work',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d5003',
        'milestone',
        [
            'display_name' => 'Badges',
            'domain_id' => WORK_DOMAIN,
            'slug' => 'badges',
            'title' => 'Badges',
        ],
        null,
        'actor:boss',
        $at,
    ),
    // The ticket whose five roles are all filled. Its newest entry carries the operator, the
    // report and the verdicts.
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d5004',
        'ticket',
        [
            'domain_id' => WORK_DOMAIN,
            'kind' => 'implement',
            'labels' => ['feature-a'],
            'milestone' => 'badges',
            'status' => 'new',
            'title' => 'The ticket with every role',
        ],
        'BADGES-0001',
        $creator,
        $at,
    ),
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d5005',
        'ticket',
        [
            'domain_id' => WORK_DOMAIN,
            'kind' => 'implement',
            'labels' => ['feature-a'],
            'milestone' => 'badges',
            'operator' => $operator,
            'report' => [
                'actor' => $worker,
                'seq' => 1,
                'submitted_at' => $later,
            ],
            'verdicts' => [
                [
                    'stage' => 'stage1',
                    'decision' => 'accept',
                    'actor' => $auditor,
                    'decided_at' => $later,
                ],
                [
                    'stage' => 'final_audit',
                    'decision' => 'accept',
                    'actor' => $topAuditor,
                    'decided_at' => $later,
                ],
            ],
            'status' => 'in_review',
            'title' => 'The ticket with every role',
        ],
        'BADGES-0001',
        $creator,
        $later,
    ),
    // The ticket whose payload carries none of the extensions: the four roles that come from the
    // payload are left unset.
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d5006',
        'ticket',
        [
            'domain_id' => WORK_DOMAIN,
            'kind' => 'implement',
            'labels' => ['feature-b'],
            'milestone' => 'badges',
            'status' => 'new',
            'title' => 'The ticket without the extensions',
        ],
        'BADGES-0002',
        $creator,
        $at,
    ),
    // The ticket whose creator is the same actor as its top auditor.
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d5007',
        'ticket',
        [
            'domain_id' => WORK_DOMAIN,
            'kind' => 'implement',
            'labels' => ['feature-c'],
            'milestone' => 'badges',
            'operator' => $operator,
            'verdicts' => [
                [
                    'stage' => 'final_audit',
                    'decision' => 'accept',
                    'actor' => $creator,
                    'decided_at' => $later,
                ],
            ],
            'status' => 'accepted',
            'title' => 'The ticket of the actor that holds two roles',
        ],
        'BADGES-0003',
        $creator,
        $later,
    ),
    // The rule that publishes the tree, so that the pages of the tickets answer.
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d5008',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => ROOT_DOMAIN],
            'value' => 'full_open',
        ],
        null,
        'actor:boss',
        $at,
    ),
    // The profiles of the actors of the tickets. The chief carries an icon, the others carry none.
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d5009',
        'actor-profile',
        [
            'namespace' => 'delegate-1',
            'actor_id' => 'creator',
            'display_name' => 'Creator',
            'bio' => '',
            'icon_id' => null,
            'kind' => 'worker',
            'owner_user_id' => 'user:delegate-1',
        ],
        null,
        $creator,
        $at,
    ),
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d500a',
        'actor-profile',
        [
            'namespace' => 'delegate-1',
            'actor_id' => 'operator',
            'display_name' => 'Operator',
            'bio' => '',
            'icon_id' => null,
            'kind' => 'operator',
            'owner_user_id' => 'user:delegate-1',
        ],
        null,
        $operator,
        $at,
    ),
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d500b',
        'actor-profile',
        [
            'namespace' => 'delegate-1',
            'actor_id' => 'worker',
            'display_name' => 'Worker',
            'bio' => '',
            'icon_id' => null,
            'kind' => 'worker',
            'owner_user_id' => 'user:delegate-1',
        ],
        null,
        $worker,
        $at,
    ),
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d500c',
        'actor-profile',
        [
            'namespace' => 'delegate-1',
            'actor_id' => 'auditor',
            'display_name' => 'Auditor',
            'bio' => '',
            'icon_id' => null,
            'kind' => 'auditor',
            'owner_user_id' => 'user:delegate-1',
        ],
        null,
        $auditor,
        $at,
    ),
    entry(
        '018f4c61-0000-7a3e-9c55-2b8e1f0d500d',
        'actor-profile',
        [
            'namespace' => 'delegate-1',
            'actor_id' => 'chief',
            'display_name' => 'Chief',
            'bio' => '',
            'icon_id' => $iconId === '' ? null : $iconId,
            'kind' => 'top-auditor',
            'owner_user_id' => 'user:delegate-1',
        ],
        null,
        $topAuditor,
        $at,
    ),
];

echo json_encode(['entries' => $entries], JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
