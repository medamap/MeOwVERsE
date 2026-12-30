<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation;

/**
 * The route of a request (spec 3.1).
 *
 * The path is built as {repository name} → api → version code → the operation. The version code
 * is in the path and in the response header. The header name is x-tower-protocol-version.
 */
final class Route
{
    /** The header that carries the protocol version code. */
    public const VERSION_HEADER = 'x-tower-protocol-version';

    /** The suffix of the name of a repository. */
    public const REPOSITORY_SUFFIX = '.mewmew';

    /**
     * @param string $repository The name of the repository without the .mewmew suffix.
     * @param string $version The version code of the protocol.
     * @param string $operation The operation of the request: pull, push, queue, dequeue,
     *                           lease-extend, visibility or expire-leases.
     */
    public function __construct(
        public readonly string $repository,
        public readonly string $version,
        public readonly string $operation,
    ) {
    }

    /**
     * Reads the route out of a path.
     *
     * @param string $path The path of the request.
     *
     * @return Route|null The route, or null when the path does not address the API.
     */
    public static function parse(string $path): ?self
    {
        $segments = array_values(array_filter(explode('/', $path), static fn (string $s): bool => $s !== ''));
        if (count($segments) < 4) {
            return null;
        }
        $repository = $segments[0];
        if (!str_ends_with($repository, self::REPOSITORY_SUFFIX)) {
            return null;
        }
        $repository = substr($repository, 0, -strlen(self::REPOSITORY_SUFFIX));
        if ($segments[1] !== 'api') {
            return null;
        }
        $version = $segments[2];
        if (!preg_match('/^v[0-9]+$/', $version)) {
            return null;
        }
        $operation = implode('/', array_slice($segments, 3));
        return new self($repository, $version, $operation);
    }

    /** The full name of the repository, with the .mewmew suffix. */
    public function repositoryFullName(): string
    {
        return $this->repository . self::REPOSITORY_SUFFIX;
    }
}
