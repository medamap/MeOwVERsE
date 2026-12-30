<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Bootstrap;

/**
 * The state of the bootstrap of a tower (TOWER-M2 design 2.5).
 *
 * The state is one row of the table `tower_bootstrap_state`. It holds the instant the first
 * administrator was registered, and the instant the bootstrap credential was used. The two are
 * the same instant, because the bootstrap credential exists for the registration of the first
 * administrator and for nothing else.
 *
 * The row is the memory of the tower: it says that an administrator was registered once, even
 * after that administrator was deleted. The bootstrap credential never comes back (design 2.2).
 */
final class BootstrapState
{
    /**
     * @param string|null $administratorRegisteredAt The instant the first administrator was
     *                                                registered, or null when no administrator was
     *                                                registered yet.
     * @param string|null $bootstrapUsedAt The instant the bootstrap credential was used, or null
     *                                      when it was never used.
     */
    public function __construct(
        public readonly ?string $administratorRegisteredAt = null,
        public readonly ?string $bootstrapUsedAt = null,
    ) {
    }

    /** Whether an administrator was registered already. */
    public function administratorRegistered(): bool
    {
        return $this->administratorRegisteredAt !== null;
    }

    /** Whether the bootstrap credential was used already. */
    public function bootstrapUsed(): bool
    {
        return $this->bootstrapUsedAt !== null;
    }
}
