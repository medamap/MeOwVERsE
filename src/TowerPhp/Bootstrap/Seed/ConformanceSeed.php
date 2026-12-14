<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Bootstrap\Seed;

use MeOwVERsE\TowerPhp\Bootstrap\TowerBootstrap;

/**
 * The seeding of the tower for the conformance harness.
 *
 * The seeding registers the nodes of the plan and stores the hash of the actor token of every
 * node. The client of the tower must know the token value beforehand, so the value of a seeded
 * token is fixed by the plan; the tower still keeps only the SHA-256 hash of it, exactly as it
 * does for a token it issues itself.
 *
 * The seeding is idempotent: it may be run against a database that is already seeded.
 */
final class ConformanceSeed
{
    /**
     * Applies the plan to the tower.
     *
     * @param TowerBootstrap $bootstrap The bootstrap of the tower.
     * @param SeedPlan $plan The plan of the nodes and the tokens.
     */
    public static function apply(TowerBootstrap $bootstrap, SeedPlan $plan): void
    {
        $nodes = $bootstrap->nodeRegistry();
        $tokens = $bootstrap->tokenRegistry();
        $now = $bootstrap->towerClock()->now();

        foreach ($plan->nodes as $node) {
            $nodes->register(
                $node['node'],
                $node['actor'],
                $node['machine'],
                $node['domains'],
                $now,
            );
            $tokens->adopt($node['token'], $node['actor'], $node['node'], $now);
        }
    }
}
