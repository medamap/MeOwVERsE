<?php

declare(strict_types=1);

/**
 * The builder of the seed of the fully published repository (MCT-0029, TOWER-6-THEME, delta 3).
 *
 * The script writes the setup of a repository whose visibility rules publish everything, as a
 * JSON document, so that the smoke test may push it into a throwaway tower the same way it pushes
 * the setup of the pages of the front.
 *
 * The repository holds:
 *
 * - a domain tree of two levels,
 * - a milestone under the domain of the first level,
 * - two tickets, one of them under the milestone and one of them under the domain,
 * - a rule that publishes the domain of the first level, which covers the whole subtree by the
 *   inheritance of the visibility (domain design 5).
 *
 * Nothing of the repository is cut out of the public view, so that the anonymous visitor of it
 * sees the complete view.
 *
 *     php tools/build_front_public_seed.php > tools/out/front-public-setup.json
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

/** The domain of the root of the tree. */
const PUBLIC_ROOT_DOMAIN = '018f4c2e-0000-7a3e-9c55-2b8e1f0d3b61';
/** The domain of the first level. */
const PUBLIC_DOMAIN = '018f4c2e-1111-7a3e-9c55-2b8e1f0d3b61';

/**
 * Builds an entry of the seed.
 *
 * @param array<string, mixed> $payload The payload of the entry.
 */
function publicEntry(string $id, string $kind, array $payload, ?string $ticketId, string $actorId, string $createdAt): array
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
    publicEntry(
        '018f4c2e-0000-7a3e-9c55-2b8e1f0d3b01',
        'domain',
        [
            'authority_repository' => 'public.mewmew',
            'display_name' => 'Public',
            'domain_id' => PUBLIC_ROOT_DOMAIN,
            'parent_domain_id' => null,
            'slug' => '',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    publicEntry(
        '018f4c2e-0000-7a3e-9c55-2b8e1f0d3b02',
        'domain',
        [
            'authority_repository' => 'public.mewmew',
            'display_name' => 'Open',
            'domain_id' => PUBLIC_DOMAIN,
            'parent_domain_id' => PUBLIC_ROOT_DOMAIN,
            'slug' => 'open',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    publicEntry(
        '018f4c2e-0000-7a3e-9c55-2b8e1f0d3b03',
        'milestone',
        [
            'display_name' => 'Open milestone',
            'domain_id' => PUBLIC_DOMAIN,
            'slug' => 'om1',
            'title' => 'Open milestone',
        ],
        null,
        'actor:auditor:tetra',
        $at,
    ),
    publicEntry(
        '018f4c2e-0000-7a3e-9c55-2b8e1f0d3b04',
        'ticket',
        [
            'domain_id' => PUBLIC_DOMAIN,
            'kind' => 'implement',
            'labels' => ['open'],
            'milestone' => 'om1',
            'status' => 'new',
            'title' => 'The public ticket of the milestone',
        ],
        'PUBLIC-0001',
        'actor:operator:kk',
        $at,
    ),
    publicEntry(
        '018f4c2e-0000-7a3e-9c55-2b8e1f0d3b05',
        'ticket',
        [
            'domain_id' => PUBLIC_DOMAIN,
            'kind' => 'implement',
            'labels' => ['open'],
            'status' => 'accepted',
            'title' => 'The public ticket of the domain',
        ],
        'PUBLIC-0002',
        'actor:operator:kk',
        $at,
    ),
    // The rule that publishes the domain of the first level. It covers the whole subtree, so
    // nothing of the repository is cut out of the public view.
    publicEntry(
        '018f4c2e-0000-7a3e-9c55-2b8e1f0d3b06',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => PUBLIC_DOMAIN],
            'value' => 'public',
        ],
        null,
        'actor:boss',
        $at,
    ),
];

echo json_encode(['entries' => $entries], JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
