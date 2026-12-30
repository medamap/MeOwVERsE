<?php

declare(strict_types=1);

/**
 * The configuration of the tower on a shared host.
 *
 * The path of the SQLite database file is read from this file when the environment variable
 * TOWER_DATABASE_PATH is not set. A shared host under Apache does not always let the operator
 * set environment variables, so the file is the fallback.
 *
 * The file returns the path of the database file, or null when it has nothing to say.
 */

$repositoryRoot = dirname(__DIR__, 3);

return [
    // The path of the SQLite database file. The default is data/tower.sqlite under the
    // repository. The path may be absolute or relative to the document root of the host.
    'database_path' => getenv('TOWER_DATABASE_PATH') ?: $repositoryRoot . '/data/tower.sqlite',

    // The seeding of the tower is off unless it is asked for. A production host never seeds
    // itself, because the seeding provisions fixed actor tokens.
    'seed' => (getenv('TOWER_SEED') ?: '') !== '',
];
