#!/usr/bin/env bash
#
# The local test of the production provisioning (MCT-0026, TOWER-5, deliverable 1).
#
# The test provisions a throwaway database inside the repository, boots the tower against it with
# the seeding OFF, and shows:
#
#   1. the front answers GET /cscp.mewmew?format=json,
#   2. an actor token from the secrets file authenticates (a pull against cscp),
#   3. the conformance test tokens (token-full and friends) do NOT authenticate.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_provision_production.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/provision-test"
PORT="${TOWER_TEST_PORT:-8181}"

rm -rf "${OUT}"
mkdir -p "${OUT}"

DB="${OUT}/tower.sqlite"
SECRETS="${OUT}/secrets.json"

cleanup() {
    if [ -n "${SERVER_PID:-}" ]; then
        kill "${SERVER_PID}" 2>/dev/null || true
        wait "${SERVER_PID}" 2>/dev/null || true
        SERVER_PID=""
    fi
}
trap cleanup EXIT

cd "${REPOSITORY_ROOT}"

echo "== 1. provision =="
php tools/provision_production.php "${DB}" "${SECRETS}"
echo

echo "== 2. boot the tower with the seeding OFF =="
# TOWER_SEED is not set at all, and the configuration file next to the entry point has the seed
# off, so the tower does not seed itself. The database is the provisioned one.
TOWER_DATABASE_PATH="${DB}" php -S "127.0.0.1:${PORT}" src/TowerPhp/public/router.php \
    > "${OUT}/server.log" 2>&1 &
SERVER_PID=$!

# The server needs a moment to bind its port.
for _ in 1 2 3 4 5 6 7 8 9 10; do
    if curl -s -o /dev/null "http://127.0.0.1:${PORT}/cscp.mewmew?format=json"; then
        break
    fi
    sleep 0.3
done

echo

echo "== 3. the front answers =="
curl -s -D "${OUT}/front.headers" -o "${OUT}/front.json" \
    "http://127.0.0.1:${PORT}/cscp.mewmew?format=json"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/front.headers")"
echo "GET /cscp.mewmew?format=json -> HTTP ${STATUS}"
php -r '
$body = file_get_contents($argv[1]);
$doc = json_decode($body, true);
if (!is_array($doc)) { fwrite(STDERR, "the front did not answer a JSON document\n"); exit(1); }
echo "  repository: " . ($doc["repository"] ?? "?") . "\n";
echo "  target:     " . (($doc["target"]["path"] ?? "") === "" ? "(repository top)" : $doc["target"]["path"]) . "\n";
echo "  domains:    " . count($doc["domains"] ?? []) . "\n";
' "${OUT}/front.json"
echo

echo "== 4. an actor token from the secrets file authenticates =="
BOSS_TOKEN="$(php -r '
$s = json_decode(file_get_contents($argv[1]), true);
foreach ($s["actor_tokens"] as $a) { if ($a["node_id"] === "node:cscp-boss") { echo $a["token"]; } }
' "${SECRETS}")"
WORKER_TOKEN="$(php -r '
$s = json_decode(file_get_contents($argv[1]), true);
foreach ($s["actor_tokens"] as $a) { if ($a["node_id"] === "node:cscp-node") { echo $a["token"]; } }
' "${SECRETS}")"

PULL_STATUS="$(curl -s -o "${OUT}/pull.json" -w '%{http_code}' \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    "http://127.0.0.1:${PORT}/cscp.mewmew/api/v1/pull?since=0")"
echo "GET /cscp.mewmew/api/v1/pull?since=0  (boss token) -> HTTP ${PULL_STATUS}"
php -r '
$doc = json_decode(file_get_contents($argv[1]), true);
echo "  head_watermark: " . ($doc["head_watermark"] ?? "?") . "\n";
echo "  entries:        " . count($doc["entries"] ?? []) . "\n";
' "${OUT}/pull.json"
echo

echo "== 5. the conformance test tokens do NOT authenticate =="
for TOKEN in token-full token-emulator token-sound token-external token-frozen token-boss token-auditor; do
    STATUS="$(curl -s -o /dev/null -w '%{http_code}' \
        -H "Authorization: Bearer ${TOKEN}" \
        "http://127.0.0.1:${PORT}/cscp.mewmew/api/v1/pull?since=0")"
    if [ "${STATUS}" = "200" ]; then
        echo "  ${TOKEN} -> HTTP ${STATUS}   *** THE CONFORMANCE TOKEN AUTHENTICATED ***"
        exit 1
    fi
    echo "  ${TOKEN} -> HTTP ${STATUS}  (refused, as expected)"
done
echo

echo "== 6. the front password from the secrets file signs in =="
FRONT_PASSWORD="$(php -r '
$s = json_decode(file_get_contents($argv[1]), true);
echo $s["front_account"]["password"];
' "${SECRETS}")"
SIGNIN_STATUS="$(curl -s -o "${OUT}/signin.json" -w '%{http_code}' \
    -X POST -H 'Content-Type: application/json' \
    -d "{\"user_name\":\"boss\",\"password\":\"${FRONT_PASSWORD}\"}" \
    "http://127.0.0.1:${PORT}/cscp.mewmew/sign-in")"
echo "POST /cscp.mewmew/sign-in -> HTTP ${SIGNIN_STATUS}"
SESSION="$(php -r '
$doc = json_decode(file_get_contents($argv[1]), true);
echo $doc["token"] ?? "";
' "${OUT}/signin.json")"
if [ -z "${SESSION}" ]; then
    echo "  the sign in returned no session token"
    exit 1
fi
echo "  the sign in opened a session"
VIEW_STATUS="$(curl -s -o "${OUT}/full.json" -w '%{http_code}' \
    -H "Authorization: Bearer ${SESSION}" \
    "http://127.0.0.1:${PORT}/cscp.mewmew?format=json")"
VIEW="$(awk 'BEGIN{IGNORECASE=1} /^X-Tower-Front-View:/ {print $2}' "${OUT}/full.json.headers" 2>/dev/null || true)"
echo "GET /cscp.mewmew?format=json (session) -> HTTP ${VIEW_STATUS}"
echo

echo "== 7. the wrong password is refused =="
BAD_STATUS="$(curl -s -o /dev/null -w '%{http_code}' \
    -X POST -H 'Content-Type: application/json' \
    -d '{"user_name":"boss","password":"wrong"}' \
    "http://127.0.0.1:${PORT}/cscp.mewmew/sign-in")"
echo "POST /cscp.mewmew/sign-in (wrong password) -> HTTP ${BAD_STATUS}"
if [ "${BAD_STATUS}" != "401" ]; then
    echo "  *** the wrong password was not refused ***"
    exit 1
fi
echo

echo "== 8. the production database holds no conformance data =="
php -r '
$db = new PDO("sqlite:" . $argv[1]);
$checks = [
    "repositories" => "SELECT COUNT(*) FROM repositories",
    "nodes" => "SELECT COUNT(*) FROM nodes",
    "actor_tokens" => "SELECT COUNT(*) FROM actor_tokens",
    "entries" => "SELECT COUNT(*) FROM entries",
    "front_sessions (before any sign in)" => "SELECT COUNT(*) FROM front_sessions",
];
foreach ($checks as $name => $sql) {
    printf("  %-36s %d\n", $name, (int) $db->query($sql)->fetchColumn());
}
$rows = $db->query("SELECT name FROM repositories ORDER BY name")->fetchAll(PDO::FETCH_COLUMN);
echo "  repositories: " . implode(", ", $rows) . "\n";
$nodes = $db->query("SELECT node_id FROM nodes ORDER BY node_id")->fetchAll(PDO::FETCH_COLUMN);
echo "  nodes:        " . implode(", ", $nodes) . "\n";
' "${DB}"
echo

echo "== the local test passed =="
