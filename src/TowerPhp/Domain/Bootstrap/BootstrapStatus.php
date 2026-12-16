<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Bootstrap;

/**
 * The answer of the question whether a tower may still be initialized (TOWER-M2 design 3.2.2).
 *
 * The status holds two facts and nothing else: whether the bootstrap credential may be used, and
 * whether an administrator was registered already. It holds no password, no path of the
 * configuration file and no part of its content, because the status is readable without a
 * credential (design 3.2.2 and 8.4).
 */
final class BootstrapStatus
{
    /**
     * @param bool $bootstrapAvailable Whether the bootstrap credential is available: the file
     *                                 exists, it is enabled and no administrator was registered.
     * @param bool $administratorRegistered Whether an administrator was registered already.
     */
    public function __construct(
        public readonly bool $bootstrapAvailable,
        public readonly bool $administratorRegistered,
    ) {
    }

    /** The wire form of the status. */
    public function toWire(): array
    {
        return [
            'status' => 'ok',
            'bootstrap_available' => $this->bootstrapAvailable,
            'administrator_registered' => $this->administratorRegistered,
        ];
    }
}
