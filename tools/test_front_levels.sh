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
#   7. addresses the ticket that carries no milestone (TOWER-8-UNASSIGNED): publishes a ticket
#      whose payload has NO `milestone` key at all (the shape the production ledger has) and shows
#      that the ROOT address (`/{repository}.mewmew/!{number}`) answers the page of the ticket,
#      that the root of the repository holds the section of the unassigned tickets, that the
#      ticket belongs to no milestone list, and that the instruction gate is the same as
#      everywhere else. The test then publishes the ticket again, in a second entry that DOES
#      carry a milestone, and shows that the ticket leaves the section, that the root address
#      answers a 404, and that the milestone address answers.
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

# The credentials of the stages (TOWER-11-DISCLOSURE-STAGES).
#
# The anonymous viewer and the account of the stage 1 are capped at the vitals
# (`full_closed`), the stage 2 is capped at the rates (`progress_open`) and the stage 3 at
# `full_open`. The boss is outside the stages: it sees the node at the level of its rule.
STAGE_ONE=(-H "Authorization: Bearer front-session-stage-one")
STAGE_TWO=(-H "Authorization: Bearer front-session-stage-two")
STAGE_THREE=(-H "Authorization: Bearer front-session-stage-three")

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
# The clear rate is part of the vitals (TOWER-11-DISCLOSURE-STAGES design 6.5).
contains "the page holds the rate" 'class="bar"' "${OUT}/closed.html"
contains "the page holds the percent" 'bar-label"' "${OUT}/closed.html"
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
# The vitals carry no breakdown (TOWER-11-DISCLOSURE-STAGES design 4.2).
check "the vitals carry no counts by status" "False" \
    "$(python3 -c "import json; print('by_status' in json.load(open('${OUT}/closed.json'))['totals'])")"
check "the vitals carry no counts by milestone" "False" \
    "$(python3 -c "import json; print('by_milestone' in json.load(open('${OUT}/closed.json'))['totals'])")"
check "the vitals carry no counts by domain" "False" \
    "$(python3 -c "import json; print('by_domain' in json.load(open('${OUT}/closed.json'))['totals'])")"
check "the vitals carry the clear rate" "True" \
    "$(python3 -c "import json; print('clear_rate' in json.load(open('${OUT}/closed.json'))['totals'])")"
note ""

note "== 2. the domain at progress_open =="
# The anonymous viewer is capped at the vitals, so the level of the rule is seen by the stage 2,
# whose cap is `progress_open` (TOWER-11-DISCLOSURE-STAGES design 3.3).
curl -s -o "${OUT}/progress.html" "${STAGE_TWO[@]}" "${BASE}/progress"
check "the level of the page" "progress_open" "$(level_of "${OUT}/progress.html")"
contains "the page holds the vitals" 'data-vital="completed"' "${OUT}/progress.html"
contains "the page holds the rate" 'class="bar"' "${OUT}/progress.html"
contains "the page holds the percent" 'bar-label"' "${OUT}/progress.html"
absent "the page holds no ticket" "LEVELS-0002" "${OUT}/progress.html"
absent "the page holds no milestone index" 'data-index="milestones"' "${OUT}/progress.html"
note ""

note "== 3. the domain at summary_open =="
# The stage 3 is capped at `full_open`, and the level of the rule is `summary_open`: the more
# closed side of the two wins (TOWER-11-DISCLOSURE-STAGES design 3.3).
curl -s -o "${OUT}/summary.html" "${STAGE_THREE[@]}" "${BASE}/summary"
check "the level of the page" "summary_open" "$(level_of "${OUT}/summary.html")"
contains "the page holds the rate" 'class="bar"' "${OUT}/summary.html"
contains "the page holds the milestone index" 'data-index="milestones"' "${OUT}/summary.html"
contains "the page holds the story" '<p class="story-text">' "${OUT}/summary.html"
curl -s -o "${OUT}/summary-milestone.html" "${STAGE_THREE[@]}" "${BASE}/summary@sm1"
check "the level of the milestone page" "summary_open" "$(level_of "${OUT}/summary-milestone.html")"
contains "the milestone page lists the ticket" "LEVELS-0003" "${OUT}/summary-milestone.html"
contains "the milestone page holds the status of the ticket" "未着手" "${OUT}/summary-milestone.html"
note ""

note "== 4. the domain at full_open =="
# The anonymous viewer is capped at the vitals, whatever the rule says (TOWER-11-DISCLOSURE-STAGES
# design 5.2).
curl -s -o "${OUT}/full.html" "${BASE}/full"
check "the level of the page for the anonymous viewer" "full_closed" \
    "$(level_of "${OUT}/full.html")"
curl -s -o "${OUT}/full-auth.html" "${AUTH[@]}" "${BASE}/full"
check "the level of the page for the authenticated viewer" "full_open" \
    "$(level_of "${OUT}/full-auth.html")"
contains "the authenticated page holds the milestone index" 'data-index="milestones"' \
    "${OUT}/full-auth.html"
# The stage 3 is capped at `full_open`, and the rule is `full_open` too: the stage 3 sees the
# whole page.
curl -s -o "${OUT}/full-stage-three.html" "${STAGE_THREE[@]}" "${BASE}/full"
check "the level of the page for the stage 3" "full_open" \
    "$(level_of "${OUT}/full-stage-three.html")"
contains "the page of the stage 3 holds the milestone index" 'data-index="milestones"' \
    "${OUT}/full-stage-three.html"
# The stage 2 is capped at `progress_open`: it sees the rates and no list.
curl -s -o "${OUT}/full-stage-two.html" "${STAGE_TWO[@]}" "${BASE}/full"
check "the level of the page for the stage 2" "progress_open" \
    "$(level_of "${OUT}/full-stage-two.html")"
absent "the page of the stage 2 holds no milestone index" 'data-index="milestones"' \
    "${OUT}/full-stage-two.html"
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
# The stage 2 is capped at `progress_open`, which is below `summary_open`: the page of the ticket
# answers a 404 (TOWER-11-DISCLOSURE-STAGES design 4.1).
curl -s -o /dev/null -w "%{http_code}" "${STAGE_TWO[@]}" "${BASE}/summary!3" \
    > "${OUT}/summary-ticket-stage-two.status"
check "the ticket at summary_open answers a 404 for the stage 2" "404" \
    "$(cat "${OUT}/summary-ticket-stage-two.status")"
# The stage 3 sees the lists, so the page of the ticket answers.
curl -s -o /dev/null -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/summary!3" \
    > "${OUT}/summary-ticket.status"
check "the ticket at summary_open answers a 200 for the stage 3" "200" \
    "$(cat "${OUT}/summary-ticket.status")"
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
# The stage 3 sees the instruction of a node whose rule is `full_open`.
curl -s -o "${OUT}/full-ticket-stage-three.html" "${STAGE_THREE[@]}" "${BASE}/full@fm1!4"
contains "the ticket page of the stage 3 holds the instruction" "${MARKER}" \
    "${OUT}/full-ticket-stage-three.html"
# The stage 2 is capped at `progress_open`: the page of the ticket answers a 404.
curl -s -o /dev/null -w "%{http_code}" "${STAGE_TWO[@]}" "${BASE}/full@fm1!4" \
    > "${OUT}/full-ticket-stage-two.status"
check "the ticket page answers a 404 for the stage 2" "404" \
    "$(cat "${OUT}/full-ticket-stage-two.status")"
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
# The rule was raised to `full_open`, and the anonymous viewer stays capped at the vitals: the
# page of the ticket answers a 404 (TOWER-11-DISCLOSURE-STAGES design 5.2).
curl -s -o /dev/null -w "%{http_code}" "${BASE}/summary@sm1!3" \
    > "${OUT}/reset-ticket-anon.status"
check "the raised ticket answers a 404 for the anonymous viewer" "404" \
    "$(cat "${OUT}/reset-ticket-anon.status")"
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
# The anonymous viewer is capped at the vitals, so the page of the ticket answers a 404.
curl -s -o /dev/null -w "%{http_code}" "${BASE}/republished!8" \
    > "${OUT}/republished-ticket-anon.status"
check "the page of the ticket answers a 404 for the anonymous viewer" "404" \
    "$(cat "${OUT}/republished-ticket-anon.status")"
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
curl -s -o "${OUT}/collapsed.json" "${STAGE_THREE[@]}" "${BASE}/collapsed?format=json"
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
curl -s -o "${OUT}/collapsed-after.json" "${STAGE_THREE[@]}" "${BASE}/collapsed?format=json"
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
# The anonymous viewer is capped at the vitals: the pages of the milestone and of the ticket
# answer a 404, so the note and the instruction are nowhere.
curl -s -o /dev/null -w "%{http_code}" "${BASE}/collapsed@cm2" \
    > "${OUT}/collapsed-milestone-anon.status"
check "the milestone page answers a 404 for the anonymous viewer" "404" \
    "$(cat "${OUT}/collapsed-milestone-anon.status")"
curl -s -o /dev/null -w "%{http_code}" "${BASE}/collapsed!9" \
    > "${OUT}/collapsed-ticket-anon.status"
check "the ticket page answers a 404 for the anonymous viewer" "404" \
    "$(cat "${OUT}/collapsed-ticket-anon.status")"
note ""

note "== 13. the ticket that carries no milestone (TOWER-8-UNASSIGNED) =="
# The seed registered the ticket `LEVELS-0010` with a payload that carries NO `milestone` key at
# all. This is the shape the production ledger has: the keys of the payload are `domain_id`,
# `instruction`, `kind`, `labels`, `status` and `title`.
#
# Such a ticket belongs to no milestone, so the milestone form of the address cannot name it. The
# ROOT address (`/{repository}.mewmew/!{number}`) names it instead, and the root of the repository
# holds a section of its own for the tickets that carry no milestone.
UNASSIGNED_DOMAIN="018f4c30-bbbb-7a3e-9c55-2b8e1f0d3c61"
UNASSIGNED_MILESTONE="um1"

# The root address of the ticket answers the page of the ticket.
curl -s -o /dev/null -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/!10" \
    > "${OUT}/unassigned-ticket.status"
check "the root address of the milestone-less ticket answers a 200" "200" \
    "$(cat "${OUT}/unassigned-ticket.status")"
curl -s -o "${OUT}/unassigned-ticket.json" "${STAGE_THREE[@]}" "${BASE}/!10?format=json"
check "the root address carries the ticket" "LEVELS-0010" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/unassigned-ticket.json'))['items'][0]['ticket_id'])")"
check "the ticket of the root address carries no milestone" "None" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/unassigned-ticket.json'))['items'][0].get('milestone'))")"

# The root of the repository holds the section of the unassigned tickets. The seed holds several
# milestone-less tickets (the ticket of the progress domain, the ticket that was published again
# and the one of this section), so the section holds more than one row: what is checked here is
# that the ticket of this section is one of them.
curl -s -o "${OUT}/unassigned-root.json" "${STAGE_THREE[@]}" "${BASE}?format=json"
check "the root carries the unassigned array" "True" \
    "$(python3 -c "import json; print(any(item['ticket_id'] == 'LEVELS-0010' for item in json.load(open('${OUT}/unassigned-root.json'))['unassigned']))")"
check "the unassigned item carries no milestone" "None" \
    "$(python3 -c "import json; print(next(item for item in json.load(open('${OUT}/unassigned-root.json'))['unassigned'] if item['ticket_id'] == 'LEVELS-0010').get('milestone'))")"
curl -s -o "${OUT}/unassigned-root.html" "${STAGE_THREE[@]}" "${BASE}"
contains "the root page holds the section of the unassigned tickets" 'data-section="unassigned"' \
    "${OUT}/unassigned-root.html"
contains "the section of the unassigned tickets is headed" 'マイルストーン未割当' \
    "${OUT}/unassigned-root.html"
contains "the section of the unassigned tickets lists the ticket" "LEVELS-0010" \
    "${OUT}/unassigned-root.html"
contains "the row of the unassigned ticket links to the root address" "/front.mewmew/!10" \
    "${OUT}/unassigned-root.html"

# The ticket belongs to no milestone list.
curl -s -o "${OUT}/unassigned-milestone.json" \
    "${STAGE_THREE[@]}" "${BASE}/unassigned@${UNASSIGNED_MILESTONE}?format=json"
check "the milestone list holds no ticket" "0" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/unassigned-milestone.json'))['items']))")"

# The instruction gate is the same as everywhere else: the instruction is carried for the
# authenticated viewer only, and only at `full_open`.
curl -s -o "${OUT}/unassigned-ticket-auth.json" "${AUTH[@]}" "${BASE}/!10?format=json"
check "the authenticated viewer sees the instruction" \
    "The instruction of the unassigned ticket: ${MARKER}" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/unassigned-ticket-auth.json'))['items'][0].get('instruction'))")"
# The anonymous viewer is capped at the vitals: the page of the ticket answers a 404.
curl -s -o /dev/null -w "%{http_code}" "${BASE}/!10" > "${OUT}/unassigned-ticket-anon.status"
check "the page of the ticket answers a 404 for the anonymous viewer" "404" \
    "$(cat "${OUT}/unassigned-ticket-anon.status")"

# The ticket is published again, in a second entry that DOES carry a milestone. The binding of a
# ticket is the milestone of the newest entry that CARRIES one (MCT-0035), so the ticket leaves
# the section of the unassigned tickets, and its canonical address becomes the milestone one.
php "${REPOSITORY_ROOT}/tools/make_bound_ticket_push.php" \
    "018f4c31-0000-7a3e-9c55-2b8e1f0d3c44" LEVELS-0010 \
    "${UNASSIGNED_DOMAIN}" "${UNASSIGNED_MILESTONE}" \
    > "${OUT}/bound-ticket-push.json"
PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/bound-ticket-push.json")"
ACCEPTED="$(printf '%s' "${PUSH}" | grep -c '"status":"accepted"' || true)"
check "the second entry of the ticket was accepted" "1" "${ACCEPTED}"

curl -s -o "${OUT}/unassigned-root-after.json" "${STAGE_THREE[@]}" "${BASE}?format=json"
check "the root carries no unassigned ticket after the binding" "False" \
    "$(python3 -c "import json; print(any(item['ticket_id'] == 'LEVELS-0010' for item in json.load(open('${OUT}/unassigned-root-after.json')).get('unassigned', [])))")"
curl -s -o /dev/null -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/!10" \
    > "${OUT}/unassigned-ticket-after.status"
check "the root address answers a 404 after the binding" "404" \
    "$(cat "${OUT}/unassigned-ticket-after.status")"
curl -s -o /dev/null -w "%{http_code}" "${STAGE_THREE[@]}" \
    "${BASE}/unassigned@${UNASSIGNED_MILESTONE}!10" > "${OUT}/bound-ticket.status"
check "the milestone address answers a 200 after the binding" "200" \
    "$(cat "${OUT}/bound-ticket.status")"
curl -s -o "${OUT}/bound-ticket.json" \
    "${STAGE_THREE[@]}" "${BASE}/unassigned@${UNASSIGNED_MILESTONE}!10?format=json"
check "the milestone address carries the ticket" "LEVELS-0010" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/bound-ticket.json'))['items'][0]['ticket_id'])")"
check "the ticket of the milestone address carries the milestone" "${UNASSIGNED_MILESTONE}" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/bound-ticket.json'))['items'][0].get('milestone'))")"
curl -s -o "${OUT}/bound-milestone.json" \
    "${STAGE_THREE[@]}" "${BASE}/unassigned@${UNASSIGNED_MILESTONE}?format=json"
check "the milestone list holds the ticket after the binding" "1" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/bound-milestone.json'))['items']))")"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
