<?php

declare(strict_types=1);

/**
 * The router script of the PHP built-in server.
 *
 * The built-in server hands every request it cannot serve from the file system to this script. The
 * script serves the static files itself and delegates every other request to the front controller,
 * so that the tower answers the same paths under the built-in server and under Apache.
 *
 *     php -S 127.0.0.1:8899 src/TowerPhp/public/router.php
 *
 * The return value of the script tells the built-in server whether the request was served: false
 * means that the server serves the file itself.
 */

$path = parse_url((string) ($_SERVER['REQUEST_URI'] ?? '/'), PHP_URL_PATH);
$path = is_string($path) ? $path : '/';

$file = __DIR__ . $path;

// A file of the document root that exists is served by the built-in server itself.
if ($path !== '/' && is_file($file)) {
    return false;
}

// Everything else is the API of the tower.
require __DIR__ . '/index.php';
