<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Pull;

use MeOwVERsE\TowerPhp\Domain\Auth\AuthenticatedCaller;
use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;
use MeOwVERsE\TowerPhp\Domain\Scope\Scope;

/**
 * The pull of the ledger of a repository (spec 3.2, domain design 4.1).
 *
 * The response carries the entries after the since watermark and the current head watermark of
 * the repository. The entries are restricted to the scope of the requester.
 *
 * The scope filter is applied to the whole ledger, not to the answer of the tower only: a
 * scoped node never receives the entries of a domain outside its scope. The watermark of the
 * response is the head watermark of the repository, so the watermarks of the delivered entries
 * have gaps. The gap is expected and is not an error (domain design 4.1).
 */
final class PullService
{
    /**
     * Pulls the entries of the repository the caller may see.
     *
     * @param int $since The watermark the caller already holds.
     */
    public function pull(ILedgerRepository $repository, AuthenticatedCaller $caller, int $since): PullResult
    {
        $tree = $repository->domainTree();
        $scope = $this->scopeOf($caller);

        $delivered = [];
        foreach ($repository->entriesAfter($since) as $entry) {
            if (!$this->delivers($scope, $tree, $repository, $entry)) {
                continue;
            }
            $delivered[] = $entry;
        }

        return new PullResult($delivered, $repository->headWatermark());
    }

    /**
     * The scope of the requester.
     *
     * The scope of the node wins over the scope of the repository: a node may hold less than
     * the repository covers (domain design 1.2). A node that has no scope of its own holds
     * everything the repository covers.
     */
    private function scopeOf(AuthenticatedCaller $caller): Scope
    {
        if ($caller->scopeDomainIds === []) {
            return Scope::full();
        }
        return new Scope(Scope::FULL, $caller->scopeDomainIds);
    }

    /**
     * Whether the entry is delivered to the requester.
     *
     * The domain attribution of an entry follows the table of the domain design 2.3. The ledger
     * knows it, because the tower records the attribution at the moment of the acceptance.
     */
    private function delivers(
        Scope $scope,
        DomainTree $tree,
        ILedgerRepository $repository,
        Entry $entry,
    ): bool {
        $domainId = $repository->domainOfEntry($entry);
        if ($domainId === null) {
            // The entries that belong to no domain are the common elements of the repository.
            // They are delivered to every scope (domain design 2.3).
            return true;
        }

        if ($entry->kind === \MeOwVERsE\TowerPhp\Domain\Entries\EntryKind::DOMAIN) {
            // The domain entries of the ancestors are delivered so that the node can rebuild
            // the skeleton of the tree. The child domains of a domain outside the scope are
            // not delivered.
            return $scope->deliversDomainEntry($tree, $domainId);
        }

        return $scope->covers($tree, $domainId);
    }
}
