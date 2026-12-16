<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * One entry of the history of a ticket, as the front shows it (the ticket page of the front).
 *
 * The history of a ticket is the list of the ticket entries of the ledger that belong to it,
 * newest first. The front shows the trail of the work: the status each entry carried, who made it
 * and when.
 *
 * The history holds no payload. The payload of an entry may hold material the visibility rules
 * do not classify, so the front never carries it (spec 9.1). Only the facts the page shows are
 * kept.
 */
final class ProjectionHistoryEntry
{
    /**
     * @param string $id The identity of the entry.
     * @param string $status The status the entry carried. It is empty when the entry carried none.
     * @param string|null $actorId The identity of the actor that made the entry.
     * @param string|null $createdAt The moment the entry was made at.
     * @param int $watermark The watermark of the entry in the ledger.
     */
    public function __construct(
        public readonly string $id,
        public readonly string $status,
        public readonly ?string $actorId = null,
        public readonly ?string $createdAt = null,
        public readonly int $watermark = 0,
    ) {
    }

    /**
     * The wire form of the entry of the history.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        $wire = [
            'id' => $this->id,
            'status' => $this->status,
            'watermark' => $this->watermark,
        ];
        if ($this->actorId !== null) {
            $wire['actor_id'] = $this->actorId;
        }
        if ($this->createdAt !== null) {
            $wire['created_at'] = $this->createdAt;
        }
        return $wire;
    }

    /**
     * Builds an entry of the history out of its wire form (TOWER-10-FRONT-CACHE).
     *
     * @param array<string, mixed> $wire The wire form of the entry.
     *
     * @return ProjectionHistoryEntry|null The entry, or null when the wire form is broken.
     */
    public static function fromWire(array $wire): ?self
    {
        $id = $wire['id'] ?? null;
        $status = $wire['status'] ?? null;
        if (!is_string($id) || !is_string($status)) {
            return null;
        }

        $actorId = $wire['actor_id'] ?? null;
        $createdAt = $wire['created_at'] ?? null;

        return new self(
            $id,
            $status,
            is_string($actorId) && $actorId !== '' ? $actorId : null,
            is_string($createdAt) && $createdAt !== '' ? $createdAt : null,
            (int) ($wire['watermark'] ?? 0),
        );
    }
}
