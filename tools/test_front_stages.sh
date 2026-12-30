#!/usr/bin/env bash
#
# The smoke test of the disclosure stages of the front (TOWER-11-DISCLOSURE-STAGES).
#
# The test walks the two things the stage is:
#
#   1. the stage of the account is an attribute of the account, and the administrator swaps it
#      with the API of the users: the registration takes it, the change takes it, the list and
#      the detail carry it, and a stage the tower does not know answers 400 `invalid_stage`.
#      A user may not swap its own stage, and the stage of the boss is ignored.
#   2. the stage of the account is the cap of the viewer: the anonymous viewer and the stage 1
#      see the vitals, the stage 2 sees the rates and the rate of every milestone, and the stage
#      3 sees the lists, the instruction and the note. The stage never lifts a rule that is more
#      closed than its cap, and it never opens a rule that says `private`.
#
# The test uses the accounts of the conformance seed: the sessions `front-session-stage-one`,
# `front-session-stage-two` and `front-session-stage-three` are pinned by the seed, so that the
# harness may drive the front without a sign in of its own.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_stages.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-stages-test"
PORT="${TOWER_FRONT_STAGES_PORT:-8213}"
HOST="127.0.0.1"
REPOSITORY="stages"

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
CHECKS=0

note() {
    printf '%s\n' "$*"
}

check() {
    # check <name> <expected> <observed>
    local name="$1"
    local expected="$2"
    local observed="$3"
    CHECKS=$((CHECKS + 1))
    if [ "${expected}" = "${observed}" ]; then
        printf 'PASS  %-58s %s\n' "${name}" "${observed}"
    else
        printf 'FAIL  %-58s expected %s, observed %s\n' "${name}" "${expected}" "${observed}"
        FAILURES=$((FAILURES + 1))
    fi
}

contains() {
    # contains <name> <needle> <file>
    local name="$1"
    local needle="$2"
    local file="$3"
    CHECKS=$((CHECKS + 1))
    if grep -q -- "${needle}" "${file}"; then
        printf 'PASS  %-58s found\n' "${name}"
    else
        printf 'FAIL  %-58s %s was not found\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    fi
}

absent() {
    # absent <name> <needle> <file>
    local name="$1"
    local needle="$2"
    local file="$3"
    CHECKS=$((CHECKS + 1))
    if grep -q -- "${needle}" "${file}"; then
        printf 'FAIL  %-58s %s was found\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    else
        printf 'PASS  %-58s absent\n' "${name}"
    fi
}

json() {
    # json <file> <path> — reads a member out of a JSON document. A member the answer does not
    # carry reads as absent.
    python3 - "$1" "$2" <<'PYTHON'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    document = json.load(handle)
value = document
for key in sys.argv[2].split("."):
    if key == "":
        continue
    try:
        if isinstance(value, list):
            value = value[int(key)]
        else:
            value = value[key]
    except (KeyError, IndexError, TypeError):
        print("")
        sys.exit(0)
if isinstance(value, bool):
    print("true" if value else "false")
elif value is None:
    print("")
else:
    print(value)
PYTHON
}

status() {
    # status <path> [token] — the HTTP status of a request of the front.
    local path="$1"
    local token="${2:-}"
    if [ -n "${token}" ]; then
        curl -s -o /dev/null -w '%{http_code}' \
            -H "Authorization: Bearer ${token}" "http://${HOST}:${PORT}${path}"
    else
        curl -s -o /dev/null -w '%{http_code}' "http://${HOST}:${PORT}${path}"
    fi
}

note "== booting the tower =="
note "port ${PORT}, database ${DB}"

TOWER_DATABASE_PATH="${DB}" TOWER_SEED=1 TOWER_CACHE_PATH=off \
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

# The seed of the stages: one domain per rule, a milestone with two tickets, and the rules.
SETUP="${OUT}/setup.json"
php "${REPOSITORY_ROOT}/tools/build_front_stages_seed.php" > "${SETUP}"
PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${SETUP}")"
REJECTED="$(printf '%s' "${PUSH}" | grep -c '"rejected"' || true)"
check "the seed was accepted" "0" "${REJECTED}"

BASE="http://${HOST}:${PORT}/${REPOSITORY}.mewmew"
BOSS=(-H "Authorization: Bearer front-session-boss")
STAGE_ONE=(-H "Authorization: Bearer front-session-stage-one")
STAGE_TWO=(-H "Authorization: Bearer front-session-stage-two")
STAGE_THREE=(-H "Authorization: Bearer front-session-stage-three")

note "== 1. the stage of the account is an attribute of the account =="
# The list of the users carries the stage of every account (TOWER-11-DISCLOSURE-STAGES design
# 3.5). The account of the stage 1 carries no stage: an account without a stage is the stage 1.
curl -s -o "${OUT}/users.json" "${BOSS[@]}" "${BASE}/api/v1/users"
# The list is sorted by the user name: boss, stage-one, stage-three, stage-two, viewer.
check "the account of the stage 1 carries no stage" "" \
    "$(json "${OUT}/users.json" 'users.1.stage')"
check "the account of the stage 3 carries the stage 3" "3" \
    "$(json "${OUT}/users.json" 'users.2.stage')"
check "the account of the stage 2 carries the stage 2" "2" \
    "$(json "${OUT}/users.json" 'users.3.stage')"

# The detail of an account carries the stage too.
curl -s -o "${OUT}/user-two.json" "${BOSS[@]}" "${BASE}/api/v1/users/stage-two"
check "the detail of the account of the stage 2 carries the stage" "2" \
    "$(json "${OUT}/user-two.json" 'stage')"
note ""

note "== 2. the administrator swaps the stage =="
# A registration takes the stage. The account is registered without a stage first.
curl -s -o "${OUT}/register.json" -X POST \
    -H "Authorization: Bearer front-session-boss" \
    -H "Content-Type: application/json" \
    --data-binary '{"user_name":"swapped","password":"tower-swapped","role":"viewer"}' \
    "${BASE}/api/v1/users"
check "the registration of the account without a stage is accepted" "ok" \
    "$(json "${OUT}/register.json" 'status')"
check "the account without a stage carries no stage" "" \
    "$(json "${OUT}/register.json" 'stage')"

# A change of the stage by the administrator is accepted.
curl -s -o "${OUT}/patch.json" -X PATCH \
    -H "Authorization: Bearer front-session-boss" \
    -H "Content-Type: application/json" \
    --data-binary '{"stage":"2"}' \
    "${BASE}/api/v1/users/swapped"
check "the change of the stage is accepted" "ok" "$(json "${OUT}/patch.json" 'status')"
check "the changed account carries the stage 2" "2" "$(json "${OUT}/patch.json" 'stage')"

# A stage of null puts the account back to the stage 1.
curl -s -o "${OUT}/patch-null.json" -X PATCH \
    -H "Authorization: Bearer front-session-boss" \
    -H "Content-Type: application/json" \
    --data-binary '{"stage":null}' \
    "${BASE}/api/v1/users/swapped"
check "the change to the stage 1 is accepted" "ok" "$(json "${OUT}/patch-null.json" 'status')"
check "the account is back to the stage 1" "" "$(json "${OUT}/patch-null.json" 'stage')"

# A stage the tower does not know answers 400 `invalid_stage`.
curl -s -o "${OUT}/patch-invalid.json" -X PATCH \
    -H "Authorization: Bearer front-session-boss" \
    -H "Content-Type: application/json" \
    --data-binary '{"stage":"4"}' \
    "${BASE}/api/v1/users/swapped"
check "the change to an unknown stage answers a 400" "400" \
    "$(status "${BASE}/api/v1/users/swapped" >/dev/null; curl -s -o /dev/null -w '%{http_code}' \
        -X PATCH -H "Authorization: Bearer front-session-boss" \
        -H "Content-Type: application/json" --data-binary '{"stage":"4"}' \
        "${BASE}/api/v1/users/swapped")"
check "the reason of the unknown stage" "invalid_stage" \
    "$(json "${OUT}/patch-invalid.json" 'code')"

# A registration that names an unknown stage answers 400 `invalid_stage` too.
curl -s -o "${OUT}/register-invalid.json" -X POST \
    -H "Authorization: Bearer front-session-boss" \
    -H "Content-Type: application/json" \
    --data-binary '{"user_name":"badstage","password":"tower-badstage","role":"viewer","stage":"x"}' \
    "${BASE}/api/v1/users"
check "the reason of the unknown stage of a registration" "invalid_stage" \
    "$(json "${OUT}/register-invalid.json" 'code')"

# A user may not swap its own stage: the stage is the business of the administrator
# (TOWER-11-DISCLOSURE-STAGES design 3.5).
curl -s -o "${OUT}/self-stage.json" -X PATCH \
    -H "Authorization: Bearer front-session-stage-two" \
    -H "Content-Type: application/json" \
    --data-binary '{"stage":"3"}' \
    "${BASE}/api/v1/users/stage-two"
check "the refusal of the self change of the stage" "permission_denied" \
    "$(json "${OUT}/self-stage.json" 'code')"
note ""

note "== 3. the stage is the cap of the viewer =="
# The domain of the seed is at `full_open`, so the rule lets everything through and the cap of
# the stage is the only thing that cuts the view.
curl -s -o "${OUT}/anon.json" "${BASE}?format=json"
curl -s -o "${OUT}/one.json" "${STAGE_ONE[@]}" "${BASE}?format=json"
curl -s -o "${OUT}/two.json" "${STAGE_TWO[@]}" "${BASE}?format=json"
curl -s -o "${OUT}/three.json" "${STAGE_THREE[@]}" "${BASE}?format=json"

check "the anonymous viewer is at the vitals" "full_closed" "$(json "${OUT}/anon.json" 'target.level')"
check "the stage 1 is at the vitals" "full_closed" "$(json "${OUT}/one.json" 'target.level')"
check "the stage 2 is at the rates" "progress_open" "$(json "${OUT}/two.json" 'target.level')"
check "the stage 3 is at the whole node" "full_open" "$(json "${OUT}/three.json" 'target.level')"

# The vitals carry the total and the clear rate, and no list and no breakdown
# (TOWER-11-DISCLOSURE-STAGES design 4.2).
check "the anonymous view holds no domain" "0" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/anon.json'))['domains']))")"
check "the anonymous view holds no milestone" "0" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/anon.json'))['milestones']))")"
check "the anonymous view holds no item" "0" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/anon.json'))['items']))")"
check "the anonymous view holds the total" "2" "$(json "${OUT}/anon.json" 'totals.total')"
check "the anonymous view holds the clear rate" "True" \
    "$([ -n "$(json "${OUT}/anon.json" 'totals.clear_rate')" ] && echo True || echo False)"
check "the anonymous view holds no counts by status" "" \
    "$(json "${OUT}/anon.json" 'totals.by_status')"
check "the anonymous view holds no counts by milestone" "" \
    "$(json "${OUT}/anon.json" 'totals.by_milestone')"
check "the anonymous view holds no counts by domain" "" \
    "$(json "${OUT}/anon.json" 'totals.by_domain')"

# The stage 2 sees the rates and the rate of every milestone, and no list
# (TOWER-11-DISCLOSURE-STAGES design 4.3).
check "the stage 2 holds no item" "0" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/two.json'))['items']))")"
check "the stage 2 holds the rate of the milestone" "True" \
    "$([ -n "$(json "${OUT}/two.json" 'totals.by_milestone.sm1.clear_rate')" ] && echo True || echo False)"
check "the stage 2 holds no counts by status" "" "$(json "${OUT}/two.json" 'totals.by_status')"
check "the stage 2 holds no counts by domain" "" "$(json "${OUT}/two.json" 'totals.by_domain')"
check "the stage 2 holds the rate of the milestone" "0.5" \
    "$(json "${OUT}/two.json" 'totals.by_milestone.sm1.clear_rate')"

# The stage 3 sees the lists.
check "the stage 3 holds the items" "2" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/three.json'))['items']))")"
check "the stage 3 holds the counts by status" "True" \
    "$([ -n "$(json "${OUT}/three.json" 'totals.by_status')" ] && echo True || echo False)"
note ""

note "== 4. the stage never lifts a closed rule =="
# The rule of the domain `closed` says `full_closed`: the stage 3 does not lift it
# (TOWER-11-DISCLOSURE-STAGES design 3.3).
curl -s -o "${OUT}/closed-three.json" "${STAGE_THREE[@]}" "${BASE}/closed?format=json"
check "the stage 3 does not lift the closed rule" "full_closed" \
    "$(json "${OUT}/closed-three.json" 'target.level')"
check "the stage 3 holds no item of the closed rule" "0" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/closed-three.json'))['items']))")"

# The rule of the domain `hidden` says `private`: no stage opens it
# (TOWER-11-DISCLOSURE-STAGES design 4.4). The address of a milestone answers a 404, so that the
# front does not tell that the node exists.
check "the stage 3 does not open the private rule" "404" \
    "$(status "/${REPOSITORY}.mewmew/hidden@hm1?format=json" front-session-stage-three)"
check "the stage 2 does not open the private rule" "404" \
    "$(status "/${REPOSITORY}.mewmew/hidden@hm1?format=json" front-session-stage-two)"
check "the stage 1 does not open the private rule" "404" \
    "$(status "/${REPOSITORY}.mewmew/hidden@hm1?format=json" front-session-stage-one)"
# The boss is outside the stages, so the private node answers it the full view: the 404 of the
# stages is the cut of the stage and not the cut of the visibility.
check "the boss sees the private node of the full view" "200" \
    "$(status "/${REPOSITORY}.mewmew/hidden@hm1?format=json" front-session-boss)"
note ""

note "== 5. the stage is in the key of the cache =="
# The stage of the account is part of the key of the cache (TOWER-11-DISCLOSURE-STAGES design
# 6.4): the projection of the stage 3 may never be handed to the stage 2.
check "the answer of the stage 2 is not the answer of the stage 3" "different" \
    "$(cmp -s "${OUT}/two.json" "${OUT}/three.json" && echo same || echo different)"
check "the answer of the stage 1 is not the answer of the stage 2" "different" \
    "$(cmp -s "${OUT}/one.json" "${OUT}/two.json" && echo same || echo different)"

# The second answer of every stage is the answer of that stage, and not the answer of another.
curl -s -o "${OUT}/two-second.json" "${STAGE_TWO[@]}" "${BASE}?format=json"
check "the second answer of the stage 2 is the first one" "same" \
    "$(cmp -s "${OUT}/two.json" "${OUT}/two-second.json" && echo same || echo different)"
curl -s -o "${OUT}/three-second.json" "${STAGE_THREE[@]}" "${BASE}?format=json"
check "the second answer of the stage 3 is the first one" "same" \
    "$(cmp -s "${OUT}/three.json" "${OUT}/three-second.json" && echo same || echo different)"
note ""

note "== 6. the HTML shows the rates =="
# The vitals carry the clear rate (TOWER-11-DISCLOSURE-STAGES design 6.5).
curl -s -o "${OUT}/anon.html" "${BASE}"
contains "the vitals hold the rate" 'class="bar"' "${OUT}/anon.html"
contains "the vitals hold the percent" 'bar-label' "${OUT}/anon.html"

# The stage 2 has a section of the rates of every milestone, and it has no card of a milestone
# (the card carries the name of the milestone, and the stage 2 names no node).
curl -s -o "${OUT}/two.html" "${STAGE_TWO[@]}" "${BASE}/rates"
contains "the stage 2 holds the section of the rates of the milestones" \
    'data-index="milestone-rates"' "${OUT}/two.html"
absent "the stage 2 holds no card of a milestone" 'data-index="milestones"' "${OUT}/two.html"

# The stage 3 has the cards of the milestones.
curl -s -o "${OUT}/three.html" "${STAGE_THREE[@]}" "${BASE}"
contains "the stage 3 holds the cards of the milestones" 'data-index="milestones"' "${OUT}/three.html"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all ${CHECKS} checks passed"
    exit 0
fi
note "${FAILURES} of ${CHECKS} check(s) failed"
exit 1
