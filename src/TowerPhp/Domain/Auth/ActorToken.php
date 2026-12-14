<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Auth;

/**
 * An actor token of a node (spec 5.2).
 *
 * The token is 256 bit and opaque. The tower holds only the SHA-256 hash of the token and never
 * the value itself. The token expires after 90 days.
 */
final class ActorToken
{
    /** The number of days a token stays valid. */
    public const VALIDITY_DAYS = 90;

    /** The number of bytes of the random part of a token. 32 bytes are 256 bit. */
    public const ENTROPY_BYTES = 32;

    /**
     * @param string $actorId The actor the token belongs to.
     * @param string $tokenHash The lowercase hexadecimal SHA-256 hash of the token.
     * @param string $nodeId The node the token belongs to.
     * @param \DateTimeImmutable $expiresAt The instant the token expires at.
     * @param bool $revoked Whether the token was revoked.
     */
    public function __construct(
        public readonly string $actorId,
        public readonly string $tokenHash,
        public readonly string $nodeId,
        public readonly \DateTimeImmutable $expiresAt,
        public readonly bool $revoked = false,
    ) {
    }

    /**
     * Issues a token: the value is returned to the caller once, and only its hash is kept.
     *
     * @param string $actorId The actor the token belongs to.
     * @param string $nodeId The node the token belongs to.
     * @param \DateTimeImmutable $now The instant the token is issued at.
     *
     * @return array{token: ActorToken, value: string} The token record and the value that is
     *                                                  shown to the receiver only.
     */
    public static function issue(string $actorId, string $nodeId, \DateTimeImmutable $now): array
    {
        $value = bin2hex(random_bytes(self::ENTROPY_BYTES));
        $token = new self(
            $actorId,
            hash('sha256', $value),
            $nodeId,
            $now->add(new \DateInterval('P' . self::VALIDITY_DAYS . 'D')),
        );
        return ['token' => $token, 'value' => $value];
    }

    /**
     * Whether the token is usable at the given instant.
     */
    public function isUsableAt(\DateTimeImmutable $now): bool
    {
        return !$this->revoked && $now < $this->expiresAt;
    }

    /**
     * The hash of a token value. The tower compares hashes, never values.
     */
    public static function hashOf(string $value): string
    {
        return hash('sha256', $value);
    }
}
