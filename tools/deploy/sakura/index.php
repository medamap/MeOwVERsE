<?php

declare(strict_types=1);

/**
 * The shim of the document root of the domain (the Sakura deployment of the tower).
 *
 * The document root of the domain is ~/www/cscp.meowverse.poppo.farm and it holds nothing of the
 * tower: the application tree lives beside the document root, at /home/cyancobra6/apps/meowverse/,
 * and the SQLite database lives under that tree, outside the web root.
 *
 * The file exists for one purpose only: it hands the request over to the real front controller of
 * the tower. It holds no rule of the tower and it decides nothing.
 *
 * The .htaccess next to this file rewrites every request that is not an existing file to this
 * shim, so the shim is the entry point of every path of the domain.
 *
 * The path of the application tree is absolute on purpose: the document root and the application
 * tree are two different directories, and a relative path would be resolved against the working
 * directory of the process, which Apache does not fix.
 */

require '/home/cyancobra6/apps/meowverse/src/TowerPhp/public/index.php';
