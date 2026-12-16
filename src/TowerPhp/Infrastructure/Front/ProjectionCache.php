<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Front;

use MeOwVERsE\TowerPhp\Domain\Front\FrontTarget;

/**
 * The cache of the projections of the front (TOWER-10-FRONT-CACHE).
 *
 * The front of the tower was slow: it read the whole ledger again on every request and built the
 * projection from scratch (the measurements of 2026-12-16: the top page about 5.3 seconds, the
 * page of a milestone about 4.7 seconds, the JSON answer about 5.4 to 6.0 seconds, on a ledger of
 * 912 entries). The ledger is append only, and the projection is a pure function of the content
 * of the ledger and of the target: as long as the head watermark does not move, the projection
 * of a target does not change either. So the projection is cached under the head watermark.
 *
 * What is cached is the PROJECTION, and not the rendered document. The theme, the size of the
 * font and the interval of the refresh are read out of the cookies of the visitor, so they differ
 * from one visitor to the next: a cached document would mix the theme of one visitor into the
 * answer of another. The projection is drawn again on every request, with the options of the
 * visitor in hand (TOWER-6-THEME). The JSON answer is the serialization of the cached projection,
 * and the JSON answer carries no option of the display, so it is the same document.
 *
 * The key of the cache holds:
 *
 * - the repository the projection belongs to,
 * - the kind of the target and its identity: the domain, the milestone, the ticket, and the
 *   sigils of the path (`addressed` and `rootTicket`), because the sigils decide whether the
 *   target is published at all (spec 9.3),
 * - every input the disclosure level is decided by. The level of a node is decided by the rules
 *   of the ledger and by the authentication of the viewer: the authenticated viewer sees every
 *   node at its own level, and the anonymous viewer never sees more than `summary_open`
 *   (TOWER-7-DISCLOSURE). So the key holds whether the viewer is authenticated, and the identity
 *   of the user besides it: a user whose scope is a part of the repository may see a different
 *   projection than another authenticated user (TOWER-M2 design 3.4).
 * - the head watermark of the repository.
 *
 * The watermark is the only invalidation there is. There is no time to live: a cache that is
 * older than the head watermark is dead, and a cache that matches the head watermark is alive by
 * definition. The stale caches are swept when a cache is written, so that the place of the cache
 * does not grow without bound.
 *
 * The cache lives in the data directory of the tower, outside the web root (`data/cache/`). The
 * writes are atomic: the projection is written into a temporary file and the temporary file is
 * renamed over the name of the cache, so that a reader never sees a half written document.
 *
 * The cache is fail soft. A cache that cannot be read, that is broken, or that cannot be written
 * is as good as no cache at all: the tower builds the projection and answers with it. A defect of
 * the cache never brings a page down (TOWER-10-FRONT-CACHE instruction 4).
 */
final class ProjectionCache
{
    /** The name of the directory of the cache under the data directory of the tower. */
    public const DIRECTORY_NAME = 'cache';

    /** The prefix of the name of a file of the cache. */
    public const FILE_PREFIX = 'projection-';

    /** The suffix of the name of a file of the cache. */
    public const FILE_SUFFIX = '.json';

    /** The version of the shape of the cache. */
    public const FORMAT_VERSION = 'tower-front-projection-cache-v1';

    /** The name of the directory of the cache. */
    private readonly string $directory;

    /**
     * @param string $directory The directory the cache files live in.
     */
    public function __construct(string $directory)
    {
        $this->directory = rtrim($directory, DIRECTORY_SEPARATOR);
    }

    /**
     * The directory the cache files live in.
     */
    public function directory(): string
    {
        return $this->directory;
    }

    /**
     * The key of the cache of a projection.
     *
     * The key is a hash of the parts that decide the projection: the repository, the identity of
     * the target, the inputs that decide the disclosure level, and the head watermark.
     *
     * The parts are joined with a byte that cannot appear in them, so that no two different sets
     * of parts may be read as the same key.
     *
     * @param string $repository The name of the repository.
     * @param FrontTarget $target The target the projection is built for.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param string $viewer The identity of the viewer, as the level of the projection depends on
     *                        it. It is empty for the anonymous viewer.
     * @param int $watermark The head watermark of the repository.
     */
    public function key(
        string $repository,
        FrontTarget $target,
        bool $authenticated,
        string $viewer,
        int $watermark,
    ): string {
        $parts = [
            self::FORMAT_VERSION,
            $repository,
            $target->kind,
            (string) ($target->domainId ?? ''),
            (string) ($target->domainSlug ?? ''),
            (string) ($target->domainPath ?? ''),
            (string) ($target->milestoneSlug ?? ''),
            (string) ($target->ticketId ?? ''),
            $target->addressed ? '1' : '0',
            $target->rootTicket ? '1' : '0',
            $authenticated ? '1' : '0',
            $viewer,
            (string) $watermark,
        ];

        return hash('sha256', implode("\0", $parts));
    }

    /**
     * Reads a projection out of the cache.
     *
     * A cache that is missing, that is broken, or that holds a document of another shape is as
     * good as no cache at all: the answer is null, and the caller builds the projection.
     *
     * @param string $key The key of the cache.
     *
     * @return array<string, mixed>|null The projection, or null when the cache holds none.
     */
    public function read(string $key): ?array
    {
        $path = $this->pathOf($key);
        if (!is_file($path)) {
            return null;
        }

        $bytes = @file_get_contents($path);
        if ($bytes === false || $bytes === '') {
            return null;
        }

        $document = json_decode($bytes, true);
        if (!is_array($document)) {
            // A broken cache: the tower builds the projection again.
            return null;
        }
        if (($document['format'] ?? null) !== self::FORMAT_VERSION) {
            // A cache of another shape: the tower builds the projection again.
            return null;
        }
        $projection = $document['projection'] ?? null;
        if (!is_array($projection)) {
            return null;
        }

        return $projection;
    }

    /**
     * Writes a projection into the cache.
     *
     * The write is atomic: the document is written into a temporary file of the same directory and
     * the temporary file is renamed over the name of the cache. A reader therefore sees either the
     * old document or the new one, and never a half written one.
     *
     * The stale caches are swept here, so that the place of the cache does not grow without bound.
     * The sweep is done by the watermark in the name of the file: a cache of another watermark is
     * a cache of another state of the ledger, and it is dead.
     *
     * A cache that cannot be written is as good as no cache at all: the failure is swallowed and
     * the caller answers with the projection it built.
     *
     * @param string $key The key of the cache.
     * @param array<string, mixed> $projection The projection, in its wire form.
     * @param int $watermark The head watermark the projection was built at.
     */
    public function write(string $key, array $projection, int $watermark): void
    {
        $document = json_encode(
            [
                'format' => self::FORMAT_VERSION,
                'watermark' => $watermark,
                'projection' => $projection,
            ],
            JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_PRESERVE_ZERO_FRACTION,
        );
        if ($document === false) {
            return;
        }

        if (!$this->ensureDirectory()) {
            return;
        }

        $path = $this->pathOf($key);
        $temporary = $path . '.' . getmypid() . '.tmp';
        $bytes = @file_put_contents($temporary, $document, LOCK_EX);
        if ($bytes === false) {
            @unlink($temporary);
            return;
        }
        if (!@rename($temporary, $path)) {
            @unlink($temporary);
            return;
        }

        $this->sweep($watermark);
    }

    /**
     * Removes the caches of the other watermarks.
     *
     * Only the caches of the watermark in charge survive. The sweep keeps the place of the cache
     * bounded: the number of the files of the cache is the number of the targets of the front,
     * and not the number of the requests.
     *
     * A sweep that fails is harmless: the stale caches are dead anyway, and the next write
     * sweeps them again.
     *
     * @param int $watermark The watermark in charge.
     */
    public function sweep(int $watermark): void
    {
        $entries = @scandir($this->directory);
        if ($entries === false) {
            return;
        }
        foreach ($entries as $entry) {
            if (!str_starts_with($entry, self::FILE_PREFIX) || !str_ends_with($entry, self::FILE_SUFFIX)) {
                continue;
            }
            $path = $this->directory . DIRECTORY_SEPARATOR . $entry;
            $document = @file_get_contents($path);
            if ($document === false) {
                continue;
            }
            $decoded = json_decode($document, true);
            if (is_array($decoded) && (int) ($decoded['watermark'] ?? -1) === $watermark) {
                continue;
            }
            @unlink($path);
        }
    }

    /**
     * Removes every file of the cache.
     *
     * The method is the tool of the tests and of the operations: an operator may empty the cache
     * of the tower without touching anything else.
     */
    public function clear(): void
    {
        $entries = @scandir($this->directory);
        if ($entries === false) {
            return;
        }
        foreach ($entries as $entry) {
            if (!str_starts_with($entry, self::FILE_PREFIX)) {
                continue;
            }
            @unlink($this->directory . DIRECTORY_SEPARATOR . $entry);
        }
    }

    /**
     * The path of the file of a cache.
     *
     * @param string $key The key of the cache.
     */
    private function pathOf(string $key): string
    {
        return $this->directory . DIRECTORY_SEPARATOR . self::FILE_PREFIX . $key . self::FILE_SUFFIX;
    }

    /**
     * Makes sure that the directory of the cache exists.
     *
     * The directory is created when it is missing, so that the deployment does not have to create
     * it by hand. A directory that cannot be created is not a failure of the tower: the cache is
     * simply not used.
     */
    private function ensureDirectory(): bool
    {
        if (is_dir($this->directory)) {
            return true;
        }
        if (!@mkdir($this->directory, 0755, true) && !is_dir($this->directory)) {
            return false;
        }
        return true;
    }
}
