#!/usr/bin/env bash
#
# The local test of the backup tooling (MCT-0026, TOWER-5, deliverable 3).
#
# The test:
#
#   1. provisions a throwaway database and pushes entries into it, so that the ledger holds
#      something and the watermark has moved,
#   2. takes a full backup of the database,
#   3. pushes more entries, so that the watermark moves forward,
#   4. takes the differential patch of the entries after the watermark of the backup,
#   5. restores the full backup and the patch into a new file,
#   6. shows that the watermark and the entry count of the restored database are the ones of the
#      source, and that the derived tables of the ledger are rebuilt.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_tower_backup.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/backup-test"
PORT="${TOWER_BACKUP_PORT:-8183}"

rm -rf "${OUT}"
mkdir -p "${OUT}/backups"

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

echo "== 1. provision and push the first entries =="
php tools/provision_production.php "${DB}" "${SECRETS}" > /dev/null

TOWER_DATABASE_PATH="${DB}" php -S "127.0.0.1:${PORT}" src/TowerPhp/public/router.php \
    > "${OUT}/server.log" 2>&1 &
SERVER_PID=$!
for _ in 1 2 3 4 5 6 7 8 9 10; do
    if curl -s -o /dev/null "http://127.0.0.1:${PORT}/cscp.mewmew?format=json"; then
        break
    fi
    sleep 0.3
done

TOKEN="$(php -r '
$s = json_decode(file_get_contents($argv[1]), true);
foreach ($s["actor_tokens"] as $a) { if ($a["node_id"] === "node:cscp-boss") { echo $a["token"]; } }
' "${SECRETS}")"

# The push helper writes the entries with the digest of their canonical form, using the canonical
# form of the tower itself (CanonicalJson), so that the tower accepts them.
push_entries() {
    local count=$1
    local offset=$2
    php -r '
require_once $argv[1] . "/src/TowerPhp/Bootstrap/Autoloader.php";
(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($argv[1] . "/src/TowerPhp"))->register();
use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$count = (int) $argv[2];
$offset = (int) $argv[3];
$entries = [];
for ($i = 0; $i < $count; $i++) {
    $n = $offset + $i;
    $payload = [
        "display_name" => "Item " . $n,
        "domain_id" => "018f4c2a-0000-7a3e-9c55-2b8e1f0d3a61",
        "slug" => "item-" . $n,
        "state" => "active",
    ];
    $entries[] = [
        "id" => sprintf("018f4c3c-0000-7a3e-9c55-2b8e1f0d9%03d", $n),
        "kind" => "milestone",
        "actor_id" => "actor:boss",
        "created_at" => "2026-12-15T00:00:00.000Z",
        "payload" => $payload,
        "sha256" => CanonicalJson::sha256($payload),
    ];
}
echo json_encode(["entries" => $entries]);
' "${REPOSITORY_ROOT}" "${count}" "${offset}" \
        | curl -s -X POST -H 'Content-Type: application/json' \
            -H "Authorization: Bearer ${TOKEN}" \
            --data-binary @- \
            "http://127.0.0.1:${PORT}/cscp.mewmew/api/v1/push" \
        > "${OUT}/push-${offset}.json"
    php -r '
$doc = json_decode(file_get_contents($argv[1]), true);
foreach (($doc["results"] ?? []) as $r) {
    printf("    %-14s %s%s\n", $r["id"], $r["status"], isset($r["watermark"]) ? " watermark=" . $r["watermark"] : "");
}
printf("    head_watermark: %s\n", $doc["head_watermark"] ?? "?");
' "${OUT}/push-${offset}.json"
}

echo "  the first batch of 3 entries:"
push_entries 3 1
echo

echo "== 2. the full backup =="
tools/tower_backup.sh full "${DB}" "${OUT}/backups"
BACKUP="$(ls -1 "${OUT}/backups"/*.full.sqlite | head -1)"
echo

echo "== 3. push more entries, so that the watermark moves forward =="
echo "  the second batch of 4 entries:"
push_entries 4 10
echo

echo "== 4. the differential patch =="
# The since watermark is the watermark the entries of the backup ended at. The patch is taken
# against the LIVE database and carries the entries that came after the backup.
BACKUP_WATERMARK="$(sqlite3 "${BACKUP}" "SELECT head_watermark FROM repositories WHERE name = 'cscp';")"
echo "  the backup ended at the watermark ${BACKUP_WATERMARK}"
tools/tower_backup.sh diff "${DB}" "${BACKUP_WATERMARK}" "${OUT}/patch.jsonl"
echo "  the patch holds the entries that came after the backup:"
php -r '
$lines = file($argv[1], FILE_IGNORE_NEW_LINES | FILE_SKIP_EMPTY_LINES);
foreach ($lines as $line) {
    $doc = json_decode($line, true);
    if (($doc["type"] ?? "") === "diff-header") {
        printf("    header: since=%s repositories=%s\n", $doc["since_watermark"], json_encode($doc["repositories"]));
        continue;
    }
    printf("    entry: %s watermark=%s kind=%s\n", $doc["id"], $doc["watermark"], $doc["kind"]);
}
' "${OUT}/patch.jsonl"
echo

echo "== 5. the restore of the full backup and the patch =="
TARGET="${OUT}/restored.sqlite"
tools/tower_backup.sh restore "${BACKUP}" "${OUT}/patch.jsonl" "${TARGET}"
echo

echo "== 6. the restored database matches the source =="
SOURCE_WATERMARK="$(sqlite3 "${DB}" "SELECT head_watermark FROM repositories WHERE name = 'cscp';")"
SOURCE_ENTRIES="$(sqlite3 "${DB}" "SELECT COUNT(*) FROM entries;")"
RESTORED_WATERMARK="$(sqlite3 "${TARGET}" "SELECT head_watermark FROM repositories WHERE name = 'cscp';")"
RESTORED_ENTRIES="$(sqlite3 "${TARGET}" "SELECT COUNT(*) FROM entries;")"
printf '  %-22s %-12s %-12s %s\n' "" "source" "restored" "match"
printf '  %-22s %-12s %-12s %s\n' "head watermark" "${SOURCE_WATERMARK}" "${RESTORED_WATERMARK}" \
    "$([ "${SOURCE_WATERMARK}" = "${RESTORED_WATERMARK}" ] && echo yes || echo NO)"
printf '  %-22s %-12s %-12s %s\n' "entry count" "${SOURCE_ENTRIES}" "${RESTORED_ENTRIES}" \
    "$([ "${SOURCE_ENTRIES}" = "${RESTORED_ENTRIES}" ] && echo yes || echo NO)"

if [ "${SOURCE_WATERMARK}" != "${RESTORED_WATERMARK}" ]; then
    echo "  *** the watermark does not match ***"
    exit 1
fi
if [ "${SOURCE_ENTRIES}" != "${RESTORED_ENTRIES}" ]; then
    echo "  *** the entry count does not match ***"
    exit 1
fi
echo

echo "== 7. the derived tables of the ledger are rebuilt by the tower =="
for TABLE in entries domain_nodes names ticket_domains visibility_rules repositories; do
    SOURCE_COUNT="$(sqlite3 "${DB}" "SELECT COUNT(*) FROM ${TABLE};")"
    RESTORED_COUNT="$(sqlite3 "${TARGET}" "SELECT COUNT(*) FROM ${TABLE};")"
    printf '  %-20s source=%-6s restored=%-6s %s\n' "${TABLE}" "${SOURCE_COUNT}" "${RESTORED_COUNT}" \
        "$([ "${SOURCE_COUNT}" = "${RESTORED_COUNT}" ] && echo yes || echo NO)"
    if [ "${SOURCE_COUNT}" != "${RESTORED_COUNT}" ]; then
        echo "  *** the table ${TABLE} does not match ***"
        exit 1
    fi
done
echo

echo "== 8. the restored database is the same ledger, entry by entry =="
# The entries of the source and of the restored database are compared on the fields that make the
# identity of an entry.
DIFFERENCES="$(sqlite3 "${DB}" \
    "ATTACH '${TARGET}' AS restored;
     SELECT COUNT(*)
       FROM entries e
       JOIN restored.entries r
         ON r.repository = e.repository AND r.id = e.id
      WHERE e.watermark <> r.watermark
         OR e.kind <> r.kind
         OR e.sha256 <> r.sha256
         OR COALESCE(e.ticket_id, '') <> COALESCE(r.ticket_id, '')
         OR COALESCE(e.actor_id, '') <> COALESCE(r.actor_id, '')
         OR COALESCE(e.created_at, '') <> COALESCE(r.created_at, '')
         OR e.payload <> r.payload
         OR COALESCE(e.domain_id, '') <> COALESCE(r.domain_id, '');")"
echo "  the entries that differ: ${DIFFERENCES}"
if [ "${DIFFERENCES}" != "0" ]; then
    echo "  *** the restored ledger is not the same ledger ***"
    exit 1
fi
echo

echo "== 9. the restored database serves the tower =="
TOWER_DATABASE_PATH="${TARGET}" php -S "127.0.0.1:$((PORT + 1))" src/TowerPhp/public/router.php \
    > "${OUT}/server-restored.log" 2>&1 &
RESTORED_PID=$!
for _ in 1 2 3 4 5 6 7 8 9 10; do
    if curl -s -o /dev/null "http://127.0.0.1:$((PORT + 1))/cscp.mewmew?format=json"; then
        break
    fi
    sleep 0.3
done
STATUS="$(curl -s -o "${OUT}/restored-front.json" -w '%{http_code}' \
    "http://127.0.0.1:$((PORT + 1))/cscp.mewmew?format=json")"
echo "  GET /cscp.mewmew?format=json (restored) -> HTTP ${STATUS}"
PULL_STATUS="$(curl -s -o "${OUT}/restored-pull.json" -w '%{http_code}' \
    -H "Authorization: Bearer ${TOKEN}" \
    "http://127.0.0.1:$((PORT + 1))/cscp.mewmew/api/v1/pull?since=0")"
echo "  GET /cscp.mewmew/api/v1/pull (restored) -> HTTP ${PULL_STATUS}"
php -r '
$doc = json_decode(file_get_contents($argv[1]), true);
printf("    the pull returns %d entries and the head watermark %s\n", count($doc["entries"] ?? []), $doc["head_watermark"] ?? "?");
' "${OUT}/restored-pull.json"
kill "${RESTORED_PID}" 2>/dev/null || true
wait "${RESTORED_PID}" 2>/dev/null || true
echo

echo "== 10. a restore without a patch restores the backup alone =="
tools/tower_backup.sh restore "${BACKUP}" "${OUT}/restored-plain.sqlite" > /dev/null
PLAIN_WATERMARK="$(sqlite3 "${OUT}/restored-plain.sqlite" "SELECT head_watermark FROM repositories WHERE name = 'cscp';")"
PLAIN_ENTRIES="$(sqlite3 "${OUT}/restored-plain.sqlite" "SELECT COUNT(*) FROM entries;")"
echo "  the restored database holds the watermark ${PLAIN_WATERMARK} and ${PLAIN_ENTRIES} entries"
if [ "${PLAIN_ENTRIES}" != "3" ]; then
    echo "  *** the restore of the backup alone does not hold the 3 entries of the backup ***"
    exit 1
fi
echo

echo "== 11. a patch that overlaps the backup is replayed idempotently =="
# The patch holds the whole ledger, and the backup holds its first three entries. The replay
# must not duplicate them and must not move the watermarks.
tools/tower_backup.sh diff "${DB}" 0 "${OUT}/patch-all.jsonl" > /dev/null
tools/tower_backup.sh restore "${BACKUP}" "${OUT}/patch-all.jsonl" "${OUT}/restored-overlap.sqlite" \
    > /dev/null
OVERLAP_WATERMARK="$(sqlite3 "${OUT}/restored-overlap.sqlite" "SELECT head_watermark FROM repositories WHERE name = 'cscp';")"
OVERLAP_ENTRIES="$(sqlite3 "${OUT}/restored-overlap.sqlite" "SELECT COUNT(*) FROM entries;")"
OVERLAP_NAMES="$(sqlite3 "${OUT}/restored-overlap.sqlite" "SELECT COUNT(*) FROM names;")"
echo "  the restored database holds the watermark ${OVERLAP_WATERMARK}, ${OVERLAP_ENTRIES} entries and ${OVERLAP_NAMES} names"
if [ "${OVERLAP_WATERMARK}" != "${SOURCE_WATERMARK}" ] || [ "${OVERLAP_ENTRIES}" != "${SOURCE_ENTRIES}" ]; then
    echo "  *** the overlapping replay does not match the source ***"
    exit 1
fi
echo

echo "== 12. a patch that contradicts the target is refused =="
# The entry of the first patch is rewritten with another watermark. The replay must refuse it
# instead of overwriting the ledger.
php -r '
$lines = file($argv[1], FILE_IGNORE_NEW_LINES | FILE_SKIP_EMPTY_LINES);
$out = [];
foreach ($lines as $line) {
    $doc = json_decode($line, true);
    if (($doc["type"] ?? "") === "entry" && (int) $doc["watermark"] === 4) {
        $doc["watermark"] = 99;
    }
    $out[] = json_encode($doc);
}
file_put_contents($argv[2], implode("\n", $out) . "\n");
' "${OUT}/patch.jsonl" "${OUT}/patch-conflict.jsonl"

CONFLICT_STATUS=0
tools/tower_backup.sh restore "${BACKUP}" "${OUT}/patch-conflict.jsonl" \
    "${OUT}/restored-conflict.sqlite" > "${OUT}/conflict.log" 2>&1 || CONFLICT_STATUS=$?
echo "  the restore of the contradicting patch exited with ${CONFLICT_STATUS}"
cat "${OUT}/conflict.log" | sed 's/^/    /'
if [ "${CONFLICT_STATUS}" = "0" ]; then
    echo "  *** the contradicting patch was accepted ***"
    exit 1
fi
echo

echo "== the local test passed =="
