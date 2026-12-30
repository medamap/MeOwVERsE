#!/usr/bin/env bash
#
# The smoke test of the pages of the front (MCT-0028, TOWER-5-FRONT, deliverable, verification).
#
# The test:
#
#   1. boots the PHP tower with the conformance seed on a local port, in a throwaway database,
#   2. pushes the seed of the pages into it, so that the front holds a domain tree of three
#      levels, two milestones and tickets of one and of two entries,
#   3. checks with curl:
#        - the top page shows the totals and the links of the milestones, and does not dump the
#          tickets,
#        - the page of a milestone lists its tickets,
#        - the page of a ticket shows both of its entries in the history,
#        - the forms @slug, @slug!number, domain!number and the nested domain forms resolve,
#        - a milestone and a ticket that contradict each other answer a 404,
#        - an unknown @slug answers a 404, and an unknown !number answers a 404,
#        - a private ticket answers a 404 for the anonymous view and a 200 for the authenticated
#          one.
#   4. counts the identities (TOWER-7-DISCLOSURE-4): the seed holds a ticket that is published in
#      two entries, so the front shows it once and counts it once.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_pages.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-pages-test"
PORT="${TOWER_FRONT_PAGES_PORT:-8200}"
HOST="127.0.0.1"
REPOSITORY="front"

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

# The seed of the pages, so that the front holds something to show.
SETUP="${OUT}/setup.json"
php "${REPOSITORY_ROOT}/tools/build_front_pages_seed.php" > "${SETUP}"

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

# The stage 3 of the accounts (TOWER-11-DISCLOSURE-STAGES). The anonymous viewer is capped at the
# vitals, so the paths that carry lists are read with the stage 3: its cap is `full_open`, and
# the rules of the seed are `full_open` too.
STAGE_THREE=(-H "Authorization: Bearer front-session-stage-three")

note "== 1. the top page of the repository =="
curl -s -D "${OUT}/top.headers" -o "${OUT}/top.html" "${STAGE_THREE[@]}" "${BASE}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/top.headers")"
check "status of the top page" "200" "${STATUS}"
contains "the top page holds the total overview" 'data-overview="totals"' "${OUT}/top.html"
contains "the top page holds the milestone index" 'data-index="milestones"' "${OUT}/top.html"
# The seed holds four ticket entries, but only three distinct tickets the anonymous viewer may
# count: the ticket `PAGES-0028` is published in two entries, and the ticket `PAGES-0009` is
# private. The front counts the identities and not the entries, so the anonymous view reads
# three (TOWER-7-DISCLOSURE-4).
curl -s -o "${OUT}/top-anon.html" "${BASE}"
contains "the anonymous top page holds the number of the tickets" '3</span>' "${OUT}/top-anon.html"
absent "the anonymous top page does not read the number of the entries" '4</span>' "${OUT}/top-anon.html"
# The stage 3 is outside the cut of the visibility, so the private ticket is counted for it too:
# the whole repository holds four distinct tickets.
contains "the top page holds the number of the tickets" '4</span>' "${OUT}/top.html"
contains "the top page links the milestone m6" 'href="/front.mewmew/mac-port@m6"' "${OUT}/top.html"
contains "the top page links the milestone tenant-open" 'href="/front.mewmew/mac-port/disk@tenant-open"' "${OUT}/top.html"
contains "the top page links the domain" 'href="/front.mewmew/mac-port"' "${OUT}/top.html"
absent "the top page does not dump the tickets" "PAGES-0411" "${OUT}/top.html"
absent "the top page does not dump the second ticket" "PAGES-0028" "${OUT}/top.html"
note ""

note "== 2. the page of a milestone =="
curl -s -D "${OUT}/milestone.headers" -o "${OUT}/milestone.html" "${STAGE_THREE[@]}" "${BASE}/mac-port@m6"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/milestone.headers")"
check "status of the milestone page" "200" "${STATUS}"
contains "the milestone page holds the breadcrumb" 'class="breadcrumbs"' "${OUT}/milestone.html"
contains "the milestone page holds the slug" 'm6' "${OUT}/milestone.html"
contains "the milestone page lists the ticket of the milestone" "PAGES-0411" "${OUT}/milestone.html"
contains "the milestone page links the ticket in its full form" 'href="/front.mewmew/mac-port@m6!411"' "${OUT}/milestone.html"
absent "the milestone page does not list the ticket of another milestone" "PAGES-0028" "${OUT}/milestone.html"
# The ticket `PAGES-0028` is published in two entries, so the page of its milestone lists it
# once: the front counts the identities, not the entries (TOWER-7-DISCLOSURE-4).
curl -s -o "${OUT}/milestone-two.json" "${STAGE_THREE[@]}" "${BASE}/mac-port/disk@tenant-open?format=json"
check "the milestone page lists the ticket of two entries once" "1" \
    "$(python3 -c "import json; print(sum(1 for i in json.load(open('${OUT}/milestone-two.json'))['items'] if i.get('ticket_id') == 'PAGES-0028'))")"
check "the milestone page counts the ticket of two entries once" "1" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/milestone-two.json'))['totals']['total'])")"
note ""

note "== 3. the page of a ticket =="
curl -s -D "${OUT}/ticket.headers" -o "${OUT}/ticket.html" "${STAGE_THREE[@]}" "${BASE}/mac-port/disk@tenant-open!28"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/ticket.headers")"
check "status of the ticket page" "200" "${STATUS}"
contains "the ticket page holds the identity of the ticket" "PAGES-0028" "${OUT}/ticket.html"
contains "the ticket page holds the history" 'data-history="ticket"' "${OUT}/ticket.html"
contains "the first entry of the history is the newest one" "進行中" "${OUT}/ticket.html"
contains "the history holds the second entry too" "未着手" "${OUT}/ticket.html"
note ""

note "== 4. the forms of the address =="
curl -s -o "${OUT}/form-1.json" -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/@m6?format=json" > "${OUT}/form-1.status"
check "the form @slug resolves" "200" "$(cat "${OUT}/form-1.status")"
curl -s -o "${OUT}/form-2.json" -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/@m6!411?format=json" > "${OUT}/form-2.status"
check "the form @slug!number resolves" "200" "$(cat "${OUT}/form-2.status")"
curl -s -o "${OUT}/form-3.json" -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/mac-port!411?format=json" > "${OUT}/form-3.status"
check "the form domain!number resolves" "200" "$(cat "${OUT}/form-3.status")"
curl -s -o "${OUT}/form-4.json" -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/mac-port/disk!28?format=json" > "${OUT}/form-4.status"
check "the form of a nested domain resolves" "200" "$(cat "${OUT}/form-4.status")"
curl -s -o "${OUT}/form-5.json" -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/mac-port/disk@tenant-open!28?format=json" > "${OUT}/form-5.status"
check "the form of a nested domain with a milestone resolves" "200" "$(cat "${OUT}/form-5.status")"
curl -s -o "${OUT}/form-6.json" -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/mac-port/disk/format!7?format=json" > "${OUT}/form-6.status"
check "the form of the deepest domain resolves" "200" "$(cat "${OUT}/form-6.status")"
# The ROOT form `!number` names a ticket whose current milestone binding is null
# (TOWER-8-UNASSIGNED). The ticket `PAGES-0007` lives under no milestone, so the root form
# resolves it.
curl -s -o "${OUT}/form-7.json" -w "%{http_code}" "${STAGE_THREE[@]}" "${BASE}/!7?format=json" > "${OUT}/form-7.status"
check "the form !number resolves a milestone-less ticket" "200" "$(cat "${OUT}/form-7.status")"
check "the root form carries the milestone-less ticket" "PAGES-0007" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/form-7.json'))['items'][0]['ticket_id'])")"
# The ticket `PAGES-0411` carries the milestone `m6`, so its canonical address is the milestone
# one, and the root form of it answers a 404.
curl -s -o /dev/null -w "%{http_code}" "${BASE}/!411" > "${OUT}/form-8.status"
check "the form !number of a bound ticket answers a 404" "404" "$(cat "${OUT}/form-8.status")"
note ""

note "== 5. the contradictions answer a 404 =="
curl -s -o /dev/null -w "%{http_code}" "${BASE}/mac-port@m6!28" > "${OUT}/bad-1.status"
check "a ticket of another milestone answers a 404" "404" "$(cat "${OUT}/bad-1.status")"
curl -s -o /dev/null -w "%{http_code}" "${BASE}/mac-port@nosuchmilestone" > "${OUT}/bad-2.status"
check "an unknown milestone answers a 404" "404" "$(cat "${OUT}/bad-2.status")"
curl -s -o /dev/null -w "%{http_code}" "${BASE}/!99999" > "${OUT}/bad-3.status"
check "an unknown ticket number answers a 404" "404" "$(cat "${OUT}/bad-3.status")"
curl -s -o /dev/null -w "%{http_code}" "${BASE}/nosuchdomain@tenant-open" > "${OUT}/bad-4.status"
check "an unknown domain answers a 404" "404" "$(cat "${OUT}/bad-4.status")"
curl -s -o /dev/null -w "%{http_code}" "${BASE}/mac-port@tenant-open!411" > "${OUT}/bad-5.status"
check "a ticket of another milestone of the same tree answers a 404" "404" "$(cat "${OUT}/bad-5.status")"
note ""

note "== 6. the private ticket =="
curl -s -o /dev/null -w "%{http_code}" "${BASE}/mac-port@m6!9" > "${OUT}/private-anon.status"
check "the private ticket answers a 404 for the anonymous view" "404" "$(cat "${OUT}/private-anon.status")"
curl -s -o /dev/null -w "%{http_code}" "${AUTH[@]}" "${BASE}/mac-port@m6!9" > "${OUT}/private-auth.status"
check "the private ticket answers a 200 for the authenticated view" "200" "$(cat "${OUT}/private-auth.status")"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
