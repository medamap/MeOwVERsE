<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

use MeOwVERsE\TowerPhp\Domain\Scope\DomainNode;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;

/**
 * The resolution of a front path into a target (spec 9.2, domain design 3.2).
 *
 * The algorithm is the one the domain design 3.2 spells out:
 *
 * 1. the first segment names the repository. The rest is empty, so the target is the top of the
 *    repository,
 * 2. the next segment is api, so the request addresses the API. The resolver does not answer the
 *    API: it reports that the path leaves the front,
 * 3. otherwise the tree is walked. The current node starts at the root and the segments are read
 *    one by one:
 *    - a segment that matches the slug of a child domain of the current node descends into it,
 *    - a segment that does not match, and that is the last one, and that matches the slug of a
 *      milestone of the current node, resolves to that milestone,
 *    - anything else is a path that addresses nothing.
 *
 * A milestone is only ever the last segment. A path that continues below a milestone addresses
 * nothing, because nothing hangs below a milestone.
 *
 * The resolution is unambiguous: the registration forbids a child domain slug and a milestone
 * slug of the same node from being the same string (domain design 3.3), so the greedy descent
 * has exactly one answer.
 */
final class FrontResolver
{
    /** The segment that addresses the API instead of the front. */
    public const API_SEGMENT = 'api';

    /**
     * Resolves a path into a target.
     *
     * @param string $repository The name of the repository without the .mewmew suffix.
     * @param array<int, string> $segments The segments below the repository.
     * @param DomainTree $tree The domain tree of the repository.
     * @param callable(string): array<int, string> $milestoneSlugsOf The milestone slugs of a
     *                                                            domain, keyed by its identity.
     *
     * @return FrontTarget|null The target, or null when the path addresses nothing.
     */
    public static function resolve(
        string $repository,
        array $segments,
        DomainTree $tree,
        callable $milestoneSlugsOf,
    ): ?FrontTarget {
        if ($segments === []) {
            return new FrontTarget(FrontTarget::KIND_REPOSITORY, $repository);
        }
        if ($segments[0] === self::API_SEGMENT) {
            // The API entry is not part of the front. The caller routes it to the protocol.
            return null;
        }

        $root = $tree->root();
        if ($root === null) {
            return null;
        }

        $node = $root;
        $path = [];
        $remaining = $segments;

        while ($remaining !== []) {
            $segment = array_shift($remaining);

            $child = self::childWithSlug($tree, $node->domainId, $segment);
            if ($child !== null) {
                $node = $child;
                $path[] = $segment;
                continue;
            }

            // A milestone resolves only as the last segment (domain design 3.2).
            if ($remaining === []) {
                $milestones = $milestoneSlugsOf($node->domainId);
                if (isset($milestones[$segment])) {
                    return new FrontTarget(
                        FrontTarget::KIND_MILESTONE,
                        $repository,
                        $node->domainId,
                        $node->slug,
                        implode('/', $path),
                        $segment,
                        $segments,
                    );
                }
            }

            return null;
        }

        return new FrontTarget(
            FrontTarget::KIND_DOMAIN,
            $repository,
            $node->domainId,
            $node->slug,
            implode('/', $path),
            null,
            $segments,
        );
    }

    /**
     * The child of the node that carries the given slug, or null when there is none.
     */
    private static function childWithSlug(DomainTree $tree, string $parentDomainId, string $slug): ?DomainNode
    {
        foreach ($tree->all() as $node) {
            if ($node->parentDomainId !== $parentDomainId) {
                continue;
            }
            if ($node->slug === $slug) {
                return $node;
            }
        }
        return null;
    }
}
