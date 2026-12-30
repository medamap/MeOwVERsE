<?php

declare(strict_types=1);

/**
 * The helper of the smoke test of the registration of the users (TOWER-M2-2).
 *
 * The helper registers the nodes and the actor tokens of the conformance plan in the database of
 * the tower, and nothing else. The plan of the front accounts is not applied: the front accounts
 * of the test are made by the bootstrap registration, so that the tower holds exactly one
 * administrator and the acceptance items about the last administrator mean what they say.
 *
 * The helper is a test tool, not a part of the tower: it lives under tools/ and it holds no rule
 * of the tower.
 *
 *     TOWER_DATABASE_PATH=... php tools/seed_boss_actor.php
 */

use MeOwVERsE\TowerPhp\Bootstrap\Autoloader;
use MeOwVERsE\TowerPhp\Bootstrap\Seed\ConformanceSeed;
use MeOwVERsE\TowerPhp\Bootstrap\Seed\SeedPlan;
use MeOwVERsE\TowerPhp\Bootstrap\TowerBootstrap;

$sourceRoot = dirname(__DIR__) . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Bootstrap/TowerBootstrap.php';
require_once $sourceRoot . '/Bootstrap/Seed/ConformanceSeed.php';
require_once $sourceRoot . '/Bootstrap/Seed/SeedPlan.php';

(new Autoloader($sourceRoot))->register();

$bootstrap = new TowerBootstrap($sourceRoot);
$bootstrap->kernel();
ConformanceSeed::apply($bootstrap, SeedPlan::fromEnvironment());

echo "the actor tokens of the plan are registered\n";
