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
 * On top of that walks the URI grammar of the boss (2026-12-15): a path whose last segment
 * carries a sigil is read by FrontPath, and the sigils name a milestone and a ticket. The sigils
 * are the only way to address a ticket, and they never change the reading of the bare form: the
 * bare form keeps its greedy descent and its milestone as the last segment.
 *
 * The ROOT address of a ticket is the form that names no domain and no milestone: the single
 * segment `!{number}` (TOWER-8-UNASSIGNED). It names a ticket whose current milestone binding is
 * null, and only such a ticket answers it. A ticket that carries a milestone is addressed by the
 * milestone form, and the root address of it addresses nothing.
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
     * @param callable(int): array<int, string>|null $ticketsWithNumber The identities of the
     *                                                     tickets whose trailing digits parse as
     *                                                     the given number.
     * @param callable(int): array<int, string>|null $unassignedTicketsWithNumber The identities of
     *                                                     the tickets whose trailing digits parse
     *                                                     as the given number AND whose current
     *                                                     milestone binding is null. The root
     *                                                     address of a ticket is resolved with it
     *                                                     (TOWER-8-UNASSIGNED).
     *
     * @return FrontTarget|null The target, or null when the path addresses nothing.
     */
    public static function resolve(
        string $repository,
        array $segments,
        DomainTree $tree,
        callable $milestoneSlugsOf,
        ?callable $ticketsWithNumber = null,
        ?callable $unassignedTicketsWithNumber = null,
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

        $path = FrontPath::read($segments);
        if ($path === null) {
            // The path does not fit the grammar of the front, so it addresses nothing.
            return null;
        }

        if (!$path->sigils) {
            // The bare form: the greedy descent of the domain design 3.2.
            return self::resolveBare($repository, $segments, $tree, $milestoneSlugsOf, $root);
        }

        return self::resolveSigil(
            $repository,
            $segments,
            $tree,
            $milestoneSlugsOf,
            $ticketsWithNumber,
            $unassignedTicketsWithNumber,
            $root,
            $path,
        );
    }

    /**
     * Resolves the bare form of a path: a chain of domain slugs, whose last one may be a milestone.
     *
     * @param string $repository The name of the repository.
     * @param array<int, string> $segments The segments of the path.
     * @param DomainTree $tree The domain tree.
     * @param callable(string): array<int, string> $milestoneSlugsOf The milestone slugs of a domain.
     * @param DomainNode $root The root of the tree.
     */
    private static function resolveBare(
        string $repository,
        array $segments,
        DomainTree $tree,
        callable $milestoneSlugsOf,
        DomainNode $root,
    ): ?FrontTarget {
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
     * Resolves a path whose last segment carries a sigil.
     *
     * The chain of the domain slugs is walked greedily, exactly as the bare form is walked. The
     * sigils then name a milestone and a ticket.
     *
     * @param string $repository The name of the repository.
     * @param array<int, string> $segments The segments of the path.
     * @param DomainTree $tree The domain tree.
     * @param callable(string): array<int, string> $milestoneSlugsOf The milestone slugs of a domain.
     * @param callable(int): array<int, string>|null $ticketsWithNumber The identities of
     *                                                                the tickets whose trailing
     *                                                                digits parse as the number.
     * @param callable(int): array<int, string>|null $unassignedTicketsWithNumber The identities of
     *                                                                the tickets whose trailing
     *                                                                digits parse as the number
     *                                                                AND whose current milestone
     *                                                                binding is null.
     * @param DomainNode $root The root of the tree.
     * @param FrontPath $path The reading of the path.
     */
    private static function resolveSigil(
        string $repository,
        array $segments,
        DomainTree $tree,
        callable $milestoneSlugsOf,
        ?callable $ticketsWithNumber,
        ?callable $unassignedTicketsWithNumber,
        DomainNode $root,
        FrontPath $path,
    ): ?FrontTarget {
        // The domain chain of the path. A path that names no domain is addressed under the root,
        // and the root covers every domain of the tree.
        $node = $root;
        $domainPath = [];
        foreach ($path->domainSlugs() as $slug) {
            $child = self::childWithSlug($tree, $node->domainId, $slug);
            if ($child === null) {
                // The chain names a domain the tree does not hold.
                return null;
            }
            $node = $child;
            $domainPath[] = $slug;
        }

        $milestoneSlug = $path->milestone;
        $milestoneDomainId = null;

        if ($milestoneSlug !== null) {
            // The milestone must live under the addressed chain. The chain is the root when the
            // path names no domain, and the root holds every milestone of the repository.
            $candidates = self::milestonesUnder($tree, $milestoneSlugsOf, $node, $milestoneSlug);
            if (count($candidates) !== 1) {
                // No milestone of that slug under the chain, or more than one of them: the path
                // addresses nothing.
                return null;
            }
            $milestoneDomainId = $candidates[0];
        }

        $ticketNumber = $path->ticket;
        if ($ticketNumber === null) {
            if ($milestoneSlug === null) {
                // The path carried a sigil, so it named a milestone or a ticket. A path that
                // names neither is a bare path, and it was resolved by the greedy descent.
                return null;
            }
            // The milestone lives in a domain of its own. The target carries that domain, so
            // that the page of the milestone knows where it hangs. The path of the domain is
            // the path of the chain the milestone was found under, and the milestone itself
            // may live deeper in the tree when the chain was shorter.
            $milestoneNode = $milestoneDomainId === null ? null : $tree->find($milestoneDomainId);
            $milestonePath = $milestoneNode === null ? '' : self::pathOf($tree, $milestoneNode);
            return new FrontTarget(
                FrontTarget::KIND_MILESTONE,
                $repository,
                $milestoneDomainId,
                $milestoneNode === null ? null : $milestoneNode->slug,
                $milestonePath,
                $milestoneSlug,
                $segments,
                null,
                null,
                true,
            );
        }

        // The ticket is addressed by its number. The number is the trailing digits of the
        // identity of the ticket, read as an integer.
        if ($ticketsWithNumber === null) {
            return null;
        }

        // The ROOT address of a ticket: the path names no domain and no milestone, so the path
        // is the single segment `!{number}`. It names a ticket whose current milestone binding
        // is null, and only such a ticket answers it. A ticket that carries a milestone is
        // addressed by the milestone form, so the root address of it addresses nothing
        // (TOWER-8-UNASSIGNED).
        if ($milestoneSlug === null && $domainPath === []) {
            if ($unassignedTicketsWithNumber === null) {
                return null;
            }
            $unassigned = $unassignedTicketsWithNumber($ticketNumber);
            if (count($unassigned) !== 1) {
                // No unassigned ticket of that number, or more than one of them: the path
                // addresses nothing.
                return null;
            }
            return new FrontTarget(
                FrontTarget::KIND_TICKET,
                $repository,
                null,
                null,
                null,
                null,
                $segments,
                $unassigned[0],
                $ticketNumber,
                true,
                true,
            );
        }

        $candidates = $ticketsWithNumber($ticketNumber);
        if (count($candidates) !== 1) {
            // No ticket of that number, or more than one of them: the path addresses nothing.
            return null;
        }

        return new FrontTarget(
            FrontTarget::KIND_TICKET,
            $repository,
            $node->domainId,
            $node->slug,
            implode('/', $domainPath),
            $milestoneSlug,
            $segments,
            $candidates[0],
            $ticketNumber,
            true,
        );
    }

    /**
     * The identities of the domains that hold a milestone of the given slug under the node.
     *
     * The search walks the subtree of the node, so a milestone of a descendant is found as well.
     *
     * @param DomainTree $tree The domain tree.
     * @param callable(string): array<int, string> $milestoneSlugsOf The milestone slugs of a domain.
     * @param DomainNode $node The node the chain addresses.
     * @param string $slug The slug of the milestone.
     *
     * @return array<int, string> The identities of the domains that hold the milestone.
     */
    private static function milestonesUnder(
        DomainTree $tree,
        callable $milestoneSlugsOf,
        DomainNode $node,
        string $slug,
    ): array {
        $found = [];
        foreach ($tree->all() as $candidate) {
            if (!$tree->isWithinSubtree($candidate->domainId, $node->domainId)) {
                continue;
            }
            $milestones = $milestoneSlugsOf($candidate->domainId);
            if (isset($milestones[$slug])) {
                $found[] = $candidate->domainId;
            }
        }
        return $found;
    }

    /**
     * The slug path of a node, from the root down.
     */
    private static function pathOf(DomainTree $tree, DomainNode $node): string
    {
        $segments = [];
        $current = $node;
        while ($current !== null && $current->slug !== '') {
            array_unshift($segments, $current->slug);
            $parentId = $current->parentDomainId;
            $current = $parentId === null ? null : $tree->find($parentId);
        }
        return implode('/', $segments);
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
