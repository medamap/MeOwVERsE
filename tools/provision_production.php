#!/usr/bin/env php
<?php

declare(strict_types=1);

/**
 * The provisioning of a production tower (MCT-0026, TOWER-5).
 *
 * The script creates the database of a production tower and provisions it with the minimum a
 * production host needs: one repository, the actors that administer it and one human account of
 * the front. The conformance seed is NOT applied: the seed provisions fixed test tokens
 * (token-full and friends), and a production database must never hold them.
 *
 * The provisioning reuses the code paths of the tower itself:
 *
 * - the schema comes from TowerDatabase (the migration of the tower),
 * - the repository and its root domain come from SqliteRepositoryRegistry::open(),
 * - the nodes and the actor tokens come from NodeRegistrationService::register(), which issues a
 *   256 bit token with random_bytes() and stores only its SHA-256 hash,
 * - the human account comes from LocalAccountStore::save() with LocalAccount::hashPassword(),
 *   which stores only the salted digest of the password.
 *
 * The script is framework free and runs on PHP 8.3.
 *
 *     php tools/provision_production.php <database-path> <secrets-output-path>
 *
 * The plaintext credentials are written to the secrets output path as JSON with the mode 0600.
 * The standard output carries a summary of the names only: no value of a credential is ever
 * printed.
 */

use MeOwVERsE\TowerPhp\Bootstrap\Autoloader;
use MeOwVERsE\TowerPhp\Bootstrap\TowerBootstrap;
use MeOwVERsE\TowerPhp\Domain\Auth\ActorRole;
use MeOwVERsE\TowerPhp\Domain\Auth\Node;
use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;
use MeOwVERsE\TowerPhp\Infrastructure\Front\LocalAccount;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\SqliteRepositoryRegistry;

if (PHP_SAPI !== 'cli') {
    fwrite(STDERR, "The provisioning is a command line tool.\n");
    exit(2);
}

// The root of the repository the script runs from.
$repositoryRoot = dirname(__DIR__);

require_once $repositoryRoot . '/src/TowerPhp/Bootstrap/Autoloader.php';
require_once $repositoryRoot . '/src/TowerPhp/Bootstrap/TowerBootstrap.php';

// The autoloader is registered before the constants of the script are defined, because the
// constants name the roles of the tower and those live in the class files of the tower.
(new Autoloader($repositoryRoot . '/src/TowerPhp'))->register();

/**
 * The repository the production tower holds.
 */
const PRODUCTION_REPOSITORY = 'cscp';

/**
 * The display name of the repository.
 */
const PRODUCTION_DISPLAY_NAME = 'CSCP';

/**
 * The machine the nodes of the production tower run on. It is recorded in the nodes table and
 * names the host the node lives on, not a machine of the conformance harness.
 */
const PRODUCTION_MACHINE = 'sakura';

/**
 * The actors the production tower provisions.
 *
 * Each entry is: the node id, the actor id and the role of the actor. The role is part of the
 * actor identity itself (actor:{role}:{name}), so the tower reads the permission of an actor out
 * of the identity and needs no table of permissions.
 */
const PRODUCTION_ACTORS = [
    [
        'node' => 'node:cscp-boss',
        'actor' => 'actor:boss',
        'role' => ActorRole::BOSS,
    ],
    [
        'node' => 'node:cscp-mint',
        'actor' => 'actor:top-auditor:mint',
        'role' => ActorRole::TOP_AUDITOR,
    ],
    [
        'node' => 'node:cscp-node',
        'actor' => 'actor:worker:cscp',
        'role' => ActorRole::WORKER,
    ],
];

/**
 * The human account of the front.
 */
const PRODUCTION_FRONT_USER_ID = 'user:boss';
const PRODUCTION_FRONT_USER_NAME = 'boss';
const PRODUCTION_FRONT_DISPLAY_NAME = 'Boss';

/**
 * The number of bytes of a password. 32 bytes are 256 bit.
 */
const PASSWORD_BYTES = 32;

/**
 * The exit code of a successful run.
 */
const EXIT_OK = 0;

/**
 * The exit code of a refused run.
 */
const EXIT_REFUSED = 1;

/**
 * The exit code of a misuse of the command line.
 */
const EXIT_USAGE = 2;

/**
 * The provisioning of a production tower.
 */
final class ProductionProvisioner
{
    public function __construct(private readonly TowerBootstrap $bootstrap)
    {
    }

    /**
     * Provisions the database.
     *
     * @param string $databasePath The path of the database file.
     *
     * @return array<string, mixed> The secrets of the provisioning.
     */
    public function provision(string $databasePath): array
    {
        $this->refuseWhenAlreadyProvisioned();

        // The repository is opened through the registry of the tower, so that the repository and
        // its root domain node are created by the code of the tower and not by this script.
        $repositories = $this->repositoryRegistry();
        $repository = $repositories->open(PRODUCTION_REPOSITORY);
        $descriptor = $repository->descriptor();

        $registration = $this->bootstrap->registration();
        $tokens = [];
        foreach (PRODUCTION_ACTORS as $actor) {
            // The registration service registers the node and issues its actor token. The token
            // is 256 bit and random, and the tower keeps only its SHA-256 hash.
            $issued = $registration->register(
                $actor['node'],
                $actor['actor'],
                PRODUCTION_MACHINE,
                [],
            );
            $tokens[] = [
                'node_id' => $issued['node']->nodeId,
                'actor_id' => $issued['node']->actorId,
                'role' => $actor['role'],
                'machine' => $issued['node']->machine,
                'token' => $issued['token'],
            ];
        }

        // The account of the front. The store keeps the salted digest of the password and never
        // the password itself.
        $password = self::randomSecret();
        $this->bootstrap->accountStore()->save(new LocalAccount(
            PRODUCTION_FRONT_USER_ID,
            PRODUCTION_FRONT_USER_NAME,
            LocalAccount::hashPassword($password),
            PRODUCTION_FRONT_DISPLAY_NAME,
            FrontUser::ROLE_BOSS,
            [],
        ));

        return [
            'repository' => [
                'name' => $descriptor->name,
                'full_name' => $descriptor->fullName(),
                'display_name' => $descriptor->displayName,
                'root_domain_id' => SqliteRepositoryRegistry::rootDomainIdOf(PRODUCTION_REPOSITORY),
            ],
            'actor_tokens' => $tokens,
            'front_account' => [
                'user_id' => PRODUCTION_FRONT_USER_ID,
                'user_name' => PRODUCTION_FRONT_USER_NAME,
                'role' => FrontUser::ROLE_BOSS,
                'password' => $password,
            ],
            'provisioned_at' => gmdate('Y-m-d\TH:i:s\Z'),
        ];
    }

    /**
     * Refuses to run against a database that already holds a repository or an actor.
     *
     * The provisioning is one shot. Merging into an existing state would leave the operator
     * unsure of what the database holds, so the script fails loudly instead.
     */
    private function refuseWhenAlreadyProvisioned(): void
    {
        $repositories = $this->repositoryRegistry()->all();
        if ($repositories !== []) {
            $names = [];
            foreach ($repositories as $descriptor) {
                $names[] = $descriptor->fullName();
            }
            throw new RuntimeException(
                'The database already holds repositories (' . implode(', ', $names) . '). '
                    . 'The production provisioning is one shot and does not merge into an '
                    . 'existing state.'
            );
        }

        $nodes = $this->bootstrap->nodeRegistry()->all();
        if ($nodes !== []) {
            $names = [];
            foreach ($nodes as $node) {
                $names[] = $node->nodeId;
            }
            throw new RuntimeException(
                'The database already holds actors (' . implode(', ', $names) . '). '
                    . 'The production provisioning is one shot and does not merge into an '
                    . 'existing state.'
            );
        }
    }

    /**
     * The registry of the repositories of the tower.
     *
     * The bootstrap holds the registries privately, so the registry is reached through the
     * repositories of the tower: the registry itself is not exposed by the bootstrap, and this
     * script does not modify the tower to expose it.
     */
    private function repositoryRegistry(): SqliteRepositoryRegistry
    {
        $property = new ReflectionProperty(TowerBootstrap::class, 'repositories');
        $registry = $property->getValue($this->bootstrap);
        if (!$registry instanceof SqliteRepositoryRegistry) {
            throw new RuntimeException('The bootstrap did not build the registry of the repositories.');
        }
        return $registry;
    }

    /**
     * A random secret of 256 bit.
     */
    public static function randomSecret(): string
    {
        return bin2hex(random_bytes(PASSWORD_BYTES));
    }
}

/**
 * Reads the arguments of the command line and fails when they are wrong.
 *
 * @param array<int, string> $arguments The arguments of the script.
 *
 * @return array{0: string, 1: string} The path of the database and the path of the secrets.
 */
function readArguments(array $arguments): array
{
    if (count($arguments) !== 2) {
        fwrite(
            STDERR,
            "Usage: php tools/provision_production.php <database-path> <secrets-output-path>\n"
        );
        exit(EXIT_USAGE);
    }
    return [$arguments[0], $arguments[1]];
}

/**
 * Writes the secrets to their file with the mode 0600.
 *
 * @param array<string, mixed> $secrets The secrets.
 * @param string $path The path of the file.
 */
function writeSecrets(array $secrets, string $path): void
{
    $directory = dirname($path);
    if (!is_dir($directory)) {
        fwrite(STDERR, 'The directory of the secrets file does not exist: ' . $directory . "\n");
        exit(EXIT_REFUSED);
    }

    $json = json_encode($secrets, JSON_PRETTY_PRINT | JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE);
    if ($json === false) {
        fwrite(STDERR, "The secrets could not be encoded as JSON.\n");
        exit(EXIT_REFUSED);
    }

    // The file is created with the mode 0600 before the content is written, so that the
    // credentials are never readable by another user for even a moment.
    $handle = @fopen($path, 'x');
    if ($handle === false) {
        // The file exists already: the script does not overwrite the credentials of a previous
        // provisioning, because overwriting them would lose the only copy of the secrets.
        fwrite(STDERR, 'The secrets file exists already: ' . $path . "\n");
        exit(EXIT_REFUSED);
    }
    @chmod($path, 0600);
    if (fwrite($handle, $json . "\n") === false) {
        fclose($handle);
        fwrite(STDERR, 'The secrets could not be written to ' . $path . "\n");
        exit(EXIT_REFUSED);
    }
    fclose($handle);
    @chmod($path, 0600);
}

/**
 * Prints the summary of the provisioning. It carries the names only: no value of a credential
 * reaches the standard output.
 *
 * @param array<string, mixed> $secrets The secrets.
 * @param string $secretsPath The path of the secrets file.
 */
function printSummary(array $secrets, string $secretsPath): void
{
    $repository = $secrets['repository'];
    echo "The production tower is provisioned.\n";
    echo 'repository: ' . $repository['full_name'] . "\n";
    echo '  root domain: ' . $repository['root_domain_id'] . "\n";
    echo "actors:\n";
    foreach ($secrets['actor_tokens'] as $actor) {
        echo '  ' . $actor['node_id'] . '  actor=' . $actor['actor_id']
            . '  role=' . $actor['role'] . '  token=<written to the secrets file>' . "\n";
    }
    $front = $secrets['front_account'];
    echo "front account:\n";
    echo '  ' . $front['user_name'] . '  user_id=' . $front['user_id']
        . '  role=' . $front['role'] . '  password=<written to the secrets file>' . "\n";
    echo 'secrets: ' . $secretsPath . ' (mode 0600, the values are not printed)' . "\n";
}

$arguments = readArguments(array_slice($argv, 1));
[$databasePath, $secretsPath] = $arguments;

if (trim($databasePath) === '' || trim($secretsPath) === '') {
    fwrite(STDERR, "The paths of the database and of the secrets file must not be empty.\n");
    exit(EXIT_USAGE);
}

try {
    $bootstrap = new TowerBootstrap($repositoryRoot . '/src/TowerPhp');
    // The kernel is built first, because that is what creates the database and its schema. The
    // seeding is not asked for, so the tower does not seed itself.
    $bootstrap->kernel($databasePath);

    $provisioner = new ProductionProvisioner($bootstrap);
    $secrets = $provisioner->provision($databasePath);

    writeSecrets($secrets, $secretsPath);
    printSummary($secrets, $secretsPath);
} catch (Throwable $failure) {
    fwrite(STDERR, 'The provisioning was refused: ' . $failure->getMessage() . "\n");
    exit(EXIT_REFUSED);
}

exit(EXIT_OK);
