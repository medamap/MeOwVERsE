<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

use MeOwVERsE\TowerPhp\Domain\Front\FrontTarget;
use MeOwVERsE\TowerPhp\Domain\Front\Projection;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Infrastructure\Front\ProjectionCache;

/**
 * The projection of a target, out of the cache when the cache holds it (TOWER-10-FRONT-CACHE).
 *
 * The service stands between the controller of the front and the projection service. It reads the
 * head watermark of the repository, asks the cache for the projection of the target, and builds
 * the projection only when the cache holds none.
 *
 * The cache is fail soft on both sides: a cache that cannot be read, that is broken, or that
 * cannot be written leaves the answer of the tower exactly as it was before the cache existed. A
 * defect of the cache never brings a page down.
 */
final class CachedProjectionService
{
    public function __construct(
        private readonly ProjectionService $projections,
        private readonly ?ProjectionCache $cache = null,
    ) {
    }

    /**
     * The projection of a target, out of the cache when the cache holds it.
     *
     * @param ILedgerRepository $repository The repository the target is in.
     * @param FrontTarget $target The target the projection is built for.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param string $viewer The identity of the viewer, as the level of the projection depends on
     *                        it. It is empty for the anonymous viewer.
     * @param string|null $stage The stage of the account of the viewer
     *                           (TOWER-11-DISCLOSURE-STAGES). It is part of the projection, so
     *                           it is part of the key of the cache too.
     *
     * @return Projection|null The projection, or null when the target addresses nothing.
     */
    public function project(
        ILedgerRepository $repository,
        FrontTarget $target,
        bool $authenticated,
        string $viewer = '',
        ?string $stage = null,
    ): ?Projection {
        if ($this->cache === null) {
            return $this->projections->project($repository, $target, $authenticated, $stage);
        }

        $watermark = $repository->headWatermark();
        $key = $this->cache->key($repository->name(), $target, $authenticated, $viewer, $watermark);

        $cached = $this->cache->read($key);
        if ($cached !== null) {
            $projection = $this->rebuild($target, $cached);
            if ($projection !== null) {
                return $projection;
            }
            // A cache that cannot be read back is as good as no cache at all: the projection is
            // built again below.
        }

        $projection = $this->projections->project($repository, $target, $authenticated, $stage);
        if ($projection === null) {
            return null;
        }

        $this->cache->write($key, $projection->toWire(), $watermark);

        return $projection;
    }

    /**
     * Builds a projection out of its cached wire form.
     *
     * The wire form is the whole projection: the renderer and the JSON answer read it, and the
     * answer of the tower is the same document whether the projection was built or read out of
     * the cache.
     *
     * A wire form that cannot be read back is a broken cache, and it is refused: the caller builds
     * the projection again.
     *
     * @param FrontTarget $target The target the projection was built for.
     * @param array<string, mixed> $wire The wire form of the projection.
     */
    private function rebuild(FrontTarget $target, array $wire): ?Projection
    {
        if (!isset($wire['target']) || !is_array($wire['target'])) {
            return null;
        }
        $kind = $wire['target']['kind'] ?? null;
        if (!is_string($kind) || $kind !== $target->kind) {
            // A cache of another target: it is refused.
            return null;
        }

        return Projection::fromWire($target, $wire);
    }
}
