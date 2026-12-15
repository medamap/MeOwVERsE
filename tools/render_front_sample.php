<?php

declare(strict_types=1);

/**
 * The static sample render of the front (MCT-0027, TOWER-4-DESIGN, completion condition 3;
 * MCT-0028, TOWER-5-FRONT, the samples of the milestone page and of the ticket page).
 *
 * The script builds the tower in a throwaway database, pushes the setup of the front fixture of
 * the conformance suite into it, and renders the pages of the front with the designed renderer.
 * The results are written to tools/out/, so that the design can be looked at without a server:
 *
 * - front-sample.html          the top of the repository,
 * - front-login-sample.html    the page of the sign in,
 * - front-milestone-sample.html the page of a milestone,
 * - front-ticket-sample.html   the page of a ticket,
 * - front-sample-happy.html    the top of the repository in the happy theme,
 * - front-sample-tricolor.html the top of the repository in the tricolor theme.
 *
 *     php tools/render_front_sample.php
 *
 * The script drives the tower through the same kernel that serves the requests, so that the
 * sample is the document a browser would get, and not a rendering of a hand made projection.
 *
 * Every artifact of the script goes under tools/out/, which is gitignored. The script creates the
 * database it uses there too, so that it never touches the database of the tower.
 */

use MeOwVERsE\TowerPhp\Bootstrap\Autoloader;
use MeOwVERsE\TowerPhp\Bootstrap\Seed\ConformanceSeed;
use MeOwVERsE\TowerPhp\Bootstrap\Seed\FrontSeedPlan;
use MeOwVERsE\TowerPhp\Bootstrap\Seed\SeedPlan;
use MeOwVERsE\TowerPhp\Bootstrap\TowerBootstrap;
use MeOwVERsE\TowerPhp\Infrastructure\Http\HttpRequest;

$repositoryRoot = dirname(__DIR__);
$sourceRoot = $repositoryRoot . '/src/TowerPhp';

require_once $sourceRoot . '/Bootstrap/Autoloader.php';
require_once $sourceRoot . '/Bootstrap/TowerBootstrap.php';
require_once $sourceRoot . '/Bootstrap/Seed/ConformanceSeed.php';
require_once $sourceRoot . '/Bootstrap/Seed/SeedPlan.php';
require_once $sourceRoot . '/Bootstrap/Seed/FrontSeedPlan.php';

(new Autoloader($sourceRoot))->register();

$outDirectory = $repositoryRoot . '/tools/out';
if (!is_dir($outDirectory) && !mkdir($outDirectory, 0o755, true) && !is_dir($outDirectory)) {
    fwrite(STDERR, "The directory tools/out could not be created.\n");
    exit(1);
}

$databasePath = $outDirectory . '/front-sample.sqlite';
if (is_file($databasePath)) {
    unlink($databasePath);
}

$bootstrap = new TowerBootstrap($sourceRoot);
$kernel = $bootstrap->kernel($databasePath);

ConformanceSeed::apply($bootstrap, SeedPlan::conformance());
FrontSeedPlan::apply($bootstrap);

// The setup of the front fixture of the conformance suite: the domain tree, the milestones, the
// tickets and the visibility rules. It is read out of the fixture, so that the sample shows the
// same data the conformance suite drives the front with.
$fixturePath = $repositoryRoot . '/tests/conformance/v1/front.golden.json';
$fixture = json_decode((string) file_get_contents($fixturePath), true);
if (!is_array($fixture) || !isset($fixture['setup']['body']['entries'])) {
    fwrite(STDERR, "The setup of the front fixture could not be read.\n");
    exit(1);
}

$repositoryName = (string) $fixture['repository'];

/**
 * Sends a request to the tower and returns the response.
 */
$send = static function (string $method, string $path, array $body = [], array $headers = []) {
    $encoded = $body === [] ? '' : (string) json_encode($body);
    if ($encoded !== '') {
        $headers['Content-Type'] = 'application/json';
    }
    return HttpRequestFactory::make($method, $path, $encoded, $headers);
};

/**
 * The factory of the requests of the script. It builds the request object of the tower out of the
 * parts of a request, without the superglobals.
 */
final class HttpRequestFactory
{
    public static function make(string $method, string $path, string $body, array $headers): HttpRequest
    {
        // The path of a request may carry a query: the query is read out of it, and the path that
        // is routed is the path alone.
        $query = [];
        $separator = strpos($path, '?');
        if ($separator !== false) {
            $rawQuery = substr($path, $separator + 1);
            $path = substr($path, 0, $separator);
            foreach (explode('&', $rawQuery) as $pair) {
                if ($pair === '') {
                    continue;
                }
                $equals = strpos($pair, '=');
                if ($equals === false) {
                    $query[rawurldecode($pair)] = '';
                    continue;
                }
                $query[rawurldecode(substr($pair, 0, $equals))] = rawurldecode(substr($pair, $equals + 1));
            }
        }

        return new HttpRequest($method, $path, $query, $headers, $body);
    }
}

// The setup of the fixture is pushed as the boss, because only the boss and the top audit may set
// the visibility (spec 4.2).
$push = $send(
    'POST',
    '/' . $repositoryName . '.mewmew/api/v1/push',
    $fixture['setup']['body'],
    ['authorization' => 'Bearer token-boss'],
);
$answer = $kernel->answer($push);
if ($answer->status !== 200) {
    fwrite(STDERR, 'The setup of the fixture was not accepted: status ' . $answer->status . PHP_EOL);
    exit(1);
}

// The repository view of the front, with the credential of the seeded boss: the full view, which
// shows the whole story of the work.
$view = $send('GET', '/' . $repositoryName . '.mewmew', [], [
    'authorization' => 'Bearer ' . FrontSeedPlan::BOSS_SESSION_TOKEN,
]);
$answer = $kernel->answer($view);
if ($answer->status !== 200 || !isset($answer->body['html'])) {
    fwrite(STDERR, 'The view of the front was not rendered: status ' . $answer->status . PHP_EOL);
    exit(1);
}
if (($answer->headers['X-Tower-Front-View'] ?? '') !== 'full') {
    fwrite(STDERR, 'The view of the front is not the full view.' . PHP_EOL);
    exit(1);
}

$samplePath = $outDirectory . '/front-sample.html';
file_put_contents($samplePath, (string) $answer->body['html']);

// The page of the sign in, so that the design of the login can be looked at as well.
$login = $send('GET', '/' . $repositoryName . '.mewmew/login');
$answer = $kernel->answer($login);
if ($answer->status !== 200 || !isset($answer->body['html'])) {
    fwrite(STDERR, 'The page of the sign in was not rendered: status ' . $answer->status . PHP_EOL);
    exit(1);
}
$loginPath = $outDirectory . '/front-login-sample.html';
file_put_contents($loginPath, (string) $answer->body['html']);

// The page of a milestone. The milestone of the fixture is m6, under the domain emulator, so
// the page is addressed by the sigil of the milestone (MCT-0028).
$milestone = $send('GET', '/' . $repositoryName . '.mewmew/emulator@m6', [], [
    'authorization' => 'Bearer ' . FrontSeedPlan::BOSS_SESSION_TOKEN,
]);
$answer = $kernel->answer($milestone);
if ($answer->status !== 200 || !isset($answer->body['html'])) {
    fwrite(STDERR, 'The page of the milestone was not rendered: status ' . $answer->status . PHP_EOL);
    exit(1);
}
$milestonePath = $outDirectory . '/front-milestone-sample.html';
file_put_contents($milestonePath, (string) $answer->body['html']);

// The page of a ticket. The ticket of the fixture is FRONT-0001, which belongs to the milestone
// m6 of the domain emulator, so the page is addressed by the full form of the address.
$ticket = $send('GET', '/' . $repositoryName . '.mewmew/emulator@m6!1', [], [
    'authorization' => 'Bearer ' . FrontSeedPlan::BOSS_SESSION_TOKEN,
]);
$answer = $kernel->answer($ticket);
if ($answer->status !== 200 || !isset($answer->body['html'])) {
    fwrite(STDERR, 'The page of the ticket was not rendered: status ' . $answer->status . PHP_EOL);
    exit(1);
}
$ticketPath = $outDirectory . '/front-ticket-sample.html';
file_put_contents($ticketPath, (string) $answer->body['html']);

// The samples of the themes (MCT-0029, TOWER-6-THEME): the top of the repository drawn in the
// happy theme and in the tricolor theme, so that every look of the front can be looked at
// without a server.
//
// The options of the display are asked for in the query of the request, and the request carries
// the consent of the visitor, so that the samples are the documents a browser would get.
$CONSENT_ACCEPTED = 'mewmew_cookie_consent=accepted';

$themeSamples = [
    'happy' => 'front-sample-happy.html',
    'tricolor' => 'front-sample-tricolor.html',
];

$themePaths = [];
foreach ($themeSamples as $theme => $fileName) {
    $request = $send('GET', '/' . $repositoryName . '.mewmew?theme=' . $theme, [], [
        'authorization' => 'Bearer ' . FrontSeedPlan::BOSS_SESSION_TOKEN,
        'cookie' => $CONSENT_ACCEPTED,
    ]);
    $answer = $kernel->answer($request);
    if ($answer->status !== 200 || !isset($answer->body['html'])) {
        fwrite(STDERR, 'The sample of the theme ' . $theme . ' was not rendered: status '
            . $answer->status . PHP_EOL);
        exit(1);
    }
    if (($answer->headers['X-Tower-Front-Theme'] ?? '') !== $theme) {
        fwrite(STDERR, 'The sample of the theme ' . $theme . ' does not carry the theme.'
            . PHP_EOL);
        exit(1);
    }
    $path = $outDirectory . '/' . $fileName;
    file_put_contents($path, (string) $answer->body['html']);
    $themePaths[$theme] = $path;
}

echo 'sample:     ' . $samplePath . PHP_EOL;
echo 'login:      ' . $loginPath . PHP_EOL;
echo 'milestone:  ' . $milestonePath . PHP_EOL;
echo 'ticket:     ' . $ticketPath . PHP_EOL;
foreach ($themePaths as $theme => $path) {
    echo 'theme    ' . str_pad($theme, 9) . $path . PHP_EOL;
}
echo 'bytes:      ' . filesize($samplePath) . PHP_EOL;
