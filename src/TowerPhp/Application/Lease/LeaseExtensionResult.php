<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Lease;

use MeOwVERsE\TowerPhp\Domain\Scope\LeaseExtension;

/**
 * The result of a lease extension.
 *
 * The result carries the lease as it is after the extension and the head watermark of the
 * repository. An extension does not append anything to the ledger, so the watermark does not
 * move: the extension is a change of the state of the lease, not a new entry.
 */
final class LeaseExtensionResult
{
    /**
     * @param LeaseExtension $extension The lease after the extension.
     * @param int $headWatermark The current head watermark of the repository.
     */
    public function __construct(
        public readonly LeaseExtension $extension,
        public readonly int $headWatermark,
    ) {
    }
}
