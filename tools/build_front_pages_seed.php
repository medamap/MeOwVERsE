<?php

declare(strict_types=1);

/**
 * The builder of the seed of the smoke test of the pages of the front (MCT-0028, TOWER-5-FRONT).
 *
 * The script writes the setup of the smoke test as a JSON document, so that the smoke test may
 * push it into a throwaway tower the same way the login smoke test pushes the setup of the front
 * fixture of the conformance suite.
 *
 * The tower of the smoke test holds:
 *
 * - a domain tree of three levels, so that the nested forms of the address may be checked,
 * - two milestones, one of them under a domain of the second level,
 * - tickets with one and with two entries, so that the history of a ticket may be checked,
 * - a ticket that no rule publishes, so that the private cut may be checked.
 *
 * The sha256 of every entry is computed with the canonical form of the tower itself, so that the
 * entries are accepted exactly as the entries of the conformance fixture are.
 *
 *     php tools/build_front_pages_seed.php > tools/out/front-pages-setup.json
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

/**
 * The domain of the root of the tree.
 */
const ROOT_DOMAIN = '018f4c2a-0000-7a3e-9c55-2b8e1f0d3a61';
/** The domain of the first level. */
const MAC_PORT_DOMAIN = '018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61';
/** The domain of the second level. */
const DISK_DOMAIN = '018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61';
/** The domain of the third level. */
const FORMAT_DOMAIN = '018f4c2a-3333-7a3e-9c55-2b8e1f0d3a61';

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

$at = '2026-12-15T00:00:00.000Z';
$later = '2026-12-15T01:00:00.000Z';

$entries = [
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d5001',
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
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d5002',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Mac port',
            'domain_id' => MAC_PORT_DOMAIN,
            'parent_domain_id' => ROOT_DOMAIN,
            'slug' => 'mac-port',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d5003',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Disk',
            'domain_id' => DISK_DOMAIN,
            'parent_domain_id' => MAC_PORT_DOMAIN,
            'slug' => 'disk',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d5004',
        'domain',
        [
            'authority_repository' => 'front.mewmew',
            'display_name' => 'Format',
            'domain_id' => FORMAT_DOMAIN,
            'parent_domain_id' => DISK_DOMAIN,
            'slug' => 'format',
            'state' => 'active',
        ],
        null,
        'actor:boss',
        $at,
    ),
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d5005',
        'milestone',
        [
            'display_name' => 'M6',
            'domain_id' => MAC_PORT_DOMAIN,
            'slug' => 'm6',
            'title' => 'M6',
        ],
        null,
        'actor:auditor:tetra',
        $at,
    ),
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d5006',
        'milestone',
        [
            'display_name' => 'Tenant open',
            'domain_id' => DISK_DOMAIN,
            'slug' => 'tenant-open',
            'title' => 'Tenant open',
        ],
        null,
        'actor:auditor:tetra',
        $at,
    ),
    // The ticket of the milestone m6: one entry only.
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d5007',
        'ticket',
        [
            'domain_id' => MAC_PORT_DOMAIN,
            'kind' => 'implement',
            'labels' => ['feature-a'],
            'milestone' => 'm6',
            'status' => 'new',
            'title' => 'The ticket of the milestone m6',
        ],
        'PAGES-0411',
        'actor:operator:kk',
        $at,
    ),
    // The ticket of the milestone tenant-open: two entries, so that the history holds both.
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d5008',
        'ticket',
        [
            'domain_id' => DISK_DOMAIN,
            'kind' => 'implement',
            'labels' => ['feature-b'],
            'milestone' => 'tenant-open',
            'status' => 'new',
            'title' => 'The ticket with two entries',
        ],
        'PAGES-0028',
        'actor:operator:kk',
        $at,
    ),
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d5009',
        'ticket',
        [
            'domain_id' => DISK_DOMAIN,
            'kind' => 'implement',
            'labels' => ['feature-b'],
            'milestone' => 'tenant-open',
            'status' => 'in_progress',
            'title' => 'The ticket with two entries',
        ],
        'PAGES-0028',
        'actor:operator:kk',
        $later,
    ),
    // The ticket of the deepest domain: it lives under no milestone.
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d500a',
        'ticket',
        [
            'domain_id' => FORMAT_DOMAIN,
            'kind' => 'implement',
            'labels' => ['feature-c'],
            'status' => 'accepted',
            'title' => 'The ticket of the deepest domain',
        ],
        'PAGES-0007',
        'actor:operator:kk',
        $at,
    ),
    // The ticket that no rule publishes: the default of the repository keeps it private.
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d500b',
        'ticket',
        [
            'domain_id' => MAC_PORT_DOMAIN,
            'kind' => 'implement',
            'labels' => ['feature-private'],
            'milestone' => 'm6',
            'status' => 'new',
            'title' => 'The private ticket',
        ],
        'PAGES-0009',
        'actor:operator:kk',
        $at,
    ),
    // The rules that publish the tree and the milestones. The rule of the first level covers the
    // domains below it, by the inheritance of the visibility (domain design 5).
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d500c',
        'visibility-rule',
        [
            'subject' => ['type' => 'domain', 'value' => MAC_PORT_DOMAIN],
            'value' => 'public',
        ],
        null,
        'actor:boss',
        $at,
    ),
    // The private ticket: the rule of its own ticket beats the rule of its domain.
    entry(
        '018f4c2d-0000-7a3e-9c55-2b8e1f0d500d',
        'visibility-rule',
        [
            'subject' => ['type' => 'ticket', 'value' => 'PAGES-0009'],
            'value' => 'private',
        ],
        null,
        'actor:boss',
        $at,
    ),
];

echo json_encode(['entries' => $entries], JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
