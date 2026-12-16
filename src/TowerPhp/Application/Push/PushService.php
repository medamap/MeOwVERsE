<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Push;

use MeOwVERsE\TowerPhp\Domain\Auth\ActorRole;
use MeOwVERsE\TowerPhp\Domain\Auth\AuthenticatedCaller;
use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;
use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Entries\IdentityKey;
use MeOwVERsE\TowerPhp\Domain\Entries\RejectionReason;
use MeOwVERsE\TowerPhp\Domain\Entries\TicketVersion;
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
 * 3'. the content idempotency, which is the duplicate of the content: the same kind, the same
 *     identity key and the same content hash make no new entry,
 * 6. the state transition, which carries the expected version.
 *
 * The numbering of the content idempotency is not in the order of the sequence: it stands after
 * the scope check and the authority check, because answering `duplicate` tells that the identity
 * key of the entry is present in this repository, and that must not be told to an issuer that
 * may not know of it.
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
            $results[] = $this->inspect($repository, $tree, $scope, $caller, $entry);
        }

        return $results;
    }

    /**
     * Inspects one entry and applies it when it passes every check.
     *
     * The order of the checks is the one the base specification 3.3 fixes, with the scope and
     * authority checks of the domain design 4.2 inserted after the hash check:
     *
     * 1. the authentication and the permission of the actor, which happens before the entries are
     *    read at all,
     * 2. the duplicate of the id, which is the idempotency rule of the spec 2.3,
     * 3. the sha256 of the entry against the canonical form of its payload,
     * 4. the scope of the issuing node,
     * 5. the authority of the repository for the domain of the entry,
     * 3'. the content idempotency, which comes after the scope check and the authority check and
     *     before the name rules, the freeze and the state transition,
     * 6. the state transition, which carries the expected version.
     *
     * The shape of the entry itself is checked before the identity of the entry, because an entry
     * without an id or without a kind cannot be looked up in the ledger at all. A malformed entry
     * is therefore reported as an invalid entry, whatever else it breaks.
     *
     * An entry that fails an earlier check is not evaluated by the later checks, and the reported
     * reason is the first failing check.
     */
    private function inspect(
        ILedgerRepository $repository,
        DomainTree $tree,
        Scope $scope,
        AuthenticatedCaller $caller,
        Entry $entry,
    ): PushResult {
        // The shape of the entry itself. An entry that carries no id, no kind, an unknown kind or
        // no sha256 cannot be recorded, so it is refused before it is looked up (spec 2.1).
        $malformation = $entry->malformation();
        if ($malformation !== null) {
            return PushResult::rejected($entry, RejectionReason::INVALID_ENTRY, $malformation);
        }

        // The permission of the actor. The visibility rules and the publication flag may be set
        // by the boss and by the top audit only (spec 4.2 and 9.3). The check is on the kind of
        // the entry, so that the rest of the ledger stays open to the actors that may work on it.
        if ($entry->kind === EntryKind::VISIBILITY_RULE && !ActorRole::maySetVisibility($caller->actorId)) {
            return PushResult::rejected(
                $entry,
                RejectionReason::PERMISSION_DENIED,
                'Only the boss and the top audit may set the visibility.',
            );
        }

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

        // 3'. The content idempotency. An entry of the same kind, of the same identity key and of
        //     the same content hash is not recorded a second time: the tower makes no new entry
        //     and answers `duplicate`, naming the entry that carries the content and carrying its
        //     watermark. The head watermark does not move (spec 2.3 and 3.3).
        //
        //     The check comes after the scope check and the authority check, so that the tower
        //     does not tell an issuer that an entry of this content exists when the issuer may
        //     not know of it. The comparison itself needs the identity key, so answering
        //     `duplicate` would tell that the key is present in this repository.
        $duplicateOf = $this->duplicateOfContent($repository, $entry);
        if ($duplicateOf !== null) {
            return PushResult::duplicate($entry, (int) $duplicateOf->watermark, $duplicateOf->id);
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
        $version = $this->checkExpectedVersion($repository, $entry);
        if ($version !== null) {
            return $version;
        }

        // An operation that carries a claim epoch is fenced by that epoch (spec 3.5). The
        // fencing applies to every operation that takes an epoch, not to the reports alone: a
        // holder that lost the claim to a later claim must not be able to file anything under
        // the old epoch. The kinds that carry an epoch are the submissions that belong to a
        // claim: the report and the evidence of the report.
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
     * The entry that carries the same content as the given entry, or null when there is none.
     *
     * The identity of the content is the triple of the kind, the identity key and the content
     * hash (spec 2.3). The identity key is defined per kind: a milestone is the pair of its
     * domain id and its slug, a ticket is its ticket id and a domain is the domain id of its
     * payload. A kind without a key has no key at all, so every entry of it is a new entry.
     *
     * The search covers the whole history of the ledger (TOWER-9-REPUBLISH design 10, D-8): an
     * old identity may be published again at any time.
     *
     * @param Entry $entry The entry that is being inspected.
     */
    private function duplicateOfContent(ILedgerRepository $repository, Entry $entry): ?Entry
    {
        $identityKey = IdentityKey::of($entry);
        if ($identityKey === null) {
            return null;
        }
        return $repository->findByIdentityKey($entry->kind, $identityKey, $entry->sha256);
    }

    /**
     * The optimistic concurrency of a state transition entry (spec 3.6).
     *
     * A state transition carries the version the client believes to be current. The tower refuses
     * the entry when that belief does not hold, and it never retries and never overwrites on its
     * own. A transition that carries no expected version at all is refused as well, because the
     * client cannot have seen the current state.
     *
     * The check applies to the entries that carry a state transition. An entry of another kind
     * that happens to carry an expected version is not a transition and is not guarded by it.
     *
     * @return PushResult|null The rejection, or null when the entry may proceed.
     */
    private function checkExpectedVersion(ILedgerRepository $repository, Entry $entry): ?PushResult
    {
        if (!$entry->isStateTransition()) {
            return null;
        }
        if (!$entry->hasWellFormedExpectedVersion()) {
            return PushResult::rejected(
                $entry,
                RejectionReason::MISSING_EXPECTED_VERSION,
                'A state transition entry carries the version the client believes to be current.',
            );
        }
        if ($entry->ticketId === null) {
            // A transition without a target ticket changes no ticket, so there is no version to
            // compare against. The entry is malformed in that case.
            return PushResult::rejected(
                $entry,
                RejectionReason::INVALID_ENTRY,
                'A state transition entry belongs to a ticket.',
            );
        }

        $expected = $entry->expectedVersion();
        $current = $repository->versionOfTicket($entry->ticketId);
        $version = new TicketVersion($current ?? TicketVersion::INITIAL);
        if (!$version->accepts($expected)) {
            return PushResult::rejected(
                $entry,
                RejectionReason::VERSION_MISMATCH,
                'The expected version does not match the current version of the ticket.',
                null,
                $expected,
                $version->current,
            );
        }
        return null;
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
}
