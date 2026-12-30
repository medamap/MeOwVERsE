<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Lease;

/**
 * The lease cannot be extended.
 *
 * The refusal carries a reason code, so that the client can tell the reasons apart: a lease
 * that does not exist, a lease that another actor holds, a request that carries no epoch and a
 * request that carries an epoch older than the one of the lease are four different situations.
 */
final class LeaseExtensionRefusedException extends \RuntimeException
{
    /**
     * @param string $reason The reason code of the refusal.
     * @param string $message The human readable detail of the refusal.
     */
    public function __construct(
        public readonly string $reason,
        string $message,
    ) {
        parent::__construct($message);
    }
}
