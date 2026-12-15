<?php

declare(strict_types=1);

/**
 * The front controller of the tower (the web entry point).
 *
 * The file serves two deployments:
 *
 * - the PHP built-in server, which runs it as its router script:
 *   php -S 127.0.0.1:8899 src/TowerPhp/public/router.php
 * - Apache with mod_php on shared hosting, where the directory of this file is the document root
 *   and every request that is not a file of its own is handed to this script.
 *
 * The file holds no rule of the tower. It loads the autoloader, builds the object graph and lets
 * the kernel answer the request.
 */

use MeOwVERsE\TowerPhp\Bootstrap\Autoloader;
use MeOwVERsE\TowerPhp\Bootstrap\Seed\ConformanceSeed;
use MeOwVERsE\TowerPhp\Bootstrap\Seed\FrontSeedPlan;
use MeOwVERsE\TowerPhp\Bootstrap\Seed\SeedPlan;
use MeOwVERsE\TowerPhp\Bootstrap\TowerBootstrap;

// The autoloader needs the directory of the class files of the tower: src/TowerPhp.
$sourceRoot = dirname(__DIR__);

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Bootstrap/TowerBootstrap.php';
require_once $sourceRoot . '/Bootstrap/Seed/ConformanceSeed.php';
require_once $sourceRoot . '/Bootstrap/Seed/SeedPlan.php';
require_once $sourceRoot . '/Bootstrap/Seed/FrontSeedPlan.php';

(new Autoloader($sourceRoot))->register();

$bootstrap = new TowerBootstrap($sourceRoot);
$kernel = $bootstrap->kernel();

// The seeding of the tower happens once, before the first request is served. It provisions the
// nodes and the actor tokens the conformance harness uses, and the local accounts of the front.
// It is off unless it is asked for, so that a production host never seeds itself.
if (TowerBootstrap::seedingAsked()) {
    ConformanceSeed::apply($bootstrap, SeedPlan::fromEnvironment());
    FrontSeedPlan::apply($bootstrap);
}

exit($kernel->run());
