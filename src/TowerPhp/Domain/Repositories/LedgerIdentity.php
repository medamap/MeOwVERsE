<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Repositories;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;

/**
 * The merged view of one identity of the ledger (TOWER-7-DISCLOSURE-4).
 *
 * The ledger is append only: publishing a ticket or a milestone again adds another entry, and it
 * never rewrites the entry that came before. The publish contract has always been "the newest
 * entry is the current state; re-publishing updates in place", so the front reads an identity, not
 * an entry.
 *
 * This class is that read: the entries of one identity, collapsed into one. Every field is taken
 * from the newest entry that carries it, which is the semantics of `stateOfTicket()` applied
 * uniformly. An entry that omits a field does not erase it.
 *
 * The identity of a ticket is its ticket id. The identity of a milestone is the pair of its
 * domain id and its slug.
 */
final class LedgerIdentity
{
    /**
     * @param Entry[] $entries The entries of the identity, oldest first.
     * @param string|null $ticketId The identity of the ticket, or null for a milestone.
     * @param string|null $domainId The domain the identity belongs to.
     * @param string|null $slug The slug of the milestone, or null for a ticket.
     */
    private function __construct(
        public readonly array $entries,
        public readonly ?string $ticketId,
        public readonly ?string $domainId,
        public readonly ?string $slug,
    ) {
    }

    /**
     * The merged view of a ticket, built from its entries.
     *
     * @param Entry[] $entries The entries of the ticket, oldest first.
     */
    public static function ofTicket(array $entries, ?string $domainId = null): self
    {
        $ticketId = null;
        foreach ($entries as $entry) {
            if ($entry->ticketId !== null && $entry->ticketId !== '') {
                $ticketId = $entry->ticketId;
                break;
            }
        }
        return new self($entries, $ticketId, $domainId, null);
    }

    /**
     * The merged view of a milestone, built from its entries.
     *
     * @param Entry[] $entries The entries of the milestone, oldest first.
     */
    public static function ofMilestone(array $entries, string $domainId, string $slug): self
    {
        return new self($entries, null, $domainId, $slug);
    }

    /** The number of the entries the identity holds. */
    public function count(): int
    {
        return count($this->entries);
    }

    /**
     * The newest entry of the identity, or null when the identity holds none.
     *
     * The newest entry is the one with the highest watermark. The watermark is the ledger order of
     * the repository, so it is the order the front reads the identity in.
     */
    public function newest(): ?Entry
    {
        $newest = null;
        foreach ($this->entries as $entry) {
            if ($newest === null || (int) $entry->watermark >= (int) $newest->watermark) {
                $newest = $entry;
            }
        }
        return $newest;
    }

    /**
     * The oldest entry of the identity, or null when the identity holds none.
     *
     * The oldest entry is the one that registered the identity. It carries the identity of the
     * page: the id, the kind and the moment it was made at.
     */
    public function oldest(): ?Entry
    {
        $oldest = null;
        foreach ($this->entries as $entry) {
            if ($oldest === null || (int) $entry->watermark <= (int) $oldest->watermark) {
                $oldest = $entry;
            }
        }
        return $oldest;
    }

    /**
     * The text a field of the identity holds, or null when no entry carries it.
     *
     * The newest entry that carries the field wins. An entry that omits the field does not erase
     * it: the search walks the entries from the newest to the oldest and stops at the first one
     * that carries the field.
     *
     * @param string $name The name of the field in the payload of an entry.
     */
    public function textOf(string $name): ?string
    {
        $entries = $this->entries;
        // The newest first. The entries of an identity are held oldest first.
        usort(
            $entries,
            static fn (Entry $left, Entry $right): int => (int) $right->watermark <=> (int) $left->watermark,
        );
        foreach ($entries as $entry) {
            $value = $entry->payload[$name] ?? null;
            if (is_string($value) && $value !== '') {
                return $value;
            }
        }
        return null;
    }

    /**
     * The boolean a field of the identity holds, or false when no entry carries it.
     *
     * The rule is the one of `textOf()`: the newest entry that carries the field wins, and an
     * entry that omits the field does not erase it. The field is read only when it carries a
     * boolean: a value of another type is not a boolean and does not carry the field.
     *
     * The mark of the deletion of a milestone is read this way (TOWER-9-REPUBLISH design 9.2):
     * the state of the deletion is the value of the newest entry that carries the mark, and the
     * absence of the mark is the absence of the deletion.
     *
     * @param string $name The name of the field in the payload of an entry.
     */
    public function boolOf(string $name): bool
    {
        $entries = $this->entries;
        // The newest first. The entries of an identity are held oldest first.
        usort(
            $entries,
            static fn (Entry $left, Entry $right): int => (int) $right->watermark <=> (int) $left->watermark,
        );
        foreach ($entries as $entry) {
            $value = $entry->payload[$name] ?? null;
            if (is_bool($value)) {
                return $value;
            }
        }
        return false;
    }

    /**
     * The labels the identity holds, or an empty list when it carries none.
     *
     * The labels are carried by the entries of the identity. Every entry that carries labels
     * contributes them, and a label is counted once.
     *
     * @return array<int, string>
     */
    public function labels(): array
    {
        $labels = [];
        foreach ($this->entries as $entry) {
            $value = $entry->payload['labels'] ?? null;
            if (!is_array($value)) {
                continue;
            }
            foreach ($value as $label) {
                if (is_string($label) && $label !== '') {
                    $labels[$label] = true;
                }
            }
        }
        return array_keys($labels);
    }

    /**
     * The moment the identity was made at, or null when no entry carries one.
     *
     * The moment is the one of the oldest entry: it is the moment the identity came to be, and
     * the page of the identity shows it.
     */
    public function createdAt(): ?string
    {
        $oldest = $this->oldest();
        if ($oldest === null || $oldest->createdAt === null) {
            return null;
        }
        return $oldest->createdAt;
    }

    /**
     * The watermark of the identity, or zero when it holds no entry.
     *
     * The watermark is the one of the newest entry: it is the place of the identity in the ledger.
     */
    public function watermark(): int
    {
        $newest = $this->newest();
        return $newest === null ? 0 : (int) $newest->watermark;
    }

    /**
     * The kind of the identity, or an empty string when it holds no entry.
     */
    public function kind(): string
    {
        $oldest = $this->oldest();
        return $oldest === null ? '' : $oldest->kind;
    }

    /**
     * The id of the entry that registered the identity, or an empty string when it holds no entry.
     */
    public function id(): string
    {
        $oldest = $this->oldest();
        return $oldest === null ? '' : $oldest->id;
    }
}
