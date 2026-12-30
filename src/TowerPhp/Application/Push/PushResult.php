<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Push;

use MeOwVERsE\TowerPhp\Domain\Entries\Entry;

/**
 * The outcome of one entry of a push.
 *
 * The acceptance and the rejection are reported per entry (spec 3.3). A rejected entry does not
 * stop the batch.
 */
final class PushResult
{
    public const STATUS_ACCEPTED = 'accepted';
    public const STATUS_DUPLICATE = 'duplicate';
    public const STATUS_REJECTED = 'rejected';

    /**
     * @param string $id The id of the entry.
     * @param string $status The outcome: accepted, duplicate or rejected.
     * @param string $sha256 The sha256 the tower recorded for the entry.
     * @param int|null $watermark The watermark of the entry. It is present when the entry was
     *                            accepted and when the entry was a duplicate.
     * @param string|null $reason The rejection reason code.
     * @param string|null $detail The human readable detail of the rejection.
     * @param string|null $authorityRepository The repository that holds the authority.
     * @param int|null $expectedVersion The version the client believed to be current.
     * @param int|null $currentVersion The version the tower holds.
     * @param string|null $duplicateOf The id of the entry that carries the same content. It is
     *                                 present when the duplicate is the content idempotency and
     *                                 absent when the duplicate is the one of the id (spec 2.3).
     */
    public function __construct(
        public readonly string $id,
        public readonly string $status,
        public readonly string $sha256,
        public readonly ?int $watermark = null,
        public readonly ?string $reason = null,
        public readonly ?string $detail = null,
        public readonly ?string $authorityRepository = null,
        public readonly ?int $expectedVersion = null,
        public readonly ?int $currentVersion = null,
        public readonly ?string $duplicateOf = null,
    ) {
    }

    /**
     * The wire form of the result.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        $wire = ['id' => $this->id, 'status' => $this->status, 'sha256' => $this->sha256];
        if ($this->watermark !== null) {
            $wire['watermark'] = $this->watermark;
        }
        if ($this->reason !== null) {
            $wire['reason'] = $this->reason;
            $wire['detail'] = $this->detail ?? '';
        }
        if ($this->authorityRepository !== null) {
            $wire['authority_repository'] = $this->authorityRepository;
        }
        if ($this->expectedVersion !== null) {
            $wire['expected_version'] = $this->expectedVersion;
            $wire['current_version'] = $this->currentVersion;
        }
        if ($this->duplicateOf !== null) {
            $wire['duplicate_of'] = $this->duplicateOf;
        }
        return $wire;
    }

    /**
     * The result of an accepted entry.
     */
    public static function accepted(Entry $entry, int $watermark): self
    {
        return new self($entry->id, self::STATUS_ACCEPTED, $entry->sha256, $watermark);
    }

    /**
     * The result of a duplicate entry. The watermark is the one of the first acceptance.
     *
     * The duplicate of the id carries no `duplicate_of`: the entry that carries the content is the
     * entry itself, so naming it would tell nothing. The duplicate of the content names the entry
     * that carries the content, so the two duplicates are told apart by the presence of the
     * member (spec 2.3 and 3.3).
     */
    public static function duplicate(Entry $entry, int $watermark, ?string $duplicateOf = null): self
    {
        return new self(
            $entry->id,
            self::STATUS_DUPLICATE,
            $entry->sha256,
            $watermark,
            null,
            null,
            null,
            null,
            null,
            $duplicateOf,
        );
    }

    /**
     * The result of a rejected entry.
     */
    public static function rejected(
        Entry $entry,
        string $reason,
        string $detail,
        ?string $authorityRepository = null,
        ?int $expectedVersion = null,
        ?int $currentVersion = null,
    ): self {
        return new self(
            $entry->id,
            self::STATUS_REJECTED,
            $entry->sha256,
            null,
            $reason,
            $detail,
            $authorityRepository,
            $expectedVersion,
            $currentVersion,
        );
    }
}
