#!/usr/bin/env bash
#
# The smoke test of the disclosure levels of the front (MCT-0030, TOWER-7-DISCLOSURE;
# extended by MCT-0031, TOWER-7-DISCLOSURE-2, with the re-setting scenario, and by MCT-0034,
# TOWER-7-DISCLOSURE-3, with the ticket that is published in two entries).
#
# The test:
#
#   1. boots the PHP tower with the conformance seed on a local port, in a throwaway database,
#   2. pushes the seed of the levels into it, so that the front holds one domain per level
#      (`full_closed`, `progress_open`, `summary_open` and `full_open`),
#   3. checks with curl:
#        - the page of a domain at `full_closed` shows the vitals only, and no rate, no list and
#          no text,
#        - the page of a domain at `progress_open` shows the vitals and the rate, and no list,
#        - the page of a domain at `summary_open` shows the lists,
#        - the page of a ticket below `summary_open` answers a 404,
#        - the instruction and the note appear only on the pages of the nodes at `full_open`,
#          and only for the authenticated viewer,
#        - the marker string inside the instruction and the note appears nowhere in the
#          anonymous HTML and in the anonymous JSON of any page,
#        - the legacy value `public` still means `summary_open`,
#   4. re-sets the `summary` domain (MCT-0031): pushes a newer `full_open` rule for the same
#      domain and shows that the authenticated viewer now sees the instruction while the
#      anonymous viewer stays capped, then pushes a newer `full_closed` rule and shows that
#      the node drops to the vitals only.
#   5. re-publishes a ticket in a second entry (MCT-0034): shows that the page of the ticket
#      carries no instruction before the second entry, and that it carries the instruction of the
#      second entry afterwards, for the authenticated viewer only. The second entry is of the kind
#      `ticket` and carries the whole state of the ticket plus the instruction, the shape the
#      production ledger has.
#   6. collapses the identities (MCT-0035, TOWER-7-DISCLOSURE-4): publishes a ticket and a
#      milestone again in a second entry and shows that the front still shows the ticket once and
#      the milestone once, that the vitals of the domain count the ticket once, that the ticket
#      carries the state of the newest entry, and that the milestone page shows the note of the
#      newest entry.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_levels.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-levels-test"
PORT="${TOWER_FRONT_LEVELS_PORT:-8200}"
HOST="127.0.0.1"
REPOSITORY="front"

# The marker string inside the instruction and the note of the seed. The test greps for it.
MARKER="LEVELMARKER-7b3f9c2a"

# The domain of the ticket that is published in two entries (section 11). The seed holds it at
# `full_open`, so that the instruction of the ticket may be seen at all.
REPUBLISHED_DOMAIN="018f4c30-8888-7a3e-9c55-2b8e1f0d3c61"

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

contains() {
    # contains <name> <needle> <file>
    local name="$1"
    local needle="$2"
    local file="$3"
    if grep -q -- "${needle}" "${file}"; then
        printf 'PASS  %-52s found\n' "${name}"
    else
        printf 'FAIL  %-52s %s was not found\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    fi
}

absent() {
    # absent <name> <needle> <file>
    local name="$1"
    local needle="$2"
    local file="$3"
    if grep -q -- "${needle}" "${file}"; then
        printf 'FAIL  %-52s %s was found\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    else
        printf 'PASS  %-52s absent\n' "${name}"
    fi
}

note "== booting the tower =="
note "port ${PORT}, database ${DB}"

TOWER_DATABASE_PATH="${DB}" TOWER_SEED=1 \
    php -S "${HOST}:${PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${OUT}/server.log" 2>&1 &
SERVER_PID=$!

# The tower is up when it answers.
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

# The seed of the levels, so that the front holds one domain per level.
SETUP="${OUT}/setup.json"
php "${REPOSITORY_ROOT}/tools/build_front_levels_seed.php" > "${SETUP}"

PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${SETUP}")"
REJECTED="$(printf '%s' "${PUSH}" | grep -c '"rejected"' || true)"
check "the seed was accepted" "0" "${REJECTED}"
note ""

BASE="http://${HOST}:${PORT}/${REPOSITORY}.mewmew"
AUTH=(-H "Authorization: Bearer front-session-boss")

# The level of a page is written in the attribute of the page element.
level_of() {
    # level_of <file>
    grep -o 'data-level="[^"]*"' "$1" | head -1 | sed 's/.*="//; s/"$//'
}

note "== 1. the domain at full_closed =="
curl -s -o "${OUT}/closed.html" "${BASE}/closed"
check "the level of the page" "full_closed" "$(level_of "${OUT}/closed.html")"
contains "the page holds the overview" 'data-overview="totals"' "${OUT}/closed.html"
contains "the page holds the vitals" 'data-vital="completed"' "${OUT}/closed.html"
contains "the page holds the cancelled count" 'data-vital="cancelled"' "${OUT}/closed.html"
absent "the page holds no rate" 'class="bar"' "${OUT}/closed.html"
absent "the page holds no group counts" 'data-group="moving"' "${OUT}/closed.html"
absent "the page holds no status counts" 'data-status="new"' "${OUT}/closed.html"
absent "the page holds no story" '<p class="story-text">' "${OUT}/closed.html"
absent "the page holds no milestone index" 'data-index="milestones"' "${OUT}/closed.html"
absent "the page holds no domain index" 'data-index="domains"' "${OUT}/closed.html"
absent "the page holds no ticket" "LEVELS-0001" "${OUT}/closed.html"
curl -s -o "${OUT}/closed.json" "${BASE}/closed?format=json"
check "the aggregates count the ticket of the closed domain" "1" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/closed.json'))['totals']['total'])")"
check "the items of the closed domain are not listed" "0" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/closed.json'))['items']))")"
note ""

note "== 2. the domain at progress_open =="
curl -s -o "${OUT}/progress.html" "${BASE}/progress"
check "the level of the page" "progress_open" "$(level_of "${OUT}/progress.html")"
contains "the page holds the vitals" 'data-vital="completed"' "${OUT}/progress.html"
contains "the page holds the rate" 'class="bar"' "${OUT}/progress.html"
contains "the page holds the percent" 'bar-label"' "${OUT}/progress.html"
absent "the page holds no ticket" "LEVELS-0002" "${OUT}/progress.html"
absent "the page holds no milestone index" 'data-index="milestones"' "${OUT}/progress.html"
note ""

note "== 3. the domain at summary_open =="
curl -s -o "${OUT}/summary.html" "${BASE}/summary"
check "the level of the page" "summary_open" "$(level_of "${OUT}/summary.html")"
contains "the page holds the rate" 'class="bar"' "${OUT}/summary.html"
contains "the page holds the milestone index" 'data-index="milestones"' "${OUT}/summary.html"
contains "the page holds the story" '<p class="story-text">' "${OUT}/summary.html"
curl -s -o "${OUT}/summary-milestone.html" "${BASE}/summary@sm1"
check "the level of the milestone page" "summary_open" "$(level_of "${OUT}/summary-milestone.html")"
contains "the milestone page lists the ticket" "LEVELS-0003" "${OUT}/summary-milestone.html"
contains "the milestone page holds the status of the ticket" "未着手" "${OUT}/summary-milestone.html"
note ""

note "== 4. the domain at full_open =="
curl -s -o "${OUT}/full.html" "${BASE}/full"
check "the level of the page for the anonymous viewer" "summary_open" \
    "$(level_of "${OUT}/full.html")"
curl -s -o "${OUT}/full-auth.html" "${AUTH[@]}" "${BASE}/full"
check "the level of the page for the authenticated viewer" "full_open" \
    "$(level_of "${OUT}/full-auth.html")"
contains "the authenticated page holds the milestone index" 'data-index="milestones"' \
    "${OUT}/full-auth.html"
note ""

note "== 5. the ticket below summary_open =="
curl -s -o /dev/null -w "%{http_code}" "${BASE}/closed!1" > "${OUT}/closed-ticket.status"
check "the ticket at full_closed answers a 404" "404" "$(cat "${OUT}/closed-ticket.status")"
curl -s -o /dev/null -w "%{http_code}" "${BASE}/progress!2" > "${OUT}/progress-ticket.status"
check "the ticket at progress_open answers a 404" "404" "$(cat "${OUT}/progress-ticket.status")"
curl -s -o /dev/null -w "%{http_code}" "${AUTH[@]}" "${BASE}/closed!1" \
    > "${OUT}/closed-ticket-auth.status"
check "the ticket at full_closed answers a 404 for the authenticated viewer" "404" \
    "$(cat "${OUT}/closed-ticket-auth.status")"
curl -s -o /dev/null -w "%{http_code}" "${BASE}/summary!3" > "${OUT}/summary-ticket.status"
check "the ticket at summary_open answers a 200" "200" "$(cat "${OUT}/summary-ticket.status")"
note ""

note "== 6. the instruction and the note =="
curl -s -o "${OUT}/full-milestone.html" "${AUTH[@]}" "${BASE}/full@fm1"
contains "the milestone page of the authenticated viewer holds the note" "${MARKER}" \
    "${OUT}/full-milestone.html"
contains "the milestone page holds the section of the note" 'data-note="milestone"' \
    "${OUT}/full-milestone.html"
curl -s -o "${OUT}/full-milestone-anon.html" "${BASE}/full@fm1"
absent "the milestone page of the anonymous viewer holds no note" "${MARKER}" \
    "${OUT}/full-milestone-anon.html"
absent "the milestone page of the anonymous viewer holds no section of the note" \
    'data-note="milestone"' "${OUT}/full-milestone-anon.html"
curl -s -o "${OUT}/full-ticket.html" "${AUTH[@]}" "${BASE}/full@fm1!4"
contains "the ticket page of the authenticated viewer holds the instruction" "${MARKER}" \
    "${OUT}/full-ticket.html"
contains "the ticket page holds the section of the instruction" 'data-instruction="ticket"' \
    "${OUT}/full-ticket.html"
curl -s -o "${OUT}/full-ticket-anon.html" "${BASE}/full@fm1!4"
absent "the ticket page of the anonymous viewer holds no instruction" "${MARKER}" \
    "${OUT}/full-ticket-anon.html"
absent "the ticket page of the anonymous viewer holds no section of the instruction" \
    'data-instruction="ticket"' "${OUT}/full-ticket-anon.html"
curl -s -o "${OUT}/summary-ticket-auth.html" "${AUTH[@]}" "${BASE}/summary@sm1!3"
absent "the ticket at summary_open holds no instruction" "${MARKER}" \
    "${OUT}/summary-ticket-auth.html"
absent "the ticket at summary_open holds no section of the instruction" \
    'data-instruction="ticket"' "${OUT}/summary-ticket-auth.html"
note ""

note "== 7. no trace of the full text in the anonymous view =="
TRACE=0
for path in "" "closed" "progress" "summary" "full" "closed@cm1" "summary@sm1" "full@fm1" \
    "summary!3" "full!4" "full@fm1!4"; do
    curl -s -o "${OUT}/trace.html" "${BASE}/${path}"
    if grep -q -- "${MARKER}" "${OUT}/trace.html"; then
        note "the HTML of ${path} holds the marker"
        TRACE=$((TRACE + 1))
    fi
    curl -s -o "${OUT}/trace.json" "${BASE}/${path}?format=json"
    if grep -q -- "${MARKER}" "${OUT}/trace.json"; then
        note "the JSON of ${path} holds the marker"
        TRACE=$((TRACE + 1))
    fi
done
check "no anonymous page holds the marker" "0" "${TRACE}"
note ""

note "== 8. the legacy values =="
curl -s -o "${OUT}/probe.json" -H "Authorization: Bearer token-boss" \
    "${BASE}/api/v1/visibility?subject=%7B%22type%22%3A%22domain%22%2C%22value%22%3A%22018f4c30-3333-7a3e-9c55-2b8e1f0d3c61%22%2C%22domain_id%22%3A%22018f4c30-3333-7a3e-9c55-2b8e1f0d3c61%22%7D"
check "the legacy value public answers the legacy name" "public" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/probe.json'))['value'])")"
check "the legacy value public answers the level summary_open" "summary_open" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/probe.json'))['level'])")"
curl -s -o "${OUT}/probe-full.json" -H "Authorization: Bearer token-boss" \
    "${BASE}/api/v1/visibility?subject=%7B%22type%22%3A%22domain%22%2C%22value%22%3A%22018f4c30-4444-7a3e-9c55-2b8e1f0d3c61%22%2C%22domain_id%22%3A%22018f4c30-4444-7a3e-9c55-2b8e1f0d3c61%22%7D"
check "the level of the domain at full_open" "full_open" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/probe-full.json'))['level'])")"
note ""

note "== 9. the complete flag =="
check "the anonymous view of the closed domain is not complete" "False" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/closed.json'))['complete'])")"
curl -s -o "${OUT}/full-auth.json" "${AUTH[@]}" "${BASE}/full?format=json"
check "the authenticated view of the full domain is complete" "True" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/full-auth.json'))['complete'])")"
note ""

note "== 10. the re-setting of a domain (MCT-0031) =="
SUMMARY_DOMAIN="018f4c30-3333-7a3e-9c55-2b8e1f0d3c61"
# The seed set the summary domain to `summary_open` with the legacy value `public`. A newer
# `full_open` rule for the same domain raises it: two rules of the same subject are a setting
# change, and the newest rule wins.
php "${REPOSITORY_ROOT}/tools/make_visibility_rule_push.php" \
    "018f4c31-0000-7a3e-9c55-2b8e1f0d3c10" domain "${SUMMARY_DOMAIN}" full_open \
    > "${OUT}/reset-open.json"
PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/reset-open.json")"
ACCEPTED="$(printf '%s' "${PUSH}" | grep -c '"status":"accepted"' || true)"
check "the newer full_open rule was accepted" "1" "${ACCEPTED}"
curl -s -o "${OUT}/reset-ticket-auth.html" "${AUTH[@]}" "${BASE}/summary@sm1!3"
contains "the authenticated viewer now sees the instruction" "${MARKER}" \
    "${OUT}/reset-ticket-auth.html"
curl -s -o "${OUT}/reset-ticket-auth.json" "${AUTH[@]}" "${BASE}/summary@sm1!3?format=json"
check "the raised ticket is at full_open for the authenticated viewer" "full_open" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/reset-ticket-auth.json'))['target']['level'])")"
curl -s -o "${OUT}/reset-ticket-anon.html" "${BASE}/summary@sm1!3"
absent "the anonymous viewer sees no instruction" "${MARKER}" \
    "${OUT}/reset-ticket-anon.html"
curl -s -o "${OUT}/reset-ticket-anon.json" "${BASE}/summary@sm1!3?format=json"
check "the raised ticket stays capped for the anonymous viewer" "summary_open" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/reset-ticket-anon.json'))['target']['level'])")"
# A still newer `full_closed` rule lowers the same domain again: the node drops to the vitals
# only.
php "${REPOSITORY_ROOT}/tools/make_visibility_rule_push.php" \
    "018f4c31-0000-7a3e-9c55-2b8e1f0d3c11" domain "${SUMMARY_DOMAIN}" full_closed \
    > "${OUT}/reset-closed-push.json"
PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/reset-closed-push.json")"
ACCEPTED="$(printf '%s' "${PUSH}" | grep -c '"status":"accepted"' || true)"
check "the newer full_closed rule was accepted" "1" "${ACCEPTED}"
curl -s -o "${OUT}/reset-closed.json" "${BASE}/summary?format=json"
check "the lowered domain is at full_closed" "full_closed" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/reset-closed.json'))['target']['level'])")"
check "the lowered domain still counts its ticket" "1" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/reset-closed.json'))['totals']['total'])")"
check "the lowered domain lists nothing" "0" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/reset-closed.json'))['items']))")"
curl -s -o "${OUT}/reset-closed.html" "${BASE}/summary"
check "the lowered page is at full_closed" "full_closed" "$(level_of "${OUT}/reset-closed.html")"
contains "the lowered page holds the vitals" 'data-vital="completed"' "${OUT}/reset-closed.html"
absent "the lowered page holds no ticket" "LEVELS-0003" "${OUT}/reset-closed.html"
curl -s -o /dev/null -w "%{http_code}" "${BASE}/summary!3" > "${OUT}/reset-ticket.status"
check "the lowered ticket answers a 404" "404" "$(cat "${OUT}/reset-ticket.status")"
note ""

note "== 11. the ticket that is published again in a second entry (MCT-0034) =="
# The seed registered the ticket `LEVELS-0008` without an instruction. The second entry
# re-publishes the ticket with the instruction, the way the production ledger publishes it: the
# ticket is registered first, and the instruction comes later, in an entry of the kind `ticket`
# whose payload carries the whole state of the ticket plus the instruction.
#
# The instruction of a ticket is the one of the newest entry of the ticket that carries one, the
# same way the state is read. The entry that registered the ticket carries the identity of the
# page, not the instruction.
curl -s -o "${OUT}/republished-ticket.html" "${AUTH[@]}" "${BASE}/republished!8"
absent "the ticket has no instruction before the second entry" "${MARKER}" \
    "${OUT}/republished-ticket.html"
absent "the ticket has no section of the instruction before the second entry" \
    'data-instruction="ticket"' "${OUT}/republished-ticket.html"
php "${REPOSITORY_ROOT}/tools/make_republished_ticket_push.php" \
    "018f4c31-0000-7a3e-9c55-2b8e1f0d3c23" LEVELS-0008 \
    "${REPUBLISHED_DOMAIN}" \
    "The instruction published in a second entry: ${MARKER}" \
    > "${OUT}/republished-ticket-push.json"
PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/republished-ticket-push.json")"
ACCEPTED="$(printf '%s' "${PUSH}" | grep -c '"status":"accepted"' || true)"
check "the second entry of the ticket was accepted" "1" "${ACCEPTED}"
curl -s -o "${OUT}/republished-ticket-auth.html" "${AUTH[@]}" "${BASE}/republished!8"
contains "the authenticated viewer sees the instruction of the second entry" "${MARKER}" \
    "${OUT}/republished-ticket-auth.html"
contains "the page holds the section of the instruction" 'data-instruction="ticket"' \
    "${OUT}/republished-ticket-auth.html"
curl -s -o "${OUT}/republished-ticket-auth.json" "${AUTH[@]}" "${BASE}/republished!8?format=json"
check "the JSON carries the instruction of the second entry" \
    "The instruction published in a second entry: ${MARKER}" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/republished-ticket-auth.json'))['items'][0]['instruction'])")"
curl -s -o "${OUT}/republished-ticket-anon.html" "${BASE}/republished!8"
absent "the anonymous viewer sees no instruction of the second entry" "${MARKER}" \
    "${OUT}/republished-ticket-anon.html"
absent "the anonymous viewer sees no section of the instruction" 'data-instruction="ticket"' \
    "${OUT}/republished-ticket-anon.html"
curl -s -o "${OUT}/republished-ticket-anon.json" "${BASE}/republished!8?format=json"
check "the anonymous JSON carries no instruction of the second entry" "None" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/republished-ticket-anon.json'))['items'][0].get('instruction'))")"
note ""

note "== 12. the identities are collapsed (MCT-0035) =="
# The ledger is append only: publishing a ticket or a milestone again adds another entry, and the
# publish contract is "the newest entry is the current state; re-publishing updates in place". So
# the front reads an identity, not an entry: a ticket appears exactly once, by its ticket id, and
# a milestone appears exactly once, by its domain id and its slug.
#
# The seed registered the ticket `LEVELS-0009` with the state `new` and the milestone `cm2`
# without a note. Both are published again here, in a second entry: the ticket with the state
# `accepted` and the instruction, the milestone with the note.
COLLAPSED_DOMAIN="018f4c30-aaaa-7a3e-9c55-2b8e1f0d3c61"
curl -s -o "${OUT}/collapsed.json" "${BASE}/collapsed?format=json"
check "the collapsed domain counts the ticket once" "1" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/collapsed.json'))['totals']['total'])")"
check "the collapsed domain lists the ticket once" "1" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/collapsed.json'))['items']))")"
check "the collapsed domain holds one card for the milestone" "1" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/collapsed.json'))['milestones']))")"
check "the ticket carries the state of its first entry" "new" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/collapsed.json'))['items'][0].get('state'))")"
# The ticket is published again with the state `accepted` and the instruction.
php "${REPOSITORY_ROOT}/tools/make_republished_ticket_push.php" \
    "018f4c31-0000-7a3e-9c55-2b8e1f0d3c34" LEVELS-0009 \
    "${COLLAPSED_DOMAIN}" \
    "The instruction published in a second entry: ${MARKER}" accepted \
    > "${OUT}/collapsed-ticket-push.json"
PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/collapsed-ticket-push.json")"
ACCEPTED="$(printf '%s' "${PUSH}" | grep -c '"status":"accepted"' || true)"
check "the second entry of the ticket was accepted" "1" "${ACCEPTED}"
# The milestone is published again with the note.
php "${REPOSITORY_ROOT}/tools/make_republished_milestone_push.php" \
    "018f4c31-0000-7a3e-9c55-2b8e1f0d3c35" \
    "${COLLAPSED_DOMAIN}" cm2 \
    "The note published in a second entry: ${MARKER}" \
    > "${OUT}/collapsed-milestone-push.json"
PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/collapsed-milestone-push.json")"
ACCEPTED="$(printf '%s' "${PUSH}" | grep -c '"status":"accepted"' || true)"
check "the second entry of the milestone was accepted" "1" "${ACCEPTED}"
curl -s -o "${OUT}/collapsed-after.json" "${BASE}/collapsed?format=json"
check "the collapsed domain still counts the ticket once" "1" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/collapsed-after.json'))['totals']['total'])")"
check "the collapsed domain still lists the ticket once" "1" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/collapsed-after.json'))['items']))")"
check "the collapsed domain still holds one card for the milestone" "1" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/collapsed-after.json'))['milestones']))")"
check "the ticket carries the state of the newest entry" "accepted" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/collapsed-after.json'))['items'][0].get('state'))")"
curl -s -o "${OUT}/collapsed-ticket-auth.json" "${AUTH[@]}" "${BASE}/collapsed!9?format=json"
check "the ticket page carries the instruction of the second entry" \
    "The instruction published in a second entry: ${MARKER}" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/collapsed-ticket-auth.json'))['items'][0].get('instruction'))")"
curl -s -o "${OUT}/collapsed-milestone-auth.json" "${AUTH[@]}" "${BASE}/collapsed@cm2?format=json"
check "the milestone page carries the note of the second entry" \
    "The note published in a second entry: ${MARKER}" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/collapsed-milestone-auth.json'))['milestones'][0].get('note'))")"
curl -s -o "${OUT}/collapsed-milestone-auth.html" "${AUTH[@]}" "${BASE}/collapsed@cm2"
contains "the milestone page holds the section of the note" 'data-note="milestone"' \
    "${OUT}/collapsed-milestone-auth.html"
curl -s -o "${OUT}/collapsed-milestone-anon.json" "${BASE}/collapsed@cm2?format=json"
check "the anonymous viewer sees no note of the second entry" "None" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/collapsed-milestone-anon.json'))['milestones'][0].get('note'))")"
curl -s -o "${OUT}/collapsed-ticket-anon.json" "${BASE}/collapsed!9?format=json"
check "the anonymous viewer sees no instruction of the second entry" "None" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/collapsed-ticket-anon.json'))['items'][0].get('instruction'))")"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
