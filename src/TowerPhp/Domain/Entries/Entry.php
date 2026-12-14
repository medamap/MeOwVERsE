<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Entries;

/**
 * An entry of the ledger.
 *
 * The entry is the unit the tower stores. Its identity is the pair of its id and the sha256 of
 * the canonical form of its payload (spec 2.3). The watermark is assigned by the tower when the
 * entry is accepted and is absent in an entry that is being pushed.
 */
final class Entry
{
    /**
     * @param array<string, mixed> $payload The kind specific content.
     */
    public function __construct(
        public readonly string $id,
        public readonly string $kind,
        public readonly ?string $ticketId,
        public readonly ?string $actorId,
        public readonly ?string $createdAt,
        public readonly array $payload,
        public readonly string $sha256,
        public readonly ?int $watermark = null,
    ) {
    }

    /**
     * Reads an entry from the wire form.
     *
     * The wire form of an entry is the entry itself without the watermark.
     *
     * @param array<string, mixed> $wire The decoded request body.
     */
    public static function fromWire(array $wire): self
    {
        $payload = $wire['payload'] ?? [];
        if (!is_array($payload)) {
            throw new EntryFormatException('The payload of an entry must be a JSON object.');
        }
        return new self(
            self::text($wire, 'id') ?? '',
            self::text($wire, 'kind') ?? '',
            self::text($wire, 'ticket_id'),
            self::text($wire, 'actor_id'),
            self::text($wire, 'created_at'),
            $payload,
            strtolower(self::text($wire, 'sha256') ?? ''),
        );
    }

    /**
     * The wire form of the entry. The watermark is present only when the tower assigned it.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        $wire = [
            'id' => $this->id,
            'kind' => $this->kind,
            'payload' => $this->payload,
            'sha256' => $this->sha256,
        ];
        if ($this->ticketId !== null) {
            $wire['ticket_id'] = $this->ticketId;
        }
        if ($this->actorId !== null) {
            $wire['actor_id'] = $this->actorId;
        }
        if ($this->createdAt !== null) {
            $wire['created_at'] = $this->createdAt;
        }
        if ($this->watermark !== null) {
            $wire['watermark'] = $this->watermark;
        }
        return $wire;
    }

    /**
     * The domain the entry declares in its own payload.
     */
    public function declaredDomainId(): ?string
    {
        $value = $this->payload['domain_id'] ?? null;
        return is_string($value) ? $value : null;
    }

    /**
     * The slug the entry declares in its own payload.
     */
    public function declaredSlug(): ?string
    {
        $value = $this->payload['slug'] ?? null;
        return is_string($value) ? $value : null;
    }

    /**
     * The parent domain the entry declares in its own payload.
     */
    public function declaredParentDomainId(): ?string
    {
        $value = $this->payload['parent_domain_id'] ?? null;
        return is_string($value) ? $value : null;
    }

    /**
     * The authoritative repository the entry declares in its own payload.
     */
    public function declaredAuthorityRepository(): ?string
    {
        $value = $this->payload['authority_repository'] ?? null;
        return is_string($value) ? $value : null;
    }

    /**
     * The expected version the entry carries, when it carries one.
     */
    public function expectedVersion(): ?int
    {
        $value = $this->payload['expected_version'] ?? null;
        return is_int($value) ? $value : null;
    }

    /**
     * The claim epoch the entry carries, when it carries one.
     */
    public function claimEpoch(): ?int
    {
        $value = $this->payload['claim_epoch'] ?? null;
        return is_int($value) ? $value : null;
    }

    /**
     * The state the entry declares for its domain, when it declares one.
     */
    public function declaredState(): ?string
    {
        $value = $this->payload['state'] ?? null;
        return is_string($value) ? $value : null;
    }

    /**
     * Reads a text member of the wire form.
     *
     * @param array<string, mixed> $wire The decoded request body.
     */
    private static function text(array $wire, string $name): ?string
    {
        $value = $wire[$name] ?? null;
        if ($value === null) {
            return null;
        }
        return is_string($value) ? $value : null;
    }
}

/** The entry could not be read. */
final class EntryFormatException extends \RuntimeException
{
}
