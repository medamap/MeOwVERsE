<?php

declare(strict_types=1);

/**
 * The builder of a ledger of the size of the production one (TOWER-10-FRONT-CACHE).
 *
 * The measurement of the production front of 2026-12-16 was taken on a ledger of 912 entries. The
 * local measurement has to be taken on a ledger of the same size, or the numbers do not mean
 * anything.
 *
 * The script writes a push body of the shape the tower accepts: the entries of the kinds the
 * production ledger holds, in the proportions of the production ledger (the domains, the
 * milestones, the tickets, the rules of the visibility and the reports of the work).
 *
 * The tree is three levels deep, so that the pages of the domains, of the milestones and of the
 * tickets are all there to be measured.
 *
 *     php tools/build_benchmark_ledger.php <entries> > tools/out/benchmark-push.json
 *
 * The script prints the number of the entries it wrote on the standard error, so that the
 * measurement may read it.
 */

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Domain/Entries/CanonicalJson.php';

(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

$target = $argc === 2 ? (int) $argv[1] : 912;
if ($target < 1) {
    fwrite(STDERR, "usage: php tools/build_benchmark_ledger.php <entries>\n");
    exit(2);
}

/**
 * Builds the identity of an entry of the benchmark.
 */
function benchmarkId(int $index): string
{
    return sprintf('018f4c40-%04x-7a3e-9c55-2b8e1f0d3c61', $index);
}

/**
 * Builds the identity of a domain of the benchmark.
 */
function benchmarkDomainId(int $index): string
{
    return sprintf('018f4c41-%04x-7a3e-9c55-2b8e1f0d3c61', $index);
}

$entries = [];
$index = 0;

/**
 * Adds an entry to the benchmark.
 */
$add = static function (string $kind, array $payload, ?string $ticketId = null) use (&$entries, &$index): void {
    $entries[] = [
        'id' => benchmarkId($index),
        'kind' => $kind,
        'actor_id' => 'actor:operator:kk',
        'created_at' => '2026-12-16T00:00:00.000Z',
        'ticket_id' => $ticketId,
        'payload' => $payload,
        'sha256' => CanonicalJson::sha256($payload),
    ];
    $index++;
};

// The root of the tree.
$rootDomain = benchmarkDomainId(0);
$add('domain', [
    'authority_repository' => 'front.mewmew',
    'display_name' => 'Benchmark',
    'domain_id' => $rootDomain,
    'parent_domain_id' => null,
    'slug' => '',
    'state' => 'active',
]);

// The second level: forty domains, as the production ledger holds.
$domains = [];
for ($i = 1; $i <= 40; $i++) {
    $domainId = benchmarkDomainId($i);
    $slug = 'domain-' . $i;
    $domains[] = ['id' => $domainId, 'slug' => $slug, 'index' => $i];
    $add('domain', [
        'authority_repository' => 'front.mewmew',
        'display_name' => 'Domain ' . $i,
        'domain_id' => $domainId,
        'parent_domain_id' => $rootDomain,
        'slug' => $slug,
        'state' => 'active',
    ]);
}

// The third level: one domain under every second level domain.
$leaves = [];
foreach ($domains as $position => $domain) {
    if ($position % 2 !== 0) {
        continue;
    }
    $domainId = benchmarkDomainId(1000 + $position);
    $slug = 'leaf-' . $domain['index'];
    $leaves[] = ['id' => $domainId, 'slug' => $slug, 'parent' => $domain['id']];
    $add('domain', [
        'authority_repository' => 'front.mewmew',
        'display_name' => 'Leaf ' . $domain['index'],
        'domain_id' => $domainId,
        'parent_domain_id' => $domain['id'],
        'slug' => $slug,
        'state' => 'active',
    ]);
}

// The milestones: two under every second level domain, and one under every third level domain.
$milestones = [];
foreach ($domains as $position => $domain) {
    for ($m = 1; $m <= 2; $m++) {
        $slug = 'm' . $domain['index'] . '-' . $m;
        $milestones[] = ['domain' => $domain['id'], 'slug' => $slug];
        $add('milestone', [
            'display_name' => 'Milestone ' . $domain['index'] . '.' . $m,
            'domain_id' => $domain['id'],
            'slug' => $slug,
            'title' => 'The milestone ' . $slug . ' of the benchmark',
        ]);
    }
}
foreach ($leaves as $position => $leaf) {
    $slug = 'lm' . ($position + 1);
    $milestones[] = ['domain' => $leaf['id'], 'slug' => $slug];
    $add('milestone', [
        'display_name' => 'Milestone ' . ($position + 1),
        'domain_id' => $leaf['id'],
        'slug' => $slug,
        'title' => 'The milestone ' . $slug . ' of the benchmark',
    ]);
}

// The rules of the visibility: one per domain of the second level, and one per domain of the
// third level.
foreach ($domains as $domain) {
    $add('visibility-rule', [
        'subject' => ['type' => 'domain', 'value' => $domain['id']],
        'value' => 'public',
    ]);
}
foreach ($leaves as $leaf) {
    $add('visibility-rule', [
        'subject' => ['type' => 'domain', 'value' => $leaf['id']],
        'value' => 'public',
    ]);
}
$add('visibility-rule', [
    'subject' => ['type' => 'domain', 'value' => $rootDomain],
    'value' => 'public',
]);

// The tickets: they fill the rest of the ledger. The production ledger holds a ticket of about
// forty entries, and the benchmark holds the same share of them.
//
// The tickets are not spread evenly: the production ledger concentrates them under a few
// domains and under a few milestones of those domains, and the page of such a milestone is the
// slow one (the measurement of 2026-12-16: the page of `@m6` took about 4.7 seconds). The
// benchmark holds the same shape, so that the page of the hot milestone is measured too.
$states = ['new', 'doing', 'accepted', 'cancelled'];
$labels = ['feature-a', 'feature-b', 'bug', 'docs', 'ops'];
$hosts = array_merge($domains, $leaves);

// The hot domain and its hot milestone: they hold half of the tickets, as the production ledger
// does with the domain of `m6`. The hot milestone is published before the others of its domain,
// so that it is the one the slug `m6` names.
$hotDomain = $domains[0]['id'];
$hotSlug = 'm6';
$hotMilestone = ['domain' => $hotDomain, 'slug' => $hotSlug];
$add('milestone', [
    'display_name' => 'Milestone 6',
    'domain_id' => $hotDomain,
    'slug' => $hotSlug,
    'title' => 'The milestone ' . $hotSlug . ' of the benchmark',
]);
array_unshift($milestones, $hotMilestone);

while (count($entries) < $target) {
    $position = count($entries);
    $isHot = ($position % 2) === 0;
    $host = $isHot ? ['id' => $hotDomain] : $hosts[$position % count($hosts)];
    $ticketId = sprintf('BENCH-%04d', $position + 1);

    $milestone = $hotSlug;
    if (!$isHot) {
        $milestone = null;
        foreach ($milestones as $candidate) {
            if ($candidate['domain'] === $host['id']) {
                $milestone = $candidate['slug'];
                break;
            }
        }
    }

    $add('ticket', [
        'domain_id' => $host['id'],
        'instruction' => 'The instruction of the ticket ' . $ticketId . ' of the benchmark.',
        'kind' => 'implement',
        'labels' => [$labels[$position % count($labels)]],
        'milestone' => $milestone ?? '',
        'status' => $states[$position % count($states)],
        'title' => 'The ticket ' . $ticketId . ' of the benchmark',
    ], $ticketId);
    if ($milestone === null) {
        // The payload of a ticket that carries no milestone must not hold the key at all: the
        // milestone of a ticket is the one of the newest entry that CARRIES one (MCT-0035).
        $entries[count($entries) - 1]['payload'] = array_filter(
            $entries[count($entries) - 1]['payload'],
            static fn (string $key): bool => $key !== 'milestone',
        );
        $entries[count($entries) - 1]['sha256'] = CanonicalJson::sha256(
            $entries[count($entries) - 1]['payload']
        );
    }
}

fwrite(STDERR, sprintf("the benchmark ledger holds %d entries\n", count($entries)));
echo json_encode(['entries' => $entries], JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
