#!/usr/bin/env bash
#
# The smoke test of the content idempotency of the push (TOWER-9-REPUBLISH-PHP).
#
# The conformance fixture 1.7.0 fixes the content idempotency of the ticket and of the milestone.
# The test covers the rest of the rule of the design (docs/tower/TOWER-9-REPUBLISH_design.md
# chapter 2 and chapter 5) that the fixture does not carry:
#
#   1. the domain is idempotent by content too: the same domain id with the same content makes
#      no new entry,
#   2. the duplicate of the content names the entry that carries the content in `duplicate_of`,
#      and the duplicate of the id names nothing: the two duplicates are told apart by the
#      presence of the member,
#   3. the ledger does not grow: the head watermark does not move and the pull answers the same
#      number of entries,
#   4. the watermark of the answer is the watermark of the entry that carries the content,
#   5. a kind without a key is a new entry every time: an event of the same content twice makes
#      two entries,
#   6. a content that changed is accepted as the history of the identity.
#
# The test:
#
#   1. boots the PHP tower with the conformance seed on a local port, in a throwaway database,
#   2. pushes the entries of the cases and checks the answers with curl and python3.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_push_content_idempotency.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/push-content-idempotency-test"
PORT="${TOWER_PUSH_CONTENT_IDEMPOTENCY_PORT:-8210}"
HOST="127.0.0.1"
REPOSITORY="pushci"

rm -rf "${OUT}"
mkdir -p "${OUT}"

DB="${OUT}/tower.sqlite"
SERVER_PID=""

cleanup() {
    if [ -n "${SERVER_PID:-}" ]; then
        kill "${SERVER_PID}" 2>/dev/null || true
        wait "${SERVER_PID}" 2>/dev/null || true
        SERVER_PID=""
    fi
}
trap cleanup EXIT

FAILURES=0

note() {
    printf '%s\n' "$*"
}

check() {
    # check <name> <expected> <observed>
    local name="$1"
    local expected="$2"
    local observed="$3"
    if [ "${expected}" = "${observed}" ]; then
        printf 'PASS  %-52s %s\n' "${name}" "${observed}"
    else
        printf 'FAIL  %-52s expected %s, observed %s\n' "${name}" "${expected}" "${observed}"
        FAILURES=$((FAILURES + 1))
    fi
}

note "== booting the tower =="
note "port ${PORT}, database ${DB}"

TOWER_DATABASE_PATH="${DB}" TOWER_SEED=1 \
    php -S "${HOST}:${PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${OUT}/server.log" 2>&1 &
SERVER_PID=$!

attempt=0
until curl -s -o /dev/null "http://${HOST}:${PORT}/${REPOSITORY}.mewmew"; do
    attempt=$((attempt + 1))
    if [ "${attempt}" -ge 50 ]; then
        note "the tower did not come up:"
        cat "${OUT}/server.log"
        exit 2
    fi
    sleep 0.2
done
note "the tower is up"
note ""

BASE="http://${HOST}:${PORT}/${REPOSITORY}.mewmew"

# The builder of a push body. It computes the sha256 of the payload with the canonical form of
# the tower, so that the digest of the entry is right and the hash check passes.
cat > "${OUT}/make_push.php" <<'PHP'
<?php

declare(strict_types=1);

use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;

$sourceRoot = getenv('TOWER_SOURCE_ROOT');
require_once $sourceRoot . '/Bootstrap/Autoloader.php';
(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader($sourceRoot))->register();

$spec = json_decode((string) file_get_contents('php://stdin'), true);
$entries = [];
foreach ($spec['entries'] as $entry) {
    $payload = $entry['payload'];
    $entries[] = [
        'id' => $entry['id'],
        'kind' => $entry['kind'],
        'actor_id' => $entry['actor_id'] ?? 'actor:boss',
        'created_at' => $entry['created_at'] ?? '2026-12-16T00:00:00.000Z',
        'ticket_id' => $entry['ticket_id'] ?? null,
        'payload' => $payload,
        'sha256' => CanonicalJson::sha256($payload),
    ];
}
echo json_encode(['entries' => $entries], JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), PHP_EOL;
PHP

# push <name> <spec-file> [token]
# push reads the spec of the entries from the file, builds the body and pushes it. The answer is
# written to ${OUT}/<name>.json. The token is the one of the node that speaks, and it defaults to
# the node of the full scope.
push() {
    local name="$1"
    local spec="$2"
    local token="${3:-token-full}"
    TOWER_SOURCE_ROOT="${REPOSITORY_ROOT}/src/TowerPhp" \
        php "${OUT}/make_push.php" < "${spec}" > "${OUT}/${name}.request.json"
    curl -s -X POST "${BASE}/api/v1/push" \
        -H "Authorization: Bearer ${token}" \
        -H "Content-Type: application/json" \
        --data-binary "@${OUT}/${name}.request.json" > "${OUT}/${name}.json"
}

# result <name> <index> <member>
# result reads one member of one result of the answer of a push.
result() {
    python3 -c "
import json
body = json.load(open('${OUT}/$1.json'))
print(body['results'][$2].get('$3', ''))
"
}

# head <name>
head() {
    python3 -c "
import json
print(json.load(open('${OUT}/$1.json'))['head_watermark'])
"
}

# count_entries
count_entries() {
    curl -s -H "Authorization: Bearer token-full" "${BASE}/api/v1/pull?since=0" \
        > "${OUT}/pull.json"
    python3 -c "
import json
print(len(json.load(open('${OUT}/pull.json'))['entries']))
"
}

DOMAIN_ID="018f4c2a-7777-7a3e-9c55-2b8e1f0d3a61"
ROOT_ID="018f4c2a-0000-7a3e-9c55-2b8e1f0d3a61"

note "== 1. the domain is idempotent by content =="
cat > "${OUT}/spec-domain.json" <<JSON
{"entries": [
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b01", "kind": "domain",
   "payload": {"authority_repository": "pushci.mewmew", "display_name": "Content",
               "domain_id": "${DOMAIN_ID}", "parent_domain_id": null, "slug": "content",
               "state": "active"}},
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b02", "kind": "domain",
   "payload": {"authority_repository": "pushci.mewmew", "display_name": "Content",
               "domain_id": "${DOMAIN_ID}", "parent_domain_id": null, "slug": "content",
               "state": "active"}}
]}
JSON
push domain "${OUT}/spec-domain.json"
check "the first domain entry is accepted" "accepted" "$(result domain 0 status)"
check "the second domain entry is a duplicate" "duplicate" "$(result domain 1 status)"
check "the duplicate names the entry that carries the content" \
    "018f4c50-0000-7a3e-9c55-2b8e1f0d3b01" "$(result domain 1 duplicate_of)"
check "the watermark of the duplicate is the one of the first entry" \
    "$(result domain 0 watermark)" "$(result domain 1 watermark)"
check "the head watermark moved once" "$(result domain 0 watermark)" "$(head domain)"
note ""

note "== 2. the duplicate of the id names nothing =="
cat > "${OUT}/spec-id.json" <<JSON
{"entries": [
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b03", "kind": "event",
   "payload": {"actor_id": "actor:boss", "name": "the id duplicate"}},
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b03", "kind": "event",
   "payload": {"actor_id": "actor:boss", "name": "the id duplicate"}}
]}
JSON
push idduplicate "${OUT}/spec-id.json"
check "the first entry is accepted" "accepted" "$(result idduplicate 0 status)"
check "the second entry is a duplicate" "duplicate" "$(result idduplicate 1 status)"
check "the duplicate of the id carries no duplicate_of" "" "$(result idduplicate 1 duplicate_of)"
note ""

note "== 3. the ledger does not grow =="
ENTRIES_BEFORE="$(count_entries)"
cat > "${OUT}/spec-ticket.json" <<JSON
{"entries": [
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b04", "kind": "ticket", "ticket_id": "PUSHCI-0001",
   "actor_id": "actor:operator:kk",
   "payload": {"domain_id": "${DOMAIN_ID}", "kind": "implement", "status": "new",
               "title": "The ticket of the content idempotency"}},
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b05", "kind": "ticket", "ticket_id": "PUSHCI-0001",
   "actor_id": "actor:operator:kk",
   "payload": {"domain_id": "${DOMAIN_ID}", "kind": "implement", "status": "new",
               "title": "The ticket of the content idempotency"}}
]}
JSON
push ticket "${OUT}/spec-ticket.json"
check "the first ticket entry is accepted" "accepted" "$(result ticket 0 status)"
check "the second ticket entry is a duplicate" "duplicate" "$(result ticket 1 status)"
check "the duplicate names the entry that carries the content" \
    "018f4c50-0000-7a3e-9c55-2b8e1f0d3b04" "$(result ticket 1 duplicate_of)"
ENTRIES_AFTER="$(count_entries)"
check "the ledger holds one entry more" "$((ENTRIES_BEFORE + 1))" "${ENTRIES_AFTER}"
note ""

note "== 4. a kind without a key is a new entry every time =="
cat > "${OUT}/spec-event.json" <<JSON
{"entries": [
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b06", "kind": "event",
   "payload": {"actor_id": "actor:boss", "name": "the keyless kind"}},
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b07", "kind": "event",
   "payload": {"actor_id": "actor:boss", "name": "the keyless kind"}}
]}
JSON
push event "${OUT}/spec-event.json"
check "the first event is accepted" "accepted" "$(result event 0 status)"
check "the second event is accepted too" "accepted" "$(result event 1 status)"
check "the second event names no entry" "" "$(result event 1 duplicate_of)"
note ""

note "== 5. a content that changed is the history of the identity =="
cat > "${OUT}/spec-changed.json" <<JSON
{"entries": [
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b08", "kind": "ticket", "ticket_id": "PUSHCI-0001",
   "actor_id": "actor:operator:kk",
   "payload": {"domain_id": "${DOMAIN_ID}", "kind": "implement", "status": "accepted",
               "title": "The ticket of the content idempotency, changed"}}
]}
JSON
push changed "${OUT}/spec-changed.json"
check "the changed content is accepted" "accepted" "$(result changed 0 status)"
check "the accepted entry names no entry" "" "$(result changed 0 duplicate_of)"
note ""

note "== 6. the identity is counted once on the front =="
# The domain is published at `full_open`, so that the front shows its tickets.
cat > "${OUT}/spec-rule.json" <<JSON
{"entries": [
  {"id": "018f4c50-0000-7a3e-9c55-2b8e1f0d3b09", "kind": "visibility-rule",
   "actor_id": "actor:boss",
   "payload": {"subject": {"type": "domain", "value": "${DOMAIN_ID}"}, "value": "full_open"}}
]}
JSON
push rule "${OUT}/spec-rule.json" token-boss
check "the visibility rule is accepted" "accepted" "$(result rule 0 status)"
# The domain declares no parent, so it is the root of the tree and its path is empty.
# The stage 3 of the accounts (TOWER-11-DISCLOSURE-STAGES): the anonymous viewer is capped at the
# vitals, and the list of the tickets is below it.
curl -s -o "${OUT}/domain.json" -H "Authorization: Bearer front-session-stage-three" \
    "${BASE}?format=json"
check "the front counts the ticket once" "1" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/domain.json'))['totals']['total'])")"
check "the front lists the ticket once" "1" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/domain.json'))['items']))")"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
