<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Bootstrap\Seed;

/**
 * The plan of the seeding of the tower.
 *
 * The plan names the nodes the tower knows and the actor token every node speaks with. The names
 * of the tokens and the scopes are the ones the conformance harness uses
 * (tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs), so that the same harness
 * drives the PHP tower and the reference tower.
 *
 * The scope of a node may be narrower than the scope of the repository (domain design 1.2). A
 * node with an empty scope holds everything the repository covers.
 */
final class SeedPlan
{
    /**
     * The identity of the root domain of the reference tree.
     */
    public const ROOT_DOMAIN = '018f4c2a-0000-7a3e-9c55-2b8e1f0d3a61';

    /**
     * @param array<int, array{node: string, actor: string, machine: string, scope: string, token: string, domains: array<int, string>}> $nodes
     *        The nodes the tower knows.
     */
    public function __construct(public readonly array $nodes)
    {
    }

    /**
     * The plan of the conformance harness: the same token names, scopes and actors as the
     * reference tower of the harness.
     */
    public static function conformance(): self
    {
        return new self([
            [
                'node' => 'node:full',
                'actor' => 'actor:worker:mc',
                'machine' => 'cue-cloud',
                'scope' => 'full',
                'token' => 'token-full',
                // The full scope holds everything the repository covers, so it names no domain
                // at all. A node with an empty scope is not restricted (domain design 1.2).
                'domains' => [],
            ],
            [
                'node' => 'node:emulator',
                'actor' => 'actor:worker:mc',
                'machine' => 'cue-cloud',
                'scope' => 'emulator',
                'token' => 'token-emulator',
                'domains' => ['018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61'],
            ],
            [
                'node' => 'node:sound',
                'actor' => 'actor:worker:cue',
                'machine' => 'cue-cloud',
                'scope' => 'sound',
                'token' => 'token-sound',
                'domains' => ['018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61'],
            ],
            [
                'node' => 'node:external',
                'actor' => 'actor:worker:tetra',
                'machine' => 'cue-cloud',
                'scope' => 'external',
                'token' => 'token-external',
                'domains' => ['018f4c2a-9999-7a3e-9c55-2b8e1f0d3a61'],
            ],
            [
                'node' => 'node:frozen',
                'actor' => 'actor:worker:tetra',
                'machine' => 'cue-cloud',
                'scope' => 'frozen',
                'token' => 'token-frozen',
                'domains' => ['018f4c2a-4444-7a3e-9c55-2b8e1f0d3a61'],
            ],
            [
                // The node of the boss. The boss sets the visibility and administers the tower
                // (spec 4.2 and 9.3), so the seed has to provide a node that speaks as the boss.
                'node' => 'node:boss',
                'actor' => 'actor:boss',
                'machine' => 'cue-cloud',
                'scope' => 'boss',
                'token' => 'token-boss',
                'domains' => [],
            ],
            [
                // The node of the top audit. The top audit sets the visibility as well.
                'node' => 'node:auditor',
                'actor' => 'actor:auditor:top',
                'machine' => 'cue-cloud',
                'scope' => 'auditor',
                'token' => 'token-auditor',
                'domains' => [],
            ],
        ]);
    }

    /**
     * The plan the environment describes.
     *
     * The environment variable TOWER_SEED_PLAN names the plan. The conformance plan is the only
     * plan the tower ships, so an unknown name falls back to it.
     */
    public static function fromEnvironment(): self
    {
        return self::conformance();
    }
}
