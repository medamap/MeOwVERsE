<?php

declare(strict_types=1);

/**
 * The builder of the seed of the smoke test of the disclosure levels (MCT-0030, TOWER-7).
 *
 * The script writes the setup of the smoke test as a JSON document, so that the smoke test may
 * push it into a throwaway tower the same way the other smoke tests push their setup.
 *
 * The tower of the smoke test holds a repository whose tree carries one node per level:
 *
 * - the domain `closed` is at `full_closed`: it shows the vitals only,
 * - the domain `progress` is at `progress_open`: it shows the vitals and the rates,
 * - the domain `summary` is at `summary_open`: it shows the lists, and it is what `public`
 *   means,
 * - the domain `full` is at `full_open`: an authenticated viewer sees the instruction of its
 *   ticket and the note of its milestone, and an anonymous viewer sees neither.
 *
 * The rule of the `summary` domain carries the legacy value `public`, so that the smoke test
 * also proves that `public` still means `summary_open`.
 *
 * The instruction and the note carry a marker string, so that the smoke test may grep the
 * anonymous HTML and the anonymous JSON for it and prove that it is nowhere.
 *
 *     php tools/build_front_levels_seed.php > tools/out/front-levels-setup.json
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

/** The domain of the root of the tree. */
const LEVELS_ROOT_DOMAIN = '018f4c30-0000-7a3e-9c55-2b8e1f0d3c61';
/** The domain at the level `full_closed`. */
const LEVELS_CLOSED_DOMAIN = '018f4c30-1111-7a3e-9c55-2b8e1f0d3c61';
/** The domain at the level `progress_open`. */
const LEVELS_PROGRESS_DOMAIN = '018f4c30-2222-7a3e-9c55-2b8e1f0d3c61';
/** The domain at the level `summary_open`. */
const LEVELS_SUMMARY_DOMAIN = '018f4c30-3333-7a3e-9c55-2b8e1f0d3c61';
/** The domain at the level `full_open`. */
const LEVELS_FULL_DOMAIN = '018f4c30-4444-7a3e-9c55-2b8e1f0d3c61';
/**
 * The domain of the ticket that is published again in a second entry.
 *
 * It is at `full_open`, so that the instruction of the ticket may be seen at all. The ticket is
 * registered without an instruction, and the smoke test re-publishes it in a second entry, with
 * the instruction (MCT-0034, TOWER-7-DISCLOSURE-3).
 */
const LEVELS_REPUBLISHED_DOMAIN = '018f4c30-8888-7a3e-9c55-2b8e1f0d3c61';

/**
 * The domain of the milestone and the ticket that are published again in a second entry.
 *
 * It is at `full_open`, so that the instruction of the ticket and the note of the milestone may
 * be seen at all. The milestone is registered without a note and the ticket with the state `new`,
 * and the smoke test publishes both again in a second entry (MCT-0035, TOWER-7-DISCLOSURE-4).
 */
const LEVELS_COLLAPSED_DOMAIN = '018f4c30-aaaa-7a3e-9c55-2b8e1f0d3c61';

/**
 * The domain of the ticket that carries no milestone (TOWER-8-UNASSIGNED).
 *
 * It is at `full_open`, so that the instruction of the ticket may be seen at all. The ticket is
 * registered WITHOUT a milestone key, the shape the production ledger has: the keys of the
 * payload are `domain_id`, `instruction`, `kind`, `labels`, `status` and `title`.
 */
const LEVELS_UNASSIGNED_DOMAIN = '018f4c30-bbbb-7a3e-9c55-2b8e1f0d3c61';

/** The slug of the milestone the unassigned ticket is bound to by the smoke test. */
const LEVELS_UNASSIGNED_MILESTONE = 'um1';

/** The slug of the milestone that is published again in a second entry. */
const LEVELS_COLLAPSED_MILESTONE = 'cm2';

/** The marker string of the instruction and of the note. The smoke test greps for it. */
const LEVELS_MARKER = 'LEVELMARKER-7b3f9c2a';

/**
 * Builds an entry of the seed.
 *
 * @param array<string, mixed> $payload The payload of the entry.
 */
function levelsEntry(string $id, string $kind, array $payload, ?string $ticketId, string $actorId, string $createdAt): array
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

$at = '2026-12-15T00:00:00.000Z';

$entries = [
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c01',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Levels',
            'domain_id' => LEVELS_ROOT_DOMAIN,
            'parent_domain_id' => null,
            'slug' => '',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c02',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Closed',
            'domain_id' => LEVELS_CLOSED_DOMAIN,
            'parent_domain_id' => LEVELS_ROOT_DOMAIN,
            'slug' => 'closed',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c03',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Progress',
            'domain_id' => LEVELS_PROGRESS_DOMAIN,
            'parent_domain_id' => LEVELS_ROOT_DOMAIN,
            'slug' => 'progress',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c04',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Summary',
            'domain_id' => LEVELS_SUMMARY_DOMAIN,
            'parent_domain_id' => LEVELS_ROOT_DOMAIN,
            'slug' => 'summary',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c05',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Full',
            'domain_id' => LEVELS_FULL_DOMAIN,
            'parent_domain_id' => LEVELS_ROOT_DOMAIN,
            'slug' => 'full',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    // The domain of the ticket that is published again in a second entry. It is at `full_open`, so
    // that the instruction of its ticket may be seen at all.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c20',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Republished',
            'domain_id' => LEVELS_REPUBLISHED_DOMAIN,
            'parent_domain_id' => LEVELS_ROOT_DOMAIN,
            'slug' => 'republished',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    // The milestone of the domain at `full_open`. It carries the progress note.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c06',
        'milestone',
        [
            'display_name' => 'Full milestone',
            'domain_id' => LEVELS_FULL_DOMAIN,
            'note' => 'The note of the milestone: ' . LEVELS_MARKER,
            'slug' => 'fm1',
            'title' => 'Full milestone',
        ],
        null,
        'actor:auditor:tetra',
        $at,
    ),
    // The milestone of the domain at `summary_open`.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c07',
        'milestone',
        [
            'display_name' => 'Summary milestone',
            'domain_id' => LEVELS_SUMMARY_DOMAIN,
            'slug' => 'sm1',
            'title' => 'Summary milestone',
        ],
        null,
        'actor:auditor:tetra',
        $at,
    ),
    // The ticket of the domain at `full_closed`.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c08',
        'ticket',
        [
            'domain_id' => LEVELS_CLOSED_DOMAIN,
            'instruction' => 'The instruction of the closed ticket: ' . LEVELS_MARKER,
            'kind' => 'implement',
            'labels' => ['closed'],
            'status' => 'new',
            'title' => 'The ticket of the closed domain',
        ],
        'LEVELS-0001',
        'actor:operator:kk',
        $at,
    ),
    // The ticket of the domain at `progress_open`.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c09',
        'ticket',
        [
            'domain_id' => LEVELS_PROGRESS_DOMAIN,
            'instruction' => 'The instruction of the progress ticket: ' . LEVELS_MARKER,
            'kind' => 'implement',
            'labels' => ['progress'],
            'status' => 'in_progress',
            'title' => 'The ticket of the progress domain',
        ],
        'LEVELS-0002',
        'actor:operator:kk',
        $at,
    ),
    // The ticket of the milestone of the domain at `summary_open`.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c0a',
        'ticket',
        [
            'domain_id' => LEVELS_SUMMARY_DOMAIN,
            'instruction' => 'The instruction of the summary ticket: ' . LEVELS_MARKER,
            'kind' => 'implement',
            'labels' => ['summary'],
            'milestone' => 'sm1',
            'status' => 'new',
            'title' => 'The ticket of the summary milestone',
        ],
        'LEVELS-0003',
        'actor:operator:kk',
        $at,
    ),
    // The ticket of the milestone of the domain at `full_open`.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c0b',
        'ticket',
        [
            'domain_id' => LEVELS_FULL_DOMAIN,
            'instruction' => 'The instruction of the full ticket: ' . LEVELS_MARKER,
            'kind' => 'implement',
            'labels' => ['full'],
            'milestone' => 'fm1',
            'status' => 'accepted',
            'title' => 'The ticket of the full milestone',
        ],
        'LEVELS-0004',
        'actor:operator:kk',
        $at,
    ),
    // The ticket that is published again in a second entry. It is registered here, without an
    // instruction: the smoke test re-publishes it in a second entry, with the instruction
    // (MCT-0034, TOWER-7-DISCLOSURE-3), and the page of the ticket must show it anyway.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c21',
        'ticket',
        [
            'domain_id' => LEVELS_REPUBLISHED_DOMAIN,
            'kind' => 'implement',
            'labels' => ['republished'],
            'status' => 'new',
            'title' => 'The ticket that was published again',
        ],
        'LEVELS-0008',
        'actor:operator:kk',
        $at,
    ),
    // The domain of the milestone and the ticket that are published again in a second entry. It
    // is at `full_open`, so that the instruction of the ticket and the note of the milestone may
    // be seen at all.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c30',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Collapsed',
            'domain_id' => LEVELS_COLLAPSED_DOMAIN,
            'parent_domain_id' => LEVELS_ROOT_DOMAIN,
            'slug' => 'collapsed',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    // The milestone of the collapsed domain. It is registered here, without a note: the smoke
    // test publishes it again in a second entry, with the note (MCT-0035, TOWER-7-DISCLOSURE-4),
    // and the page of the milestone must show it anyway.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c31',
        'milestone',
        [
            'display_name' => 'Collapsed milestone',
            'domain_id' => LEVELS_COLLAPSED_DOMAIN,
            'slug' => LEVELS_COLLAPSED_MILESTONE,
            'title' => 'Collapsed milestone',
        ],
        null,
        'actor:auditor:tetra',
        $at,
    ),
    // The ticket of the collapsed domain. It is registered here with the state `new` and without
    // an instruction: the smoke test publishes it again in a second entry, with the state
    // `accepted` and the instruction (MCT-0035, TOWER-7-DISCLOSURE-4).
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c32',
        'ticket',
        [
            'domain_id' => LEVELS_COLLAPSED_DOMAIN,
            'kind' => 'implement',
            'labels' => ['collapsed'],
            'status' => 'new',
            'title' => 'The ticket that was published again',
        ],
        'LEVELS-0009',
        'actor:operator:kk',
        $at,
    ),
    // The domain of the ticket that carries NO milestone. It is at `full_open`, so that the
    // instruction of the ticket may be seen at all (TOWER-8-UNASSIGNED).
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c40',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Unassigned',
            'domain_id' => LEVELS_UNASSIGNED_DOMAIN,
            'parent_domain_id' => LEVELS_ROOT_DOMAIN,
            'slug' => 'unassigned',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    // The milestone of the domain of the unassigned ticket. The ticket is bound to it by a later
    // entry, so the milestone list of the domain is empty until then.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c41',
        'milestone',
        [
            'display_name' => 'Unassigned milestone',
            'domain_id' => LEVELS_UNASSIGNED_DOMAIN,
            'slug' => LEVELS_UNASSIGNED_MILESTONE,
            'title' => 'Unassigned milestone',
        ],
        null,
        'actor:auditor:tetra',
        $at,
    ),
    // The ticket that carries NO milestone. The payload has NO `milestone` key at all: this is
    // the shape the production ledger has (the keys are `domain_id`, `instruction`, `kind`,
    // `labels`, `status` and `title`). The smoke test binds it to the milestone in a second
    // entry (TOWER-8-UNASSIGNED).
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c42',
        'ticket',
        [
            'domain_id' => LEVELS_UNASSIGNED_DOMAIN,
            'instruction' => 'The instruction of the unassigned ticket: ' . LEVELS_MARKER,
            'kind' => 'implement',
            'labels' => ['unassigned'],
            'status' => 'new',
            'title' => 'The ticket that carries no milestone',
        ],
        'LEVELS-0010',
        'actor:operator:kk',
        $at,
    ),
    // The rules. The domain of the summary level carries the legacy value `public`, so that the
    // smoke test proves that `public` still means `summary_open`.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c0c',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => LEVELS_CLOSED_DOMAIN],
            'value' => 'full_closed',
        ],
        null,
        'actor:boss',
        $at,
    ),
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c0d',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => LEVELS_PROGRESS_DOMAIN],
            'value' => 'progress_open',
        ],
        null,
        'actor:boss',
        $at,
    ),
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c0e',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => LEVELS_SUMMARY_DOMAIN],
            'value' => 'public',
        ],
        null,
        'actor:boss',
        $at,
    ),
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c0f',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => LEVELS_FULL_DOMAIN],
            'value' => 'full_open',
        ],
        null,
        'actor:boss',
        $at,
    ),
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c22',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => LEVELS_REPUBLISHED_DOMAIN],
            'value' => 'full_open',
        ],
        null,
        'actor:boss',
        $at,
    ),
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c33',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => LEVELS_COLLAPSED_DOMAIN],
            'value' => 'full_open',
        ],
        null,
        'actor:boss',
        $at,
    ),
    // The rule that puts the domain of the unassigned ticket at `full_open`.
    levelsEntry(
        '018f4c31-0000-7a3e-9c55-2b8e1f0d3c43',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => LEVELS_UNASSIGNED_DOMAIN],
            'value' => 'full_open',
        ],
        null,
        'actor:boss',
        $at,
    ),
];

echo json_encode(['entries' => $entries], JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
