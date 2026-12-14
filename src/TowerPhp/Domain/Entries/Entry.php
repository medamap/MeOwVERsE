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
     *
     * The expected version of a state transition is the version the client believes to be current
     * (spec 3.6). It travels in the payload of the entry, because the payload is what the sha256
     * covers: the expected version is part of the content of the transition and therefore part of
     * its identity.
     */
    public function expectedVersion(): ?int
    {
        $value = $this->payload['expected_version'] ?? null;
        return is_int($value) ? $value : null;
    }

    /**
     * Whether the entry is a state transition, which is the kind that carries an expected version.
     */
    public function isStateTransition(): bool
    {
        return EntryKind::isStateTransition($this->kind);
    }

    /**
     * Whether the entry carries a well formed expected version.
     *
     * A state transition entry carries the version its client believes to be current (spec 3.6).
     * The member must be an integer: a value of another type is a malformed entry, not a missing
     * expected version, because the client did send the member.
     */
    public function hasWellFormedExpectedVersion(): bool
    {
        if (!array_key_exists('expected_version', $this->payload)) {
            return false;
        }
        return is_int($this->payload['expected_version']);
    }

    /**
     * The reason the entry itself is malformed, or null when the entry is well formed.
     *
     * The entry carries an id, a kind the tower knows, a sha256 and a payload that is a JSON
     * object (spec 2.1 and 2.2). An entry that breaks one of those rules cannot be recorded, so
     * it is rejected as an invalid entry rather than accepted with a broken identity.
     */
    public function malformation(): ?string
    {
        if (trim($this->id) === '') {
            return 'The entry carries no id.';
        }
        if (trim($this->kind) === '') {
            return 'The entry carries no kind.';
        }
        if (!EntryKind::isKnown($this->kind)) {
            return 'The kind ' . $this->kind . ' is not one the tower knows.';
        }
        if (trim($this->sha256) === '') {
            return 'The entry carries no sha256.';
        }
        if (!$this->payloadIsObject) {
            return 'The payload of the entry must be a JSON object.';
        }
        return null;
    }

    /**
     * Whether the payload of the entry is a JSON object.
     *
     * The payload of an entry is a JSON object (spec 2.1). A JSON array is not a payload the tower
     * can hash into a canonical form, so such an entry is malformed rather than accepted.
     */
    private bool $payloadIsObject = true;

    /**
     * Reads an entry from the wire form.
     *
     * The wire form of an entry is the entry itself without the watermark. An entry whose shape
     * the tower cannot accept is not refused here: it becomes an entry that the inspection of the
     * push rejects with the reason invalid_entry, so that one malformed entry does not fail the
     * whole batch (spec 3.3).
     *
     * @param array<string, mixed> $wire The decoded request body.
     */
    public static function fromWire(array $wire): self
    {
        $payload = $wire['payload'] ?? [];
        $entry = new self(
            self::text($wire, 'id') ?? '',
            self::text($wire, 'kind') ?? '',
            self::text($wire, 'ticket_id'),
            self::text($wire, 'actor_id'),
            self::text($wire, 'created_at'),
            is_array($payload) ? $payload : [],
            strtolower(self::text($wire, 'sha256') ?? ''),
        );
        $entry->payloadIsObject = is_array($payload) && self::isObjectMember($wire, 'payload');
        return $entry;
    }

    /**
     * Whether the member of the wire form is a JSON object rather than a JSON array.
     *
     * The decoded request body keeps the two apart, because the body is decoded with the objects
     * of PHP as associative arrays and the arrays of JSON as lists. A member whose value is a
     * non empty list is a JSON array; every other value is a JSON object.
     *
     * @param array<string, mixed> $wire The decoded request body.
     */
    private static function isObjectMember(array $wire, string $name): bool
    {
        $value = $wire[$name] ?? null;
        if (!is_array($value)) {
            return false;
        }
        return $value === [] || array_keys($value) !== range(0, count($value) - 1);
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
