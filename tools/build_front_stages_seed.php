<?php

declare(strict_types=1);

/**
 * The builder of the seed of the smoke test of the disclosure stages (TOWER-11-DISCLOSURE-STAGES).
 *
 * The script writes the setup of the smoke test as a JSON document, so that the smoke test may
 * push it into a throwaway tower the same way the other smoke tests push their setup.
 *
 * The tower of the smoke test holds one repository whose tree carries four domains:
 *
 * - the domain `open` is at `full_open`: it is the rule that lets everything through, so that
 *   the cap of the stage of the account is the only thing that cuts the view,
 * - the domain `closed` is at `full_closed`: the stage 3 does not lift it,
 * - the domain `hidden` is at `private`: no stage opens it,
 * - the domain `rates` is at `full_open` too, and it holds the milestone `sm1` with two tickets,
 *   so that the stage 2 has a rate of a milestone to see.
 *
 * The instruction of the ticket and the note of the milestone carry a marker string, so that the
 * smoke test may grep for it and prove that the stage that may not see them sees neither.
 *
 *     php tools/build_front_stages_seed.php > tools/out/front-stages-setup.json
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

/** The domain of the root of the tree. */
const STAGES_ROOT_DOMAIN = '018f4c70-0000-7a3e-9c55-2b8e1f0d3c61';
/** The domain at the level `full_open`. */
const STAGES_OPEN_DOMAIN = '018f4c70-1111-7a3e-9c55-2b8e1f0d3c61';
/** The domain at the level `full_closed`. */
const STAGES_CLOSED_DOMAIN = '018f4c70-2222-7a3e-9c55-2b8e1f0d3c61';
/** The domain at the level `private`. */
const STAGES_HIDDEN_DOMAIN = '018f4c70-3333-7a3e-9c55-2b8e1f0d3c61';
/** The domain that holds the milestone with two tickets. */
const STAGES_RATES_DOMAIN = '018f4c70-4444-7a3e-9c55-2b8e1f0d3c61';

/** The slug of the milestone of the domain of the rates. */
const STAGES_MILESTONE = 'sm1';

/** The marker string of the instruction and of the note. The smoke test greps for it. */
const STAGES_MARKER = 'STAGEMARKER-4d1e7a90';

/**
 * Builds an entry of the seed.
 *
 * @param array<string, mixed> $payload The payload of the entry.
 */
function stagesEntry(string $id, string $kind, array $payload, ?string $ticketId, string $actorId, string $createdAt): array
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

/**
 * Builds a domain entry of the seed.
 *
 * @param array<string, mixed> $payload The payload of the entry.
 */
function stagesDomain(string $id, string $domainId, ?string $parentDomainId, string $slug, string $displayName): array
{
    return stagesEntry(
        $id,
        'domain',
        [
            'authority_repository' => 'stages.mewmew',
            'display_name' => $displayName,
            'domain_id' => $domainId,
            'parent_domain_id' => $parentDomainId,
            'slug' => $slug,
            'state' => 'active',
        ],
        null,
        'actor:boss',
        '2026-12-16T00:00:00.000Z',
    );
}

$entries = [
    stagesDomain(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c01',
        STAGES_ROOT_DOMAIN,
        null,
        '',
        'Stages',
    ),
    stagesDomain(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c02',
        STAGES_OPEN_DOMAIN,
        STAGES_ROOT_DOMAIN,
        'open',
        'Open',
    ),
    stagesDomain(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c03',
        STAGES_CLOSED_DOMAIN,
        STAGES_ROOT_DOMAIN,
        'closed',
        'Closed',
    ),
    stagesDomain(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c04',
        STAGES_HIDDEN_DOMAIN,
        STAGES_ROOT_DOMAIN,
        'hidden',
        'Hidden',
    ),
    stagesDomain(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c05',
        STAGES_RATES_DOMAIN,
        STAGES_ROOT_DOMAIN,
        'rates',
        'Rates',
    ),
    // The milestone of the domain of the rates. It carries the note.
    stagesEntry(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c06',
        'milestone',
        [
            'display_name' => 'Rates milestone',
            'domain_id' => STAGES_RATES_DOMAIN,
            'note' => 'The note of the milestone: ' . STAGES_MARKER,
            'slug' => STAGES_MILESTONE,
            'title' => 'Rates milestone',
        ],
        null,
        'actor:auditor:tetra',
        '2026-12-16T00:00:00.000Z',
    ),
    // The accepted ticket of the milestone: the rate of the milestone is one of two.
    stagesEntry(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c07',
        'ticket',
        [
            'domain_id' => STAGES_RATES_DOMAIN,
            'instruction' => 'The instruction of the accepted ticket: ' . STAGES_MARKER,
            'kind' => 'implement',
            'labels' => ['rates'],
            'milestone' => STAGES_MILESTONE,
            'status' => 'accepted',
            'title' => 'The accepted ticket',
        ],
        'STAGES-0001',
        'actor:operator:kk',
        '2026-12-16T00:00:00.000Z',
    ),
    // The ticket that is not accepted: the rate of the milestone is one of two.
    stagesEntry(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c08',
        'ticket',
        [
            'domain_id' => STAGES_RATES_DOMAIN,
            'instruction' => 'The instruction of the new ticket: ' . STAGES_MARKER,
            'kind' => 'implement',
            'labels' => ['rates'],
            'milestone' => STAGES_MILESTONE,
            'status' => 'new',
            'title' => 'The new ticket',
        ],
        'STAGES-0002',
        'actor:operator:kk',
        '2026-12-16T00:00:00.000Z',
    ),
    // The milestone of the domain at `private`. It is there so that the address of a milestone of
    // a private node may be asked for: the answer must be a 404, and not the page of the
    // milestone (TOWER-11-DISCLOSURE-STAGES design 4.4).
    stagesEntry(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c0d',
        'milestone',
        [
            'display_name' => 'Hidden milestone',
            'domain_id' => STAGES_HIDDEN_DOMAIN,
            'slug' => 'hm1',
            'title' => 'Hidden milestone',
        ],
        null,
        'actor:auditor:tetra',
        '2026-12-16T00:00:00.000Z',
    ),
    // The rules.
    stagesEntry(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c09',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => STAGES_OPEN_DOMAIN],
            'value' => 'full_open',
        ],
        null,
        'actor:boss',
        '2026-12-16T00:00:00.000Z',
    ),
    stagesEntry(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c0a',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => STAGES_CLOSED_DOMAIN],
            'value' => 'full_closed',
        ],
        null,
        'actor:boss',
        '2026-12-16T00:00:00.000Z',
    ),
    stagesEntry(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c0b',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => STAGES_HIDDEN_DOMAIN],
            'value' => 'private',
        ],
        null,
        'actor:boss',
        '2026-12-16T00:00:00.000Z',
    ),
    stagesEntry(
        '018f4c71-0000-7a3e-9c55-2b8e1f0d3c0c',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => STAGES_RATES_DOMAIN],
            'value' => 'full_open',
        ],
        null,
        'actor:boss',
        '2026-12-16T00:00:00.000Z',
    ),
];

echo json_encode(['entries' => $entries], JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
