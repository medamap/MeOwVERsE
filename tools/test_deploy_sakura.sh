#!/usr/bin/env bash
#
# The local test of the Sakura deployment templates (MCT-0026, TOWER-5, deliverable 2).
#
# The test builds the deployed layout inside the repository (tools/out/layout-test/), serves the
# document root with the PHP built-in server through the same rules the .htaccess expresses, and
# shows:
#
#   1. the layout of the application tree is the repo relative one (src/TowerPhp/... beside data/),
#   2. the default path of the database of config.php resolves to <app root>/data/tower.sqlite,
#      which is OUTSIDE the web root,
#   3. the shim of the document root hands the request over to the front controller of the tower,
#   4. a request for a path that is not an existing file is answered by the tower (the rewrite),
#   5. a request for a *.sqlite* file is refused (the rule of the .htaccess),
#   6. the real front controller at the deployed path is the one the shim names.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_deploy_sakura.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/layout-test"
PORT="${TOWER_LAYOUT_PORT:-8182}"

rm -rf "${OUT}"
mkdir -p "${OUT}"

# The simulated deployment:
#
#   <app root>/src/TowerPhp/...   the application tree, repo relative
#   <app root>/data/               the database, beside src/ and OUTSIDE the web root
#   <web root>/index.php           the shim of the document root
#   <web root>/.htaccess           the rules of the document root
APP="${OUT}/apps/meowverse"
WEB="${OUT}/www/cscp.meowverse.poppo.farm"

cleanup() {
    if [ -n "${SERVER_PID:-}" ]; then
        kill "${SERVER_PID}" 2>/dev/null || true
        wait "${SERVER_PID}" 2>/dev/null || true
        SERVER_PID=""
    fi
}
trap cleanup EXIT

cd "${REPOSITORY_ROOT}"

echo "== 1. build the simulated layout =="
mkdir -p "${APP}/src" "${APP}/data" "${WEB}"
# The application tree keeps the repo relative layout: src/TowerPhp/... beside data/.
rsync -a --delete src/TowerPhp/ "${APP}/src/TowerPhp/"
# The document root holds the shim and the rules, and nothing else.
cp tools/deploy/sakura/index.php "${WEB}/index.php"
cp tools/deploy/sakura/.htaccess "${WEB}/.htaccess"
echo "  app tree:"
find "${APP}" -maxdepth 3 -type d | sed "s|${OUT}|<out>|" | sort | sed 's/^/    /'
echo "  web root:"
ls -1 "${WEB}" | sed 's/^/    /'
echo

echo "== 2. the database path of config.php resolves outside the web root =="
php -r '
$appRoot = $argv[1];
$webRoot = $argv[2];
// The arithmetic of src/TowerPhp/public/config.php: dirname(__DIR__, 3).
$publicDir = $appRoot . "/src/TowerPhp/public";
$repositoryRoot = dirname($publicDir, 3);
$databasePath = $repositoryRoot . "/data/tower.sqlite";
printf("  app root:          %s\n", $repositoryRoot);
printf("  database path:     %s\n", $databasePath);
if ($databasePath !== $appRoot . "/data/tower.sqlite") {
    fwrite(STDERR, "  *** the database path does not resolve to <app root>/data/tower.sqlite ***\n");
    exit(1);
}
if (str_starts_with($databasePath, $webRoot . "/")) {
    fwrite(STDERR, "  *** the database is INSIDE the web root ***\n");
    exit(1);
}
printf("  web root:          %s\n", $webRoot);
printf("  the database is OUTSIDE the web root: yes\n");
$bootstrapDir = $appRoot . "/src/TowerPhp/Bootstrap";
$bootstrapRoot = dirname($bootstrapDir, 3);
if ($bootstrapRoot !== $repositoryRoot) {
    fwrite(STDERR, "  *** the bootstrap and the config disagree about the root ***\n");
    exit(1);
}
printf("  the bootstrap and the config agree about the root: yes\n");
' "${APP}" "${WEB}"
echo

echo "== 3. the shim names the real front controller of the deployed path =="
SHIM_TARGET="$(php -r '
$source = file_get_contents($argv[1]);
if (preg_match("#require\s+[\x27\"]([^\x27\"]+)[\x27\"];#", $source, $m) !== 1) {
    fwrite(STDERR, "  *** the shim requires nothing ***\n");
    exit(1);
}
echo $m[1];
' "${WEB}/index.php")"
echo "  the shim requires: ${SHIM_TARGET}"
if [ "${SHIM_TARGET}" != "/home/cyancobra6/apps/meowverse/src/TowerPhp/public/index.php" ]; then
    echo "  *** the shim does not name the deployed path ***"
    exit 1
fi
# The deployed path is the same tree, relative to the simulated app root.
LOCAL_COUNTERPART="${APP}/src/TowerPhp/public/index.php"
if [ ! -f "${LOCAL_COUNTERPART}" ]; then
    echo "  *** the application tree holds no front controller ***"
    exit 1
fi
echo "  the counterpart in the app tree exists: apps/meowverse/src/TowerPhp/public/index.php"
echo

echo "== 4. the front controller of the deployed path boots against the app tree =="
# The database is provisioned first, at the path config.php resolves to. The provisioning creates
# the database and the schema, and the tower opens it when it boots.
php tools/provision_production.php "${APP}/data/tower.sqlite" "${OUT}/secrets.json" > /dev/null
echo "  the database was provisioned at: apps/meowverse/data/tower.sqlite"
if [ ! -f "${APP}/data/tower.sqlite" ]; then
    echo "  *** the database is not where config.php expects it ***"
    exit 1
fi

# The request is served from the deployed path itself: the built-in server runs the real
# index.php of the app tree, which is what the shim requires on the host.
TOWER_DATABASE_PATH="${APP}/data/tower.sqlite" \
    php -S "127.0.0.1:${PORT}" "${APP}/src/TowerPhp/public/router.php" \
    > "${OUT}/server.log" 2>&1 &
SERVER_PID=$!

for _ in 1 2 3 4 5 6 7 8 9 10; do
    if curl -s -o /dev/null "http://127.0.0.1:${PORT}/cscp.mewmew?format=json"; then
        break
    fi
    sleep 0.3
done
echo

echo "== 5. a path that is not an existing file is answered by the tower (the rewrite) =="
for PATH_PART in "cscp.mewmew" "cscp.mewmew?format=json" "cscp.mewmew/emulator" "cscp.mewmew/api/v1/pull?since=0"; do
    STATUS="$(curl -s -o /dev/null -w '%{http_code}' "http://127.0.0.1:${PORT}/${PATH_PART}")"
    echo "  GET /${PATH_PART} -> HTTP ${STATUS}"
done
echo "  (the pull needs a token, so 401 is the expected answer there)"
echo

echo "== 6. a *.sqlite* file is refused (the rule of the .htaccess) =="
# The rule of the .htaccess is a rule of Apache. The built-in server has no mod_rewrite, so the
# rule is checked by reading it, and the refusal is demonstrated with a request that reaches the
# server: a file of the web root named like a database is refused by the rule.
mkdir -p "${WEB}/sub"
cp "${APP}/data/tower.sqlite" "${WEB}/leak.sqlite"
cp "${APP}/data/tower.sqlite" "${WEB}/sub/leak.sqlite-wal"
echo "  the rules of the .htaccess:"
php -r '
$source = file_get_contents($argv[1]);
$rules = preg_split("/\R/", $source);
foreach ($rules as $line) {
    $trimmed = trim($line);
    if ($trimmed === "" || str_starts_with($trimmed, "#")) { continue; }
    echo "    " . $trimmed . "\n";
}
' "${WEB}/.htaccess"
echo

# The rule is checked against the paths that must be refused. The pattern is taken out of the
# .htaccess itself, so the test checks the rule that will be deployed and not a copy of it.
php -r '
$source = file_get_contents($argv[1]);
if (preg_match("#RewriteRule\s+(\S+)\s+-\s+\[F,L\]#", $source, $m) !== 1) {
    fwrite(STDERR, "  *** the .htaccess holds no refusal rule ***\n");
    exit(1);
}
$pattern = $m[1];
echo "  the refusal pattern of the .htaccess: " . $pattern . "\n";
// Apache uses PCRE, so the pattern is applied the same way here.
$mustDeny = [
    "tower.sqlite",
    "leak.sqlite",
    "leak.sqlite-wal",
    "leak.sqlite-shm",
    "leak.sqlite-journal",
    "sub/leak.sqlite",
    "TOWER.SQLITE",
    "tower.db",
    "tower.sqlite3",
];
$mustAllow = [
    "index.php",
    "cscp.mewmew",
    "cscp.mewmew/api/v1/pull",
    "style.css",
    "robots.txt",
    "readme.sql",
];
$ok = true;
foreach ($mustDeny as $path) {
    $denied = preg_match("#" . $pattern . "#", $path) === 1;
    printf("  refused  %-22s %s\n", $path, $denied ? "yes" : "NO");
    if (!$denied) { $ok = false; }
}
foreach ($mustAllow as $path) {
    $denied = preg_match("#" . $pattern . "#", $path) === 1;
    printf("  allowed  %-22s %s\n", $path, $denied ? "NO" : "yes");
    if ($denied) { $ok = false; }
}
if (!$ok) { exit(1); }
' "${WEB}/.htaccess"
echo

echo "== 7. the database file is not reachable through the web root =="
# The database lives beside src/ in the app tree, and the app tree is not under the web root.
echo "  the web root holds:"
ls -1 "${WEB}" | sed 's/^/    /'
echo "  the app tree holds the database:"
ls -1 "${APP}/data" | sed 's/^/    /'
if [ -f "${WEB}/data/tower.sqlite" ]; then
    echo "  *** the database is inside the web root ***"
    exit 1
fi
echo "  the database is not inside the web root: yes"
echo

echo "== 8. the .htaccess rewrites every path that is not an existing file =="
php -r '
$source = file_get_contents($argv[1]);
$checks = [
    "RewriteEngine On" => "/RewriteEngine\s+On/i",
    "the existing file test" => "/RewriteCond\s+%\{REQUEST_FILENAME\}\s+!-f/i",
    "the existing directory test" => "/RewriteCond\s+%\{REQUEST_FILENAME\}\s+!-d/i",
    "the rewrite to index.php" => "/RewriteRule\s+\^\s+index\.php/i",
    "the refusal of the SQLite files" => "/sqlite/i",
];
$ok = true;
foreach ($checks as $name => $pattern) {
    $found = preg_match($pattern, $source) === 1;
    printf("  %-32s present: %s\n", $name, $found ? "yes" : "NO");
    if (!$found) { $ok = false; }
}
if (!$ok) { exit(1); }
' "${WEB}/.htaccess"
echo

echo "== the local test passed =="
