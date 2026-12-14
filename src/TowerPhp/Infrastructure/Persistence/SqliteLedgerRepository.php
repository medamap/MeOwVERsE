<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Persistence;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Entries\EntryKind;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Repositories\RepositoryDescriptor;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainNode;
use MeOwVERsE\TowerPhp\Domain\Scope\DomainTree;
use MeOwVERsE\TowerPhp\Domain\Scope\Lease;
use MeOwVERsE\TowerPhp\Domain\Visibility\VisibilityRule;
use MeOwVERsE\TowerPhp\Domain\Visibility\VisibilitySubject;

/**
 * The SQLite implementation of the ledger of one repository.
 *
 * The ledger is append only. The acceptance of an entry and the assignment of its watermark
 * happen inside one transaction, so two writers of the same repository never receive the same
 * watermark.
 */
final class SqliteLedgerRepository implements ILedgerRepository
{
    private ?RepositoryDescriptor $descriptor = null;

    public function __construct(
        private readonly TowerDatabase $database,
        private readonly string $repository,
    ) {
    }

    /** The name of the repository, without the .mewmew suffix. */
    public function name(): string
    {
        return $this->repository;
    }

    public function descriptor(): RepositoryDescriptor
    {
        if ($this->descriptor !== null) {
            return $this->descriptor;
        }
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM repositories WHERE name = :name'
        );
        $statement->execute([':name' => $this->repository]);
        $row = $statement->fetch();
        if ($row === false) {
            throw new \RuntimeException('The repository ' . $this->repository . ' does not exist.');
        }
        $this->descriptor = new RepositoryDescriptor(
            (string) $row['name'],
            (string) $row['display_name'],
            self::decodeList((string) $row['scope_domain_ids']),
            self::decodeList((string) $row['authority_domain_ids']),
            self::decodeList((string) $row['protocol_versions']),
            (string) $row['created_by'],
            (string) $row['created_at'],
            $row['parent_repository'] === null ? null : (string) $row['parent_repository'],
        );
        return $this->descriptor;
    }

    /**
     * Creates the repository with its descriptor and its root domain node.
     *
     * The root node is created together with the repository (domain design 2.1). The caller
     * supplies the identity of the root domain.
     */
    public function create(
        string $displayName,
        string $rootDomainId,
        string $createdBy,
        string $createdAt,
        array $scopeDomainIds,
        array $authorityDomainIds,
        array $protocolVersions,
    ): RepositoryDescriptor {
        $scope = $scopeDomainIds === [] ? [$rootDomainId] : $scopeDomainIds;
        $authority = $authorityDomainIds === [] ? [$rootDomainId] : $authorityDomainIds;

        $this->database->connection()->prepare(
            'INSERT OR IGNORE INTO repositories
                (name, display_name, scope_domain_ids, authority_domain_ids, protocol_versions,
                 parent_repository, created_by, created_at, head_watermark, claim_epoch)
             VALUES (:name, :display_name, :scope, :authority, :versions, NULL, :created_by, :created_at, 0, 0)'
        )->execute([
            ':name' => $this->repository,
            ':display_name' => $displayName,
            ':scope' => json_encode($scope),
            ':authority' => json_encode($authority),
            ':versions' => json_encode($protocolVersions),
            ':created_by' => $createdBy,
            ':created_at' => $createdAt,
        ]);

        $this->database->connection()->prepare(
            'INSERT OR IGNORE INTO domain_nodes
                (repository, domain_id, parent_domain_id, slug, display_name, state, authority_repository)
             VALUES (:repository, :domain_id, NULL, :slug, :display_name, :state, :authority)'
        )->execute([
            ':repository' => $this->repository,
            ':domain_id' => $rootDomainId,
            ':slug' => '',
            ':display_name' => $displayName,
            ':state' => DomainNode::STATE_ACTIVE,
            ':authority' => $this->repository . '.mewmew',
        ]);

        $this->descriptor = null;
        return $this->descriptor();
    }

    public function entriesAfter(int $since): array
    {
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM entries WHERE repository = :repository AND watermark > :since ORDER BY watermark'
        );
        $statement->execute([':repository' => $this->repository, ':since' => $since]);
        $entries = [];
        foreach ($statement->fetchAll() as $row) {
            $entries[] = self::toEntry($row);
        }
        return $entries;
    }

    public function findById(string $id): ?Entry
    {
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM entries WHERE repository = :repository AND id = :id'
        );
        $statement->execute([':repository' => $this->repository, ':id' => $id]);
        $row = $statement->fetch();
        return $row === false ? null : self::toEntry($row);
    }

    public function append(Entry $entry): Entry
    {
        return $this->database->transaction(function () use ($entry): Entry {
            $connection = $this->database->connection();
            // The statement is prepared and executed, because exec() binds no parameter: the
            // placeholder would reach SQLite as a literal and no row would match.
            $connection->prepare(
                'UPDATE repositories SET head_watermark = head_watermark + 1 WHERE name = :name'
            )->execute([':name' => $this->repository]);
            $statement = $connection->prepare(
                'SELECT head_watermark FROM repositories WHERE name = :name'
            );
            $statement->execute([':name' => $this->repository]);
            $watermark = (int) $statement->fetchColumn();

            $domainId = $this->domainOfEntry($entry);
            $statement = $connection->prepare(
                'INSERT INTO entries
                    (repository, id, watermark, kind, ticket_id, actor_id, created_at, payload, sha256, domain_id)
                 VALUES (:repository, :id, :watermark, :kind, :ticket_id, :actor_id, :created_at, :payload, :sha256, :domain_id)'
            );
            $statement->execute([
                ':repository' => $this->repository,
                ':id' => $entry->id,
                ':watermark' => $watermark,
                ':kind' => $entry->kind,
                ':ticket_id' => $entry->ticketId,
                ':actor_id' => $entry->actorId,
                ':created_at' => $entry->createdAt,
                ':payload' => json_encode($entry->payload, JSON_UNESCAPED_UNICODE),
                ':sha256' => $entry->sha256,
                ':domain_id' => $domainId,
            ]);

            $this->recordNames($entry);
            $this->recordDomainState($entry);
            $this->recordTicket($entry);
            $this->recordVisibilityRule($entry);
            $this->recordStateTransition($entry);

            return new Entry(
                $entry->id,
                $entry->kind,
                $entry->ticketId,
                $entry->actorId,
                $entry->createdAt,
                $entry->payload,
                $entry->sha256,
                $watermark,
            );
        });
    }

    public function headWatermark(): int
    {
        $statement = $this->database->connection()->prepare(
            'SELECT head_watermark FROM repositories WHERE name = :name'
        );
        $statement->execute([':name' => $this->repository]);
        return (int) $statement->fetchColumn();
    }

    public function domainTree(): DomainTree
    {
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM domain_nodes WHERE repository = :repository'
        );
        $statement->execute([':repository' => $this->repository]);
        $nodes = [];
        foreach ($statement->fetchAll() as $row) {
            $nodes[] = new DomainNode(
                (string) $row['domain_id'],
                $row['parent_domain_id'] === null ? null : (string) $row['parent_domain_id'],
                (string) $row['slug'],
                (string) $row['display_name'],
                (string) $row['state'],
                (string) $row['authority_repository'],
            );
        }
        return new DomainTree($nodes);
    }

    public function domainOfTicket(string $ticketId): ?string
    {
        $statement = $this->database->connection()->prepare(
            'SELECT domain_id FROM ticket_domains WHERE repository = :repository AND ticket_id = :ticket_id'
        );
        $statement->execute([':repository' => $this->repository, ':ticket_id' => $ticketId]);
        $value = $statement->fetchColumn();
        return $value === false ? null : (string) $value;
    }

    public function domainOfEntry(Entry $entry): ?string
    {
        // The attribution follows the table of the domain design 2.3.
        if ($entry->kind === EntryKind::DOMAIN) {
            return $entry->declaredDomainId();
        }
        $declared = $entry->declaredDomainId();
        if ($declared !== null) {
            return $declared;
        }
        if ($entry->kind === EntryKind::BOUNDARY) {
            // A boundary entry belongs to both of its domains. The tower records the source
            // domain; the target is resolved when the authority is inspected.
            $source = $entry->payload['source_domain_id'] ?? null;
            return is_string($source) ? $source : null;
        }
        if ($entry->kind === EntryKind::NODE || $entry->kind === EntryKind::EVENT) {
            return null;
        }
        if ($entry->ticketId !== null) {
            return $this->domainOfTicket($entry->ticketId);
        }
        return null;
    }

    public function versionOfTicket(string $ticketId): ?int
    {
        $statement = $this->database->connection()->prepare(
            'SELECT version FROM ticket_domains WHERE repository = :repository AND ticket_id = :ticket_id'
        );
        $statement->execute([':repository' => $this->repository, ':ticket_id' => $ticketId]);
        $value = $statement->fetchColumn();
        return $value === false ? null : (int) $value;
    }

    public function advanceTicketVersion(string $ticketId): void
    {
        // The version only moves forward: a transition that the tower accepted moves the ticket
        // to the next version and never back (spec 3.6).
        $this->database->connection()->prepare(
            'UPDATE ticket_domains SET version = version + 1
              WHERE repository = :repository AND ticket_id = :ticket_id'
        )->execute([
            ':repository' => $this->repository,
            ':ticket_id' => $ticketId,
        ]);
    }

    public function claimEpochOfTicket(string $ticketId): ?int
    {
        $statement = $this->database->connection()->prepare(
            'SELECT claim_epoch FROM ticket_domains WHERE repository = :repository AND ticket_id = :ticket_id'
        );
        $statement->execute([':repository' => $this->repository, ':ticket_id' => $ticketId]);
        $value = $statement->fetchColumn();
        return $value === false ? null : (int) $value;
    }

    public function recordClaimEpochOfTicket(string $ticketId, int $claimEpoch): void
    {
        // The epoch of a ticket only moves forward: a claim that carries an older epoch never
        // takes the place of a newer one (spec 3.5).
        $this->database->connection()->prepare(
            'UPDATE ticket_domains SET claim_epoch = :epoch
              WHERE repository = :repository AND ticket_id = :ticket_id AND claim_epoch < :epoch'
        )->execute([
            ':epoch' => $claimEpoch,
            ':repository' => $this->repository,
            ':ticket_id' => $ticketId,
        ]);
    }

    public function slugsUnder(string $parentDomainId): array
    {
        // The child domains of a node. The milestones of the node are read apart, because only
        // the collision of a child domain slug with a milestone slug is forbidden (domain
        // design 3.3).
        $statement = $this->database->connection()->prepare(
            'SELECT slug FROM names WHERE repository = :repository AND parent_id = :parent AND kind = :kind'
        );
        $statement->execute([
            ':repository' => $this->repository,
            ':parent' => $parentDomainId,
            ':kind' => EntryKind::DOMAIN,
        ]);
        $slugs = [];
        foreach ($statement->fetchAll() as $row) {
            $slugs[(string) $row['slug']] = true;
        }
        return $slugs;
    }

    public function milestoneSlugsOf(string $domainId): array
    {
        $statement = $this->database->connection()->prepare(
            'SELECT slug FROM names WHERE repository = :repository AND parent_id = :parent AND kind = :kind'
        );
        $statement->execute([
            ':repository' => $this->repository,
            ':parent' => $domainId,
            ':kind' => EntryKind::MILESTONE,
        ]);
        $slugs = [];
        foreach ($statement->fetchAll() as $row) {
            $slugs[(string) $row['slug']] = true;
        }
        return $slugs;
    }

    public function visibilityRules(): array
    {
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM visibility_rules WHERE repository = :repository ORDER BY ordinal'
        );
        $statement->execute([':repository' => $this->repository]);
        $rules = [];
        foreach ($statement->fetchAll() as $row) {
            $rules[] = new VisibilityRule(
                new VisibilitySubject((string) $row['subject_type'], (string) $row['subject_value']),
                (string) $row['value'],
            );
        }
        return $rules;
    }

    public function queueItems(): array
    {
        $statement = $this->database->connection()->prepare(
            'SELECT * FROM entries WHERE repository = :repository AND kind = :kind ORDER BY watermark'
        );
        $statement->execute([':repository' => $this->repository, ':kind' => EntryKind::QUEUE_ITEM]);
        $items = [];
        foreach ($statement->fetchAll() as $row) {
            $items[] = self::toEntry($row);
        }
        return $items;
    }

    public function findActiveLease(string $actorId, \DateTimeImmutable $now): ?Lease
    {
        $statement = $this->database->connection()->prepare(
            "SELECT * FROM leases
              WHERE repository = :repository AND claimed_by = :actor AND state = 'active'
                AND expires_at > :now
              ORDER BY expires_at DESC"
        );
        $statement->execute([
            ':repository' => $this->repository,
            ':actor' => $actorId,
            ':now' => $now->format('Y-m-d\TH:i:s.v\Z'),
        ]);
        $row = $statement->fetch();
        return $row === false ? null : self::toLease($row);
    }

    public function hasActiveLease(string $queueItemId, \DateTimeImmutable $now): bool
    {
        $statement = $this->database->connection()->prepare(
            "SELECT 1 FROM leases
              WHERE repository = :repository AND queue_item_id = :item
                AND state = 'active' AND expires_at > :now LIMIT 1"
        );
        $statement->execute([
            ':repository' => $this->repository,
            ':item' => $queueItemId,
            ':now' => $now->format('Y-m-d\TH:i:s.v\Z'),
        ]);
        return $statement->fetchColumn() !== false;
    }

    public function claimOf(string $queueItemId): ?Entry
    {
        $statement = $this->database->connection()->prepare(
            'SELECT claim_entry_id FROM leases WHERE repository = :repository AND queue_item_id = :item'
        );
        $statement->execute([':repository' => $this->repository, ':item' => $queueItemId]);
        $claimId = $statement->fetchColumn();
        if ($claimId === false || $claimId === null) {
            return null;
        }
        return $this->findById((string) $claimId);
    }

    public function grantLease(Lease $lease): void
    {
        $this->database->connection()->prepare(
            'INSERT INTO leases
                (repository, queue_item_id, claimed_by, claim_epoch, expires_at, claim_entry_id, state)
             VALUES (:repository, :item, :actor, :epoch, :expires, :claim, :state)
             ON CONFLICT (repository, queue_item_id) DO UPDATE SET
                claimed_by = excluded.claimed_by,
                claim_epoch = excluded.claim_epoch,
                expires_at = excluded.expires_at,
                claim_entry_id = excluded.claim_entry_id,
                state = excluded.state'
        )->execute([
            ':repository' => $this->repository,
            ':item' => $lease->queueItemId,
            ':actor' => $lease->claimedBy,
            ':epoch' => $lease->claimEpoch,
            ':expires' => $lease->expiresAt->format('Y-m-d\TH:i:s.v\Z'),
            ':claim' => null,
            ':state' => 'active',
        ]);
    }

    /**
     * Records the claim entry of the lease of a queue item.
     */
    public function attachClaim(string $queueItemId, string $claimEntryId): void
    {
        $this->database->connection()->prepare(
            'UPDATE leases SET claim_entry_id = :claim
              WHERE repository = :repository AND queue_item_id = :item'
        )->execute([
            ':claim' => $claimEntryId,
            ':repository' => $this->repository,
            ':item' => $queueItemId,
        ]);
    }

    public function nextClaimEpoch(): int
    {
        return $this->database->transaction(function (): int {
            $connection = $this->database->connection();
            // The statement is prepared and executed, because exec() binds no parameter: the
            // placeholder would reach SQLite as a literal and no row would match.
            $connection->prepare(
                'UPDATE repositories SET claim_epoch = claim_epoch + 1 WHERE name = :name'
            )->execute([':name' => $this->repository]);
            $statement = $connection->prepare(
                'SELECT claim_epoch FROM repositories WHERE name = :name'
            );
            $statement->execute([':name' => $this->repository]);
            return (int) $statement->fetchColumn();
        });
    }

    /**
     * Expires the leases of the repository. It is the test hook of the lease expiry case.
     *
     * The tower clock is authoritative for the expiry of a lease (spec 4.3). The hook stands in
     * for the passage of the time: it expires the leases that would have expired by the time the
     * clock has moved forward by the duration of a lease. The clock of the host cannot be moved,
     * so the hook moves the deadline instead.
     */
    public function expireLeases(\DateTimeImmutable $now): int
    {
        $deadline = $now->add(new \DateInterval('PT' . Lease::DURATION_SECONDS . 'S'));
        $statement = $this->database->connection()->prepare(
            "UPDATE leases SET state = 'expired'
              WHERE repository = :repository AND state = 'active' AND expires_at <= :now"
        );
        $statement->execute([
            ':repository' => $this->repository,
            ':now' => $deadline->format('Y-m-d\TH:i:s.v\Z'),
        ]);
        return $statement->rowCount();
    }

    /**
     * Records the names the tree uses, so that a collision is found at the registration.
     */
    private function recordNames(Entry $entry): void
    {
        $slug = $entry->declaredSlug();
        if ($slug === null || $slug === '') {
            return;
        }
        if ($entry->kind === EntryKind::DOMAIN) {
            $parent = $entry->declaredParentDomainId() ?? '';
            $this->database->connection()->prepare(
                'INSERT OR IGNORE INTO names (repository, parent_id, slug, kind)
                 VALUES (:repository, :parent, :slug, :kind)'
            )->execute([
                ':repository' => $this->repository,
                ':parent' => $parent,
                ':slug' => $slug,
                ':kind' => EntryKind::DOMAIN,
            ]);
            return;
        }
        if ($entry->kind === EntryKind::MILESTONE) {
            $domain = $entry->declaredDomainId() ?? '';
            $this->database->connection()->prepare(
                'INSERT OR IGNORE INTO names (repository, parent_id, slug, kind)
                 VALUES (:repository, :parent, :slug, :kind)'
            )->execute([
                ':repository' => $this->repository,
                ':parent' => $domain,
                ':slug' => $slug,
                ':kind' => EntryKind::MILESTONE,
            ]);
        }
    }

    /**
     * Records the state of the domain, so that a frozen domain is known.
     */
    private function recordDomainState(Entry $entry): void
    {
        if ($entry->kind !== EntryKind::DOMAIN) {
            return;
        }
        $domainId = $entry->declaredDomainId();
        if ($domainId === null) {
            return;
        }
        $state = $entry->declaredState() ?? DomainNode::STATE_ACTIVE;
        $slug = $entry->declaredSlug() ?? '';
        $displayName = $entry->payload['display_name'] ?? '';
        $authority = $entry->declaredAuthorityRepository() ?? ($this->repository . '.mewmew');
        $parent = $entry->declaredParentDomainId();

        $this->database->connection()->prepare(
            'INSERT INTO domain_nodes
                (repository, domain_id, parent_domain_id, slug, display_name, state, authority_repository)
             VALUES (:repository, :domain_id, :parent, :slug, :display_name, :state, :authority)
             ON CONFLICT (repository, domain_id) DO UPDATE SET
                parent_domain_id = excluded.parent_domain_id,
                slug = excluded.slug,
                display_name = excluded.display_name,
                state = excluded.state,
                authority_repository = excluded.authority_repository'
        )->execute([
            ':repository' => $this->repository,
            ':domain_id' => $domainId,
            ':parent' => $parent,
            ':slug' => $slug,
            ':display_name' => is_string($displayName) ? $displayName : '',
            ':state' => $state,
            ':authority' => $authority,
        ]);

        if ($parent === null) {
            // The repository is created with a placeholder root whose identity is derived from
            // the name of the repository. A domain entry that declares itself the root takes
            // that place, so that the tree has exactly one root (domain design 2.1).
            $this->removePlaceholderRoot($domainId);
        }
    }

    /**
     * Removes the placeholder root of the repository, unless it is the domain itself.
     *
     * The placeholder root is the node the repository was created with. Its identity is derived
     * from the name of the repository, so it is never the identity of a domain the clients use.
     *
     * @param string $rootDomainId The identity of the domain that declares itself the root.
     */
    private function removePlaceholderRoot(string $rootDomainId): void
    {
        $placeholder = SqliteRepositoryRegistry::rootDomainIdOf($this->repository);
        if ($placeholder === $rootDomainId) {
            return;
        }
        $this->database->connection()->prepare(
            'DELETE FROM domain_nodes
              WHERE repository = :repository AND domain_id = :domain AND parent_domain_id IS NULL'
        )->execute([
            ':repository' => $this->repository,
            ':domain' => $placeholder,
        ]);
    }

    /**
     * Records the domain of a ticket and the version of its state.
     */
    private function recordTicket(Entry $entry): void
    {
        if ($entry->kind !== EntryKind::TICKET || $entry->ticketId === null) {
            return;
        }
        $domainId = $entry->declaredDomainId();
        if ($domainId === null) {
            return;
        }
        $this->database->connection()->prepare(
            'INSERT INTO ticket_domains (repository, ticket_id, domain_id, version, claim_epoch)
             VALUES (:repository, :ticket, :domain, 1, 0)
             ON CONFLICT (repository, ticket_id) DO UPDATE SET domain_id = excluded.domain_id'
        )->execute([
            ':repository' => $this->repository,
            ':ticket' => $entry->ticketId,
            ':domain' => $domainId,
        ]);
    }

    /**
     * Moves the ticket of an accepted state transition to its next version.
     *
     * The tower is the authority of the state transition (spec 4.1), so the version of the ticket
     * moves when the tower records the transition. The move happens in the same transaction as the
     * append, so a version and the transition that caused it are recorded together or not at all.
     *
     * A transition whose ticket the ledger does not know changes no version: the ticket is
     * registered by its own ticket entry, and a transition that arrives before it is not a
     * transition of a known state.
     */
    private function recordStateTransition(Entry $entry): void
    {
        if (!EntryKind::isStateTransition($entry->kind) || $entry->ticketId === null) {
            return;
        }
        $this->advanceTicketVersion($entry->ticketId);
    }

    /**
     * Records a visibility rule the ledger carries.
     */
    private function recordVisibilityRule(Entry $entry): void
    {
        if ($entry->kind !== EntryKind::VISIBILITY_RULE) {
            return;
        }
        $subject = $entry->payload['subject'] ?? null;
        $value = $entry->payload['value'] ?? null;
        if (!is_array($subject) || !is_string($value)) {
            return;
        }
        $type = $subject['type'] ?? '';
        $subjectValue = $subject['value'] ?? '';
        if (!is_string($type) || !is_string($subjectValue)) {
            return;
        }
        $statement = $this->database->connection()->prepare(
            'SELECT COALESCE(MAX(ordinal), 0) + 1 FROM visibility_rules WHERE repository = :repository'
        );
        $statement->execute([':repository' => $this->repository]);
        $ordinal = (int) $statement->fetchColumn();
        $this->database->connection()->prepare(
            'INSERT INTO visibility_rules
                (repository, ordinal, subject_type, subject_value, value)
             VALUES (:repository, :ordinal, :type, :subject, :value)'
        )->execute([
            ':repository' => $this->repository,
            ':ordinal' => $ordinal,
            ':type' => $type,
            ':subject' => $subjectValue,
            ':value' => $value,
        ]);
    }

    /**
     * Reads an entry from a row of the entries table.
     *
     * @param array<string, mixed> $row The row.
     */
    private static function toEntry(array $row): Entry
    {
        $payload = json_decode((string) $row['payload'], true, 512, JSON_THROW_ON_ERROR);
        return new Entry(
            (string) $row['id'],
            (string) $row['kind'],
            $row['ticket_id'] === null ? null : (string) $row['ticket_id'],
            $row['actor_id'] === null ? null : (string) $row['actor_id'],
            $row['created_at'] === null ? null : (string) $row['created_at'],
            is_array($payload) ? $payload : [],
            (string) $row['sha256'],
            (int) $row['watermark'],
        );
    }

    /**
     * Reads a lease from a row of the leases table.
     *
     * @param array<string, mixed> $row The row.
     */
    private static function toLease(array $row): Lease
    {
        return new Lease(
            (string) $row['queue_item_id'],
            (string) $row['claimed_by'],
            (int) $row['claim_epoch'],
            new \DateTimeImmutable((string) $row['expires_at']),
        );
    }

    /**
     * Decodes a list of strings the descriptor stores as JSON.
     *
     * @return array<int, string>
     */
    private static function decodeList(string $json): array
    {
        $decoded = json_decode($json, true);
        if (!is_array($decoded)) {
            return [];
        }
        $values = [];
        foreach ($decoded as $value) {
            if (is_string($value)) {
                $values[] = $value;
            }
        }
        return $values;
    }
}
