#!/usr/bin/env bash
#
# The smoke test of the deleted milestone of the front (TOWER-9-DELETED-PHP).
#
# The conformance fixture 1.7.0 fixes the projection of a deleted milestone for the fixture's own
# domain. The test covers the rule of the design (docs/tower/TOWER-9-REPUBLISH_design.md
# chapter 9) that the fixture does not carry, in the three situations the instruction names:
#
#   1. the milestone is deleted: its card is gone, the tickets below it are gone from the lists
#      and from the aggregates, the page of the milestone and the page of its tickets answer a
#      404, and the domain of the milestone is still there,
#   2. the milestone is published again WITHOUT the mark: it stays deleted, because an entry
#      that omits a field does not erase it (MCT-0035),
#   3. the milestone is published again WITH `deleted: false`: everything comes back, the card,
#      the ticket in the list, the count and the pages.
#
# The test also checks that the deletion hides the tickets from the authenticated viewer too:
# the deletion is a system of its own and not a cut of the visibility (design 9.3).
#
# The test:
#
#   1. boots the PHP tower with the conformance seed on a local port, in a throwaway database,
#   2. pushes the entries of the scenarios and checks the answers with curl and python3.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_deleted_milestone.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-deleted-milestone-test"
PORT="${TOWER_FRONT_DELETED_MILESTONE_PORT:-8211}"
HOST="127.0.0.1"
REPOSITORY="delmew"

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
        printf 'PASS  %-56s %s\n' "${name}" "${observed}"
    else
        printf 'FAIL  %-56s expected %s, observed %s\n' "${name}" "${expected}" "${observed}"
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
result() {
    python3 -c "
import json
body = json.load(open('${OUT}/$1.json'))
print(body['results'][$2].get('$3', ''))
"
}

# status <path> [token]
# status writes the answer of the front to ${OUT}/page.json and prints its HTTP status.
#
# The credential defaults to the session of the stage 3: the anonymous viewer is capped at the
# vitals (TOWER-11-DISCLOSURE-STAGES design 5.2), and the pages that carry lists are below it.
status() {
    local path="$1"
    local token="${2:-front-session-stage-three}"
    if [ -n "${token}" ]; then
        curl -s -o "${OUT}/page.json" -w '%{http_code}' \
            -H "Authorization: Bearer ${token}" "${BASE}${path}"
    else
        curl -s -o "${OUT}/page.json" -w '%{http_code}' "${BASE}${path}"
    fi
}

# slugs <name>
# slugs prints the slugs of the milestones of the last answer of the front.
slugs() {
    python3 -c "
import json
print(' '.join(m['slug'] for m in json.load(open('${OUT}/$1'))['milestones']))
"
}

# tickets <name>
# tickets prints the ticket ids of the items of the last answer of the front.
tickets() {
    python3 -c "
import json
print(' '.join(i['ticket_id'] for i in json.load(open('${OUT}/$1'))['items']))
"
}

# total <name>
total() {
    python3 -c "
import json
print(json.load(open('${OUT}/$1'))['totals']['total'])
"
}

# milestone_keys <name>
# milestone_keys prints the keys of the `by_milestone` group of the aggregates.
milestone_keys() {
    python3 -c "
import json
print(' '.join(sorted(json.load(open('${OUT}/$1'))['totals']['by_milestone'].keys())))
"
}

# The root domain of the tree. The domain of the test hangs on it.
ROOT_DOMAIN_ID="018f4c60-0000-7a3e-9c55-2b8e1f0d3a60"
# The domain of the test. The domain declares a parent, so its path is the slug of the domain.
DOMAIN_ID="018f4c60-0000-7a3e-9c55-2b8e1f0d3a61"
MILESTONE_SLUG="dm1"
PLAIN_SLUG="dm2"
TICKET_ID="DELMEW-0001"
PLAIN_TICKET_ID="DELMEW-0002"

note "== 0. the seed of the test =="
# The domain is published at `full_open`, so that the front shows its milestones and its tickets.
cat > "${OUT}/spec-seed.json" <<JSON
{"entries": [
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b00", "kind": "domain",
   "payload": {"authority_repository": "delmew.mewmew", "display_name": "Delmew",
               "domain_id": "${ROOT_DOMAIN_ID}", "parent_domain_id": null, "slug": "",
               "state": "active"}},
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b01", "kind": "domain",
   "payload": {"authority_repository": "delmew.mewmew", "display_name": "Deleted",
               "domain_id": "${DOMAIN_ID}", "parent_domain_id": "${ROOT_DOMAIN_ID}",
               "slug": "deleted", "state": "active"}},
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b03", "kind": "milestone",
   "payload": {"deleted": true, "display_name": "Deleted milestone",
               "domain_id": "${DOMAIN_ID}", "slug": "${MILESTONE_SLUG}",
               "title": "Deleted milestone"}},
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b04", "kind": "milestone",
   "payload": {"display_name": "Plain milestone", "domain_id": "${DOMAIN_ID}",
               "slug": "${PLAIN_SLUG}", "title": "Plain milestone"}},
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b05", "kind": "ticket", "ticket_id": "${TICKET_ID}",
   "actor_id": "actor:operator:kk",
   "payload": {"domain_id": "${DOMAIN_ID}", "kind": "implement", "milestone": "${MILESTONE_SLUG}",
               "status": "new", "title": "The ticket of the deleted milestone"}},
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b06", "kind": "ticket",
   "ticket_id": "${PLAIN_TICKET_ID}", "actor_id": "actor:operator:kk",
   "payload": {"domain_id": "${DOMAIN_ID}", "kind": "implement", "milestone": "${PLAIN_SLUG}",
               "status": "new", "title": "The ticket of the plain milestone"}}
]}
JSON
push seed "${OUT}/spec-seed.json"
check "the seed is accepted" "accepted" "$(result seed 0 status)"
note ""

note "== 0b. the visibility of the domain =="
# The rule that publishes the domain is the rule of the boss, so it is pushed with the token of
# the boss. The domain is at `full_open`, so that the front shows its lists and its tickets.
cat > "${OUT}/spec-rule.json" <<JSON
{"entries": [
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b02", "kind": "visibility-rule",
   "actor_id": "actor:boss",
   "payload": {"subject": {"type": "domain", "value": "${DOMAIN_ID}"}, "value": "full_open"}}
]}
JSON
push rule "${OUT}/spec-rule.json" token-boss
check "the visibility rule is accepted" "accepted" "$(result rule 0 status)"
note ""

note "== 1. the milestone is deleted =="
curl -s -o "${OUT}/domain.json" -H "Authorization: Bearer front-session-stage-three" \
    "${BASE}/deleted?format=json"
check "the card of the deleted milestone is gone" "${PLAIN_SLUG}" "$(slugs domain.json)"
check "the ticket of the deleted milestone is gone" "${PLAIN_TICKET_ID}" "$(tickets domain.json)"
check "the ticket of the deleted milestone is not counted" "1" "$(total domain.json)"
check "the key of the deleted milestone is gone from the aggregates" "${PLAIN_SLUG}" \
    "$(milestone_keys domain.json)"
check "the page of the deleted milestone is a 404" "404" "$(status "/deleted@${MILESTONE_SLUG}?format=json")"
check "the page of the ticket of the deleted milestone is a 404" "404" \
    "$(status "/deleted!1?format=json")"
check "the page of the domain of the deleted milestone answers" "200" \
    "$(status "/deleted?format=json")"
note ""

note "== 2. the milestone is published again without the mark =="
# An entry that omits a field does not erase it (MCT-0035), so the milestone stays deleted.
cat > "${OUT}/spec-without.json" <<JSON
{"entries": [
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b07", "kind": "milestone",
   "actor_id": "actor:boss", "created_at": "2026-12-16T00:01:00.000Z",
   "payload": {"display_name": "Deleted milestone", "domain_id": "${DOMAIN_ID}",
               "slug": "${MILESTONE_SLUG}", "title": "Deleted milestone, published again"}}
]}
JSON
push without "${OUT}/spec-without.json"
check "the entry is accepted" "accepted" "$(result without 0 status)"
curl -s -o "${OUT}/domain.json" -H "Authorization: Bearer front-session-stage-three" \
    "${BASE}/deleted?format=json"
check "the card of the deleted milestone is still gone" "${PLAIN_SLUG}" "$(slugs domain.json)"
check "the ticket of the deleted milestone is still gone" "${PLAIN_TICKET_ID}" \
    "$(tickets domain.json)"
check "the ticket of the deleted milestone is still not counted" "1" "$(total domain.json)"
check "the page of the deleted milestone is still a 404" "404" \
    "$(status "/deleted@${MILESTONE_SLUG}?format=json")"
check "the page of the ticket of the deleted milestone is still a 404" "404" \
    "$(status "/deleted!1?format=json")"
note ""

note "== 3. the milestone is published again with deleted false =="
# The way back is the explicit `deleted: false`, and not the omission of the mark.
cat > "${OUT}/spec-false.json" <<JSON
{"entries": [
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b08", "kind": "milestone",
   "actor_id": "actor:boss", "created_at": "2026-12-16T00:02:00.000Z",
   "payload": {"deleted": false, "display_name": "Deleted milestone",
               "domain_id": "${DOMAIN_ID}", "slug": "${MILESTONE_SLUG}",
               "title": "Deleted milestone, brought back"}}
]}
JSON
push false "${OUT}/spec-false.json"
check "the entry is accepted" "accepted" "$(result false 0 status)"
curl -s -o "${OUT}/domain.json" -H "Authorization: Bearer front-session-stage-three" \
    "${BASE}/deleted?format=json"
check "the card of the milestone is back" "${MILESTONE_SLUG} ${PLAIN_SLUG}" "$(slugs domain.json)"
check "the ticket of the milestone is back" "${TICKET_ID} ${PLAIN_TICKET_ID}" \
    "$(tickets domain.json)"
check "the ticket of the milestone is counted again" "2" "$(total domain.json)"
check "the key of the milestone is back in the aggregates" "${MILESTONE_SLUG} ${PLAIN_SLUG}" \
    "$(milestone_keys domain.json)"
check "the page of the milestone answers again" "200" \
    "$(status "/deleted@${MILESTONE_SLUG}?format=json")"
check "the page of the ticket of the milestone answers again" "200" \
    "$(status "/deleted!1?format=json")"
note ""

note "== 4. the deletion hides the tickets from the authenticated viewer too =="
# The deletion is a system of its own and not a cut of the visibility (design 9.3).
cat > "${OUT}/spec-true.json" <<JSON
{"entries": [
  {"id": "018f4c60-0000-7a3e-9c55-2b8e1f0d3b09", "kind": "milestone",
   "actor_id": "actor:boss", "created_at": "2026-12-16T00:03:00.000Z",
   "payload": {"deleted": true, "display_name": "Deleted milestone",
               "domain_id": "${DOMAIN_ID}", "slug": "${MILESTONE_SLUG}",
               "title": "Deleted milestone, marked again"}}
]}
JSON
push true "${OUT}/spec-true.json"
check "the entry is accepted" "accepted" "$(result true 0 status)"
curl -s -o "${OUT}/authenticated.json" -H "Authorization: Bearer front-session-boss" \
    "${BASE}/deleted?format=json"
check "the card is gone for the authenticated viewer too" "${PLAIN_SLUG}" \
    "$(slugs authenticated.json)"
check "the ticket is gone for the authenticated viewer too" "${PLAIN_TICKET_ID}" \
    "$(tickets authenticated.json)"
check "the ticket is not counted for the authenticated viewer either" "1" \
    "$(total authenticated.json)"
check "the page of the milestone is a 404 for the authenticated viewer too" "404" \
    "$(status "/deleted@${MILESTONE_SLUG}?format=json" front-session-boss)"
check "the page of the ticket is a 404 for the authenticated viewer too" "404" \
    "$(status "/deleted!1?format=json" front-session-boss)"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
