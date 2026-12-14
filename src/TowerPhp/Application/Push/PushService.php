<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Push;

use MeOwVERsE\TowerPhp\Domain\Auth\AuthenticatedCaller;
use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;
use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Entries\RejectionReason;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;
use MeOwVERsE\TowerPhp\Domain\Scope\NameRules;
use MeOwVERsE\TowerPhp\Domain\Scope\Scope;

/**
 * The push of entries into the ledger of a repository (spec 3.3, domain design 4.2).
 *
 * The tower inspects every entry in this order and reports the outcome per entry:
 *
 * 1. the authentication and the permission of the actor, which happens before the entries are
 *    read at all,
 * 2. the duplicate of the id, which is the idempotency rule of the spec 2.3,
 * 3. the sha256 of the entry against the canonical form of its payload,
 * 4. the scope of the issuing node,
 * 5. the authority of the repository for the domain of the entry,
 * 6. the state transition, which carries the expected version.
 *
 * An entry that fails an earlier check is not evaluated by the later checks, and the reported
 * reason is the first failing check.
 */
final class PushService
{
    /**
     * Pushes the entries of a request.
     *
     * @param Entry[] $entries The entries of the request.
     *
     * @return array<int, PushResult> The results, in the order of the request entries.
     */
    public function push(
        ILedgerRepository $repository,
        AuthenticatedCaller $caller,
        array $entries,
    ): array {
        $tree = $repository->domainTree();
        $scope = $this->scopeOf($caller);
        $results = [];

        foreach ($entries as $entry) {
            $results[] = $this->inspect($repository, $tree, $scope, $entry);
        }

        return $results;
    }

    /**
     * Inspects one entry and applies it when it passes every check.
     */
    private function inspect(
        ILedgerRepository $repository,
        DomainTree $tree,
        Scope $scope,
        Entry $entry,
    ): PushResult {
        // 2. The duplicate of the id. The identity of an entry is the pair of its id and its
        //    sha256, so the same id with the same digest is a duplicate and the same id with
        //    another digest is a conflict.
        $existing = $repository->findById($entry->id);
        if ($existing !== null) {
            if ($existing->sha256 !== $entry->sha256) {
                return PushResult::rejected(
                    $entry,
                    RejectionReason::ID_CONFLICT,
                    'An entry with the same id already exists with a different sha256.',
                );
            }
            return PushResult::duplicate($entry, (int) $existing->watermark);
        }

        // 3. The sha256 of the entry against the canonical form of its payload.
        $actual = CanonicalJson::sha256($entry->payload);
        if ($actual !== $entry->sha256) {
            return PushResult::rejected(
                $entry,
                RejectionReason::HASH_MISMATCH,
                'The declared sha256 does not match the canonical form of the payload.',
            );
        }

        // 4. The scope of the issuing node.
        $domainId = $repository->domainOfEntry($entry);
        if ($domainId !== null && !$scope->covers($tree, $domainId)) {
            return PushResult::rejected(
                $entry,
                RejectionReason::OUT_OF_SCOPE,
                'The domain of the entry is outside the writing scope of the issuing node.',
            );
        }

        // 5. The authority of the repository for the domain of the entry.
        $authority = $this->authorityOf($tree, $repository, $entry, $domainId);
        if ($authority !== null && !$this->holdsAuthority($tree, $repository, $authority)) {
            if ($entry->kind === EntryKind::BOUNDARY) {
                // A boundary offer for a domain whose authority is another repository names
                // that repository, so the client resends the entry there (domain design 6.3).
                return PushResult::rejected(
                    $entry,
                    RejectionReason::MOUNTED_ELSEWHERE,
                    'The target domain is mounted in another repository. Send the entry there.',
                    $authority,
                );
            }
            if ($entry->kind !== EntryKind::DOMAIN) {
                // The domain entry registers the node in the tree, so it is accepted even when
                // the authority of the domain is another repository. Every other entry belongs
                // to the repository that is the authority of its domain (domain design 1.3).
                return PushResult::rejected(
                    $entry,
                    RejectionReason::NOT_AUTHORITATIVE,
                    'This repository is not the authority for the domain of the entry.',
                    $authority,
                );
            }
        }

        // The name rules of the tree (domain design 3.3).
        $nameConflict = $this->nameConflict($repository, $tree, $entry);
        if ($nameConflict !== null) {
            return PushResult::rejected($entry, RejectionReason::NAME_CONFLICT, $nameConflict);
        }

        // A frozen domain rejects the work that arrives after the freeze (domain design 4.3).
        // The registration of the tree and the tickets that already exist are kept, so that the
        // tree stays readable and the state of the frozen domain can still be read.
        if ($domainId !== null
            && $entry->kind !== EntryKind::DOMAIN
            && $entry->kind !== EntryKind::TICKET
            && $this->isFrozen($tree, $domainId)) {
            return PushResult::rejected(
                $entry,
                RejectionReason::DOMAIN_FROZEN,
                'The domain is frozen for a transfer.',
            );
        }

        // 6. The state transition. The tower never retries and never overwrites on its own
        //    (spec 3.6).
        $expectedVersion = $this->expectedVersionOf($entry);
        if ($expectedVersion !== null && $entry->ticketId !== null) {
            $current = $repository->versionOfTicket($entry->ticketId);
            if ($current !== null && $current !== $expectedVersion) {
                return PushResult::rejected(
                    $entry,
                    RejectionReason::VERSION_MISMATCH,
                    'The expected version does not match the current version of the ticket.',
                    null,
                    $expectedVersion,
                    $current,
                );
            }
        }

        // A report that carries a claim epoch older than the current epoch of the queue item
        // is fenced out (spec 3.5).
        $claimEpoch = $entry->claimEpoch();
        if ($claimEpoch !== null && $entry->ticketId !== null) {
            $current = $repository->claimEpochOfTicket($entry->ticketId);
            if ($current !== null && $claimEpoch < $current) {
                return PushResult::rejected(
                    $entry,
                    RejectionReason::STALE_CLAIM_EPOCH,
                    'The claim epoch ' . $claimEpoch . ' is older than the current epoch ' . $current
                        . ' of the queue item.',
                );
            }
        }

        $accepted = $repository->append($entry);
        return PushResult::accepted($entry, (int) $accepted->watermark);
    }

    /**
     * Whether this repository holds the authority of a domain.
     *
     * A repository is the single writer of a domain when the domain declares that repository as
     * its authority (domain design 1.3). The domain entries of a repository declare the
     * authority of the tree they build: the root of the tree names the repository that is the
     * authority of the tree, and every domain of the tree keeps that authority until it is
     * delegated to another repository. A domain that names another repository is therefore a
     * domain of that repository, and this one holds only a read only replica of it.
     *
     * @param string $authority The repository the domain declares as its authority.
     */
    private function holdsAuthority(
        DomainTree $tree,
        ILedgerRepository $repository,
        string $authority,
    ): bool {
        if ($authority === $repository->descriptor()->fullName()) {
            return true;
        }
        $root = $tree->root();
        return $root !== null && $authority === $root->authorityRepository;
    }

    /**
     * The scope of the issuing node.
     */
    private function scopeOf(AuthenticatedCaller $caller): Scope
    {
        if ($caller->scopeDomainIds === []) {
            return Scope::full();
        }
        return new Scope(Scope::FULL, $caller->scopeDomainIds);
    }

    /**
     * The repository that holds the authority of the domain of the entry, or null when the entry
     * belongs to no domain or when this repository holds the authority.
     */
    private function authorityOf(
        DomainTree $tree,
        ILedgerRepository $repository,
        Entry $entry,
        ?string $domainId,
    ): ?string {
        if ($entry->kind === EntryKind::BOUNDARY) {
            // A boundary entry carries the domains of both ends. The authority of the target
            // domain decides where the work belongs (domain design 6.3).
            $target = $entry->payload['target_domain_id'] ?? null;
            if (!is_string($target) || $target === '') {
                return null;
            }
            $node = $tree->find($target);
            return $node === null ? null : $node->authorityRepository;
        }

        if ($domainId === null) {
            return null;
        }
        $node = $tree->find($domainId);
        if ($node === null) {
            return null;
        }
        return $node->authorityRepository;
    }

    /**
     * The detail of the name conflict of the entry, or null when the name is free.
     */
    private function nameConflict(
        ILedgerRepository $repository,
        DomainTree $tree,
        Entry $entry,
    ): ?string {
        if ($entry->kind !== EntryKind::DOMAIN && $entry->kind !== EntryKind::MILESTONE) {
            return null;
        }
        $slug = $entry->declaredSlug();
        if ($slug === null || $slug === '') {
            // The root node has an empty slug and it never appears in a path.
            return null;
        }
        if (!NameRules::isValidSlug($slug)) {
            return 'The slug ' . $slug . ' does not match the slug grammar.';
        }
        if (NameRules::isReserved($slug)) {
            return 'The slug ' . $slug . ' is reserved.';
        }

        if ($entry->kind === EntryKind::DOMAIN) {
            // A child domain may not take the slug of another child domain of its parent, nor
            // the slug of a milestone of that parent (domain design 3.3).
            $parent = $entry->declaredParentDomainId() ?? '';
            if (NameRules::conflicts($repository->slugsUnder($parent), $slug)) {
                return 'The slug ' . $slug . ' is already used under the same node.';
            }
            if (NameRules::conflicts($repository->milestoneSlugsOf($parent), $slug)) {
                return 'The slug ' . $slug . ' is already used by a milestone of the same node.';
            }
            return null;
        }

        // A milestone may not take the slug of a child domain of its node. Two milestones of one
        // node may carry the same slug: only the collision of a child domain slug with a
        // milestone slug is forbidden (domain design 3.3).
        $domainId = $entry->declaredDomainId() ?? '';
        if (NameRules::conflicts($repository->slugsUnder($domainId), $slug)) {
            return 'The slug ' . $slug . ' is already used by a child domain of the same node.';
        }
        return null;
    }

    /**
     * Whether the domain is frozen for a transfer.
     */
    private function isFrozen(DomainTree $tree, string $domainId): bool
    {
        $node = $tree->find($domainId);
        return $node !== null && $node->isFrozen();
    }

    /**
     * The expected version the entry carries, when it carries one.
     */
    private function expectedVersionOf(Entry $entry): ?int
    {
        return $entry->expectedVersion();
    }
}
