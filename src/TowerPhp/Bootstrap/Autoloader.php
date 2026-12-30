<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Bootstrap;

/**
 * The PSR-4 style autoloader of the tower.
 *
 * The project has no composer and no vendor directory: the classes of the tower are hand written
 * and live under src/TowerPhp/. This autoloader maps the namespace prefix MeOwVERsE\TowerPhp\
 * onto that directory, so that a class file is found by its own path.
 *
 * The mapping is one to one:
 *
 *     MeOwVERsE\TowerPhp\Domain\Scope\Scope  ->  src/TowerPhp/Domain/Scope/Scope.php
 *
 * The autoloader is registered with spl_autoload_register. It holds no rule of the tower.
 */
final class Autoloader
{
    /** The namespace prefix the tower uses. */
    public const PREFIX = 'MeOwVERsE\\TowerPhp\\';

    /** @var string The directory the prefix maps onto. */
    private readonly string $baseDirectory;

    /**
     * @param string $baseDirectory The directory the class files of the tower live in.
     */
    public function __construct(string $baseDirectory)
    {
        $this->baseDirectory = rtrim($baseDirectory, DIRECTORY_SEPARATOR);
    }

    /**
     * Registers the autoloader with the SPL autoload stack.
     */
    public function register(): void
    {
        spl_autoload_register([$this, 'load']);
    }

    /**
     * Loads the file of a class of the tower.
     *
     * A class outside the prefix of the tower is left to the other autoloaders.
     *
     * @param string $class The name of the class that is being loaded.
     */
    public function load(string $class): void
    {
        if (!str_starts_with($class, self::PREFIX)) {
            return;
        }
        $relative = substr($class, strlen(self::PREFIX));
        $path = $this->baseDirectory
            . DIRECTORY_SEPARATOR
            . str_replace('\\', DIRECTORY_SEPARATOR, $relative)
            . '.php';
        if (!is_file($path)) {
            return;
        }
        require_once $path;
    }

    /**
     * The directory the autoloader maps the prefix of the tower onto.
     */
    public function baseDirectory(): string
    {
        return $this->baseDirectory;
    }
}
