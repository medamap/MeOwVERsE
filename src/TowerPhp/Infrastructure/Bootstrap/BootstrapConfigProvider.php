<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Bootstrap;

use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapConfig;

/**
 * The finder of the configuration file of the bootstrap (TOWER-M2 design 2.1).
 *
 * The file is looked for in this order:
 *
 * 1. the environment variable `TOWER_BOOTSTRAP_CONFIG`, which carries an absolute path,
 * 2. the directory `config/` next to the web root `public/`, which is the sibling of the web
 *    root and never below it,
 * 3. the directory `tower/` of the working directory of the runtime, which is outside the
 *    source tree.
 *
 * The file is never looked for below the web root, so that the bootstrap credential cannot be
 * served over HTTP (design 2.1 and 8.6).
 */
final class BootstrapConfigProvider
{
    /** The name of the environment variable that carries the path of the configuration file. */
    public const PATH_VARIABLE = 'TOWER_BOOTSTRAP_CONFIG';

    /** The name of the directory that holds the configuration file next to the web root. */
    public const CONFIG_DIRECTORY = 'config';

    /** The name of the directory that holds the configuration file outside the source tree. */
    public const RUNTIME_DIRECTORY = 'tower';

    /**
     * @param string $sourceRoot The root of the source of the tower.
     * @param string $workingDirectory The working directory of the runtime.
     */
    public function __construct(
        private readonly string $sourceRoot,
        private readonly string $workingDirectory,
    ) {
    }

    /**
     * The configuration of the bootstrap of the tower.
     *
     * A tower that holds no configuration file holds no bootstrap credential at all. The default
     * of the file (`boss` / `boss`) does NOT start working then: a tower that was not
     * configured must not be open (design 2.1 and 8).
     */
    public function config(): BootstrapConfig
    {
        $path = $this->path();
        if ($path === null) {
            return BootstrapConfig::absent();
        }
        return BootstrapConfig::read($path);
    }

    /**
     * The path of the configuration file, or null when no candidate file exists.
     *
     * The path itself is never shown to anybody: the screens of the bootstrap say whether the
     * file exists and whether it is enabled, and nothing more (design 2.4 and 8.4).
     */
    public function path(): ?string
    {
        foreach ($this->candidates() as $candidate) {
            if (is_file($candidate)) {
                return $candidate;
            }
        }
        return null;
    }

    /**
     * The paths that are looked for, in the order of the lookup.
     *
     * @return array<int, string>
     */
    private function candidates(): array
    {
        $candidates = [];

        $configured = getenv(self::PATH_VARIABLE);
        if (is_string($configured) && trim($configured) !== '') {
            $candidates[] = trim($configured);
        }

        $candidates[] = $this->sourceRoot . DIRECTORY_SEPARATOR . self::CONFIG_DIRECTORY
            . DIRECTORY_SEPARATOR . BootstrapConfig::FILE_NAME;

        $candidates[] = $this->workingDirectory . DIRECTORY_SEPARATOR . self::RUNTIME_DIRECTORY
            . DIRECTORY_SEPARATOR . BootstrapConfig::FILE_NAME;

        return $candidates;
    }
}
