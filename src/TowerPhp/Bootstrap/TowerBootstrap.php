<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Bootstrap;

use MeOwVERsE\TowerPhp\Application\Auth\AuthenticationService;
use MeOwVERsE\TowerPhp\Application\Bootstrap\BootstrapService;
use MeOwVERsE\TowerPhp\Application\Dequeue\DequeueService;
use MeOwVERsE\TowerPhp\Application\Front\ActorProfileService;
use MeOwVERsE\TowerPhp\Application\Front\CachedProjectionService;
use MeOwVERsE\TowerPhp\Application\Front\FrontAuthenticationService;
use MeOwVERsE\TowerPhp\Application\Front\IconUploadService;
use MeOwVERsE\TowerPhp\Application\Front\ProjectionService;
use MeOwVERsE\TowerPhp\Application\Front\TicketBadgeService;
use MeOwVERsE\TowerPhp\Application\Front\UserRegistrationService;
use MeOwVERsE\TowerPhp\Application\Lease\LeaseExtendService;
use MeOwVERsE\TowerPhp\Application\Pull\PullService;
use MeOwVERsE\TowerPhp\Application\Push\PushService;
use MeOwVERsE\TowerPhp\Application\Queue\QueueService;
use MeOwVERsE\TowerPhp\Application\Registry\NodeRegistrationService;
use MeOwVERsE\TowerPhp\Domain\Front\FrontAuthProvider;
use MeOwVERsE\TowerPhp\Domain\Time\IClock;
use MeOwVERsE\TowerPhp\Infrastructure\Bootstrap\BootstrapConfigProvider;
use MeOwVERsE\TowerPhp\Infrastructure\Bootstrap\BootstrapStateStore;
use MeOwVERsE\TowerPhp\Infrastructure\Front\IconStore;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccountProvider;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccountStore;
use MeOwVERsE\TowerPhp\Infrastructure\Front\ProjectionCache;
use MeOwVERsE\TowerPhp\Infrastructure\Http\HttpKernel;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\SqliteNodeRegistry;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\SqliteRepositoryRegistry;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\SqliteTokenRegistry;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\TowerDatabase;
use MeOwVERsE\TowerPhp\Infrastructure\Time\SystemClock;
use MeOwVERsE\TowerPhp\Presentation\Front\AdminPageRenderer;
use MeOwVERsE\TowerPhp\Presentation\Front\BootstrapPageRenderer;
use MeOwVERsE\TowerPhp\Presentation\Front\FrontController;
use MeOwVERsE\TowerPhp\Presentation\Front\FrontOptionsPanel;
use MeOwVERsE\TowerPhp\Presentation\Front\FrontOptionsResolver;
use MeOwVERsE\TowerPhp\Presentation\Front\FrontRenderer;
use MeOwVERsE\TowerPhp\Presentation\Front\FrontStyles;
use MeOwVERsE\TowerPhp\Presentation\Front\FrontThemes;
use MeOwVERsE\TowerPhp\Presentation\Front\LoginPageRenderer;
use MeOwVERsE\TowerPhp\Presentation\Front\PlainHtmlRenderer;
use MeOwVERsE\TowerPhp\Presentation\Front\UserPageRenderer;
use MeOwVERsE\TowerPhp\Presentation\TowerController;

/**
 * The composition root of the tower.
 *
 * This is the only place that knows the concrete implementations. The onion layers depend on the
 * abstractions of the inner layers; the wiring is done here, once, and it is the only place that
 * may mention a concrete class of a layer that is not the innermost one.
 *
 * The bootstrap holds no rule of the tower: it builds the object graph and hands it over.
 */
final class TowerBootstrap
{
    /** The name of the environment variable that carries the path of the database file. */
    public const DATABASE_PATH_VARIABLE = 'TOWER_DATABASE_PATH';

    /** The name of the environment variable that turns the seeding of the tower on. */
    public const SEED_VARIABLE = 'TOWER_SEED';

    /** The name of the environment variable that carries the path of the cache of the front. */
    public const CACHE_PATH_VARIABLE = 'TOWER_CACHE_PATH';

    /** The value of the environment variable that turns the cache of the front off. */
    public const CACHE_OFF = 'off';

    private TowerDatabase $database;
    private SqliteRepositoryRegistry $repositories;
    private SqliteTokenRegistry $tokens;
    private SqliteNodeRegistry $nodes;
    private LocalAccountStore $accounts;
    private IClock $clock;

    /**
     * @param string $baseDirectory The directory the class files of the tower live in.
     */
    public function __construct(private readonly string $baseDirectory)
    {
    }

    /**
     * Builds the object graph of the tower and returns the kernel that serves it.
     *
     * @param string|null $databasePath The path of the SQLite database file. When it is null the
     *                                  path is read from the environment and falls back to the
     *                                  default under the data directory of the repository.
     */
    public function kernel(?string $databasePath = null): HttpKernel
    {
        $this->database = new TowerDatabase($databasePath ?? self::databasePath());
        $this->clock = new SystemClock();
        $this->repositories = new SqliteRepositoryRegistry($this->database, $this->clock);
        $this->tokens = new SqliteTokenRegistry($this->database);
        $this->nodes = new SqliteNodeRegistry($this->database);
        $this->accounts = new LocalAccountStore($this->database);

        $authentication = new AuthenticationService($this->tokens, $this->nodes, $this->clock);
        $pull = new PullService();
        $push = new PushService();
        $queue = new QueueService($this->clock);
        $dequeue = new DequeueService($this->clock);
        $leaseExtend = new LeaseExtendService($this->clock);

        // The bootstrap of the tower (TOWER-M2 design 2). The configuration file is looked for
        // outside the web root, and the state of the bootstrap lives in the database of the
        // tower. The credential of the bootstrap is never stored in the database.
        $bootstrapConfig = new BootstrapConfigProvider(
            $this->baseDirectory,
            getcwd() === false ? '.' : getcwd(),
        );
        $bootstrap = new BootstrapService(
            new BootstrapStateStore($this->database),
            $this->accounts,
            $this->clock,
        );

        // The actor profiles (TOWER-M2 design 5.5 and 5.7). The profile of an actor is an entry
        // of the ledger of the kind `actor-profile`, so the service pushes the entry through the
        // Push of the tower and reads the current profile out of the ledger.
        $actors = new ActorProfileService($push);

        // The registration and the administration of the users of the front (TOWER-M2 design
        // 3.3). The service holds the rules of the users; the controller turns its answers into
        // responses. The actors are handed to it so that the count of the actors of a user is the
        // real count out of the ledger (TOWER-M2-4D).
        $users = new UserRegistrationService($this->accounts, $actors, $this->repositories);

        // The upload of the icons of the front (TOWER-M2 design 5.4 and 5.7). The icons are files
        // of the tower under `data/icons`, and the database holds the identification of them and
        // no path. The service is the one entrance of the upload: the API plane and the front
        // plane call it both.
        $iconStore = new IconStore(self::iconDirectory());
        $icons = new IconUploadService($this->accounts, $iconStore);

        // The authentication of the human front users. The provider is replaceable: the local
        // accounts are the first implementation of the boundary, and an OIDC, SAML or LDAP
        // provider takes its place when a company deploys the tower.
        //
        // The same service is the credential of the front and one of the two credential planes
        // of the operations on the users (design 8.3).
        $frontAuthentication = new FrontAuthenticationService($this->frontAuthProvider());

        $controller = new TowerController(
            $this->repositories,
            $authentication,
            $pull,
            $push,
            $queue,
            $dequeue,
            $leaseExtend,
            $this->clock,
            $bootstrap,
            $bootstrapConfig,
            $users,
            $frontAuthentication,
            $icons,
            $actors,
        );

        // The front of the tower (spec 9).
        //
        // The themes of the front are discovered from the directory of the themes, and the
        // options of the display are resolved out of the request and the cookies of the consent
        // (MCT-0029, TOWER-6-THEME).
        $themes = $this->frontThemes();
        $panel = new FrontOptionsPanel();
        FrontStyles::useThemes($themes);
        $front = new FrontController(
            $this->repositories,
            // The projections of the front are cached (TOWER-10-FRONT-CACHE). The cache holds the
            // projection, and not the rendered document: the theme, the size of the font and the
            // interval of the refresh are read out of the cookies of the visitor, so they differ
            // from one visitor to the next. The rendering happens on every request, with the
            // options of the visitor in hand.
            new CachedProjectionService(
                new ProjectionService(new TicketBadgeService($actors)),
                $this->frontProjectionCache(),
            ),
            $frontAuthentication,
            $this->frontRenderer(),
            new LoginPageRenderer($themes, $panel),
            new FrontOptionsResolver($themes),
            new BootstrapPageRenderer($themes, $panel),
            $bootstrapConfig,
            $bootstrap,
            new UserPageRenderer(null, null, $iconStore),
            $users,
            new AdminPageRenderer(null, null, $iconStore),
            $icons,
            $iconStore,
            $actors,
        );

        return new HttpKernel($controller, $front);
    }

    /**
     * The cache of the projections of the front (TOWER-10-FRONT-CACHE).
     *
     * The cache lives in the data directory of the tower, under `cache/`, so that it is outside
     * the web root. The path may be named by the environment variable TOWER_CACHE_PATH, so that
     * a host may put the cache on another disk. The tower creates the directory when it is
     * missing, so that the deployment does not have to create it by hand.
     *
     * The value `off` turns the cache off. The tower then builds the projection on every request,
     * exactly as it did before the cache existed. The value is the way the measurement compares
     * the two, and the way an operator turns the cache off when something is wrong with it.
     */
    public function frontProjectionCache(): ?ProjectionCache
    {
        $path = self::cachePath();
        if ($path === null) {
            return null;
        }
        return new ProjectionCache($path);
    }

    /**
     * The path of the directory of the cache of the projections.
     *
     * The answer is null when the cache is turned off, which the value `off` of the environment
     * variable TOWER_CACHE_PATH does.
     */
    public static function cachePath(): ?string
    {
        $configured = getenv(self::CACHE_PATH_VARIABLE);
        if (is_string($configured)) {
            $configured = trim($configured);
            if (strtolower($configured) === self::CACHE_OFF) {
                return null;
            }
            if ($configured !== '') {
                return $configured;
            }
        }
        return self::repositoryRoot() . DIRECTORY_SEPARATOR . 'data' . DIRECTORY_SEPARATOR
            . ProjectionCache::DIRECTORY_NAME;
    }

    /**
     * The registry of the themes of the front (MCT-0029, TOWER-6-THEME).
     *
     * The themes are discovered from the directory of the themes: dropping a file of a style
     * sheet in there makes a new theme selectable.
     */
    public function frontThemes(): FrontThemes
    {
        return new FrontThemes();
    }

    /**
     * The authentication provider of the human front users (spec 5.5).
     *
     * The provider is the boundary that lets an identity provider of a company take the place
     * of the local accounts. The tower holds no password either way.
     */
    public function frontAuthProvider(): FrontAuthProvider
    {
        if (!isset($this->accounts)) {
            throw new \RuntimeException('The bootstrap must build the tower before the provider is used.');
        }
        return new LocalAccountProvider($this->accounts);
    }

    /**
     * The renderer of the front (the scope item 5 of the instruction).
     *
     * The renderer is the designed front: it draws the story of the progress, feature by feature,
     * and not only the counts. It is replaceable: another implementation of FrontRenderer takes
     * its place here, and the rules of the tower do not change.
     */
    public function frontRenderer(): FrontRenderer
    {
        return new PlainHtmlRenderer($this->frontThemes(), new FrontOptionsPanel());
    }

    /**
     * The registration of the nodes, for the operations the tower performs on itself.
     */
    public function registration(): NodeRegistrationService
    {
        if (!isset($this->nodes, $this->tokens, $this->clock)) {
            throw new \RuntimeException('The bootstrap must build the tower before the registration is used.');
        }
        return new NodeRegistrationService($this->nodes, $this->tokens, $this->clock);
    }

    /**
     * The registry of the actor tokens, for the seeding of the tower.
     */
    public function tokenRegistry(): SqliteTokenRegistry
    {
        if (!isset($this->tokens)) {
            throw new \RuntimeException('The bootstrap must build the tower before the registry is used.');
        }
        return $this->tokens;
    }

    /**
     * The registry of the nodes, for the seeding of the tower.
     */
    public function nodeRegistry(): SqliteNodeRegistry
    {
        if (!isset($this->nodes)) {
            throw new \RuntimeException('The bootstrap must build the tower before the registry is used.');
        }
        return $this->nodes;
    }

    /**
     * The store of the local accounts of the front, for the seeding of the tower.
     */
    public function accountStore(): LocalAccountStore
    {
        if (!isset($this->accounts)) {
            throw new \RuntimeException('The bootstrap must build the tower before the store is used.');
        }
        return $this->accounts;
    }

    /**
     * The clock of the tower, for the seeding of the tower.
     */
    public function towerClock(): IClock
    {
        if (!isset($this->clock)) {
            throw new \RuntimeException('The bootstrap must build the tower before the clock is used.');
        }
        return $this->clock;
    }

    /**
     * The path of the SQLite database file.
     *
     * The path is configurable through the environment variable TOWER_DATABASE_PATH, so that the
     * production host and the test run may use different files. The configuration file next to the
     * entry point is the fallback for a shared host under Apache, where the environment cannot
     * always be set. The default is a file under the data directory of the repository.
     */
    public static function databasePath(): string
    {
        $configured = getenv(self::DATABASE_PATH_VARIABLE);
        if (is_string($configured) && trim($configured) !== '') {
            return trim($configured);
        }
        return self::configuredDatabasePath() ?? self::defaultDatabasePath();
    }

    /**
     * The path of the database file the configuration file next to the entry point names, or null
     * when the file is missing or has nothing to say.
     */
    public static function configuredDatabasePath(): ?string
    {
        $configFile = self::repositoryRoot() . DIRECTORY_SEPARATOR . 'src' . DIRECTORY_SEPARATOR
            . 'TowerPhp' . DIRECTORY_SEPARATOR . 'public' . DIRECTORY_SEPARATOR . 'config.php';
        if (!is_file($configFile)) {
            return null;
        }
        $configuration = require $configFile;
        if (!is_array($configuration)) {
            return null;
        }
        $path = $configuration['database_path'] ?? null;
        return is_string($path) && trim($path) !== '' ? trim($path) : null;
    }

    /**
     * The default path of the SQLite database file: data/tower.sqlite under the repository.
     */
    public static function defaultDatabasePath(): string
    {
        return self::repositoryRoot() . DIRECTORY_SEPARATOR . 'data'
            . DIRECTORY_SEPARATOR . 'tower.sqlite';
    }

    /**
     * The root of the repository the tower runs from.
     */
    public static function repositoryRoot(): string
    {
        // src/TowerPhp/Bootstrap/TowerBootstrap.php -> src/TowerPhp -> src -> the repository.
        return dirname(__DIR__, 3);
    }

    /**
     * The directory the icons of the front live in (TOWER-M2 design 5.4).
     *
     * The icons are files of the tower, and they live under the data directory of the
     * repository: `data/icons`. The path of the file of an icon is derived from the
     * identification of the icon and from nothing else (design 5.4).
     */
    public static function iconDirectory(): string
    {
        return self::repositoryRoot() . DIRECTORY_SEPARATOR . 'data' . DIRECTORY_SEPARATOR
            . IconStore::DIRECTORY_NAME;
    }

    /**
     * Whether the seeding of the tower is asked for.
     *
     * The environment variable TOWER_SEED decides it. The configuration file next to the entry
     * point is the fallback for a shared host under Apache.
     */
    public static function seedingAsked(): bool
    {
        $configured = getenv(self::SEED_VARIABLE);
        if (is_string($configured) && $configured !== '') {
            return in_array(strtolower(trim($configured)), ['1', 'true', 'yes', 'on'], true);
        }
        $configFile = self::repositoryRoot() . DIRECTORY_SEPARATOR . 'src' . DIRECTORY_SEPARATOR
            . 'TowerPhp' . DIRECTORY_SEPARATOR . 'public' . DIRECTORY_SEPARATOR . 'config.php';
        if (!is_file($configFile)) {
            return false;
        }
        $configuration = require $configFile;
        if (!is_array($configuration)) {
            return false;
        }
        return ($configuration['seed'] ?? false) === true;
    }
}
