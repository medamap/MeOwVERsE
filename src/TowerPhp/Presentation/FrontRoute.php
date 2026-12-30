<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation;

/**
 * The route of a request that addresses the front (spec 9.2, domain design 3.1).
 *
 * The front of the tower and the API of the tower live under the same repository name:
 *
 * - /{name}.mewmew is the top of the repository,
 * - /{name}.mewmew/api is the API entry,
 * - /{name}.mewmew/{domain} is a domain,
 * - /{name}.mewmew/{domain}/{milestone} is a milestone.
 *
 * The route only reads the shape of the path. Which domain or milestone a segment names is
 * decided by the resolver, which walks the registered tree (domain design 3.2).
 */
final class FrontRoute
{
    /** The suffix of the name of a repository. */
    public const REPOSITORY_SUFFIX = '.mewmew';

    /**
     * @param string $repository The name of the repository without the .mewmew suffix.
     * @param array<int, string> $segments The segments below the repository.
     */
    public function __construct(
        public readonly string $repository,
        public readonly array $segments,
    ) {
    }

    /**
     * Reads the route out of a path.
     *
     * @param string $path The path of the request.
     *
     * @return FrontRoute|null The route, or null when the path does not address a repository.
     */
    public static function parse(string $path): ?self
    {
        $segments = array_values(array_filter(
            explode('/', $path),
            static fn (string $segment): bool => $segment !== ''
        ));
        if ($segments === []) {
            return null;
        }
        $repository = $segments[0];
        if (!str_ends_with($repository, self::REPOSITORY_SUFFIX)) {
            return null;
        }
        $repository = substr($repository, 0, -strlen(self::REPOSITORY_SUFFIX));
        if ($repository === '') {
            return null;
        }
        return new self($repository, array_values(array_slice($segments, 1)));
    }

    /** The full name of the repository, with the .mewmew suffix. */
    public function repositoryFullName(): string
    {
        return $this->repository . self::REPOSITORY_SUFFIX;
    }
}
