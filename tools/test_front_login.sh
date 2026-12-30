#!/usr/bin/env bash
#
# The smoke test of the sign in of the front (MCT-0027, TOWER-4-DESIGN, deliverable B, item 5).
#
# The test:
#
#   1. boots the PHP tower with the conformance seed on a local port, in a throwaway database,
#   2. pushes the setup of the front fixture of the conformance suite into it, so that the front
#      holds a domain tree, milestones and tickets,
#   3. checks with curl:
#        - the page of the sign in is rendered (200) and holds a form,
#        - a wrong password is refused with 401 and no cookie is set,
#        - the correct credentials of the seeded boss give a redirect and a Set-Cookie,
#        - a request that carries only that cookie gets the full view,
#        - the sign in at the root of the tower redirects,
#        - the sign out clears the cookie.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_login.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/login-test"
PORT="${TOWER_FRONT_LOGIN_PORT:-8199}"
HOST="127.0.0.1"
REPOSITORY="front"
BOSS_USER="boss"
BOSS_PASSWORD="tower-boss"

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
        printf 'PASS  %-46s %s\n' "${name}" "${observed}"
    else
        printf 'FAIL  %-46s expected %s, observed %s\n' "${name}" "${expected}" "${observed}"
        FAILURES=$((FAILURES + 1))
    fi
}

contains() {
    # contains <name> <needle> <file>
    local name="$1"
    local needle="$2"
    local file="$3"
    if grep -q -- "${needle}" "${file}"; then
        printf 'PASS  %-46s found\n' "${name}"
    else
        printf 'FAIL  %-46s %s was not found\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    fi
}

absent() {
    # absent <name> <needle> <file>
    local name="$1"
    local needle="$2"
    local file="$3"
    if grep -q -- "${needle}" "${file}"; then
        printf 'FAIL  %-46s %s was found\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    else
        printf 'PASS  %-46s absent\n' "${name}"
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

# The setup of the fixture, so that the front holds something to show.
SETUP="${OUT}/setup.json"
python3 - "${REPOSITORY_ROOT}/tests/conformance/v1/front.golden.json" > "${SETUP}" <<'PYTHON'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    fixture = json.load(handle)
json.dump(fixture["setup"]["body"], sys.stdout, ensure_ascii=False)
PYTHON

curl -s -o "${OUT}/push.json" -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${SETUP}"
note "the setup of the fixture was pushed"
note ""

BASE="http://${HOST}:${PORT}"

note "== 1. the page of the sign in =="
curl -s -D "${OUT}/login.headers" -o "${OUT}/login.html" "${BASE}/${REPOSITORY}.mewmew/login"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/login.headers")"
check "status of the login page" "200" "${STATUS}"
contains "the login page holds a form" "<form" "${OUT}/login.html"
contains "the login page holds the user name field" 'name="user_name"' "${OUT}/login.html"
contains "the login page holds the password field" 'name="password"' "${OUT}/login.html"
note ""

note "== 2. a wrong password =="
curl -s -D "${OUT}/wrong.headers" -o "${OUT}/wrong.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${BOSS_USER}&password=not-the-password"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/wrong.headers")"
check "status of the wrong password" "401" "${STATUS}"
absent "the wrong password sets no cookie" "Set-Cookie" "${OUT}/wrong.headers"
contains "the wrong password says the generic error" "ユーザー名またはパスワードが違います" "${OUT}/wrong.html"
note ""

note "== 3. the correct credentials =="
curl -s -D "${OUT}/signin.headers" -o "${OUT}/signin.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${BOSS_USER}&password=${BOSS_PASSWORD}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/signin.headers")"
check "status of the sign in" "302" "${STATUS}"
contains "the sign in redirects to the top of the repository" "Location: /${REPOSITORY}.mewmew" "${OUT}/signin.headers"
contains "the sign in sets the session cookie" "Set-Cookie: mewmew_front_session=" "${OUT}/signin.headers"
contains "the session cookie is HttpOnly" "HttpOnly" "${OUT}/signin.headers"
contains "the session cookie is SameSite=Lax" "SameSite=Lax" "${OUT}/signin.headers"
contains "the session cookie is bound to the whole site" "Path=/" "${OUT}/signin.headers"

TOKEN="$(awk '/^Set-Cookie:/ {
    sub(/^Set-Cookie: mewmew_front_session=/, "");
    sub(/;.*/, "");
    gsub(/\r/, "");
    print;
    exit;
}' "${OUT}/signin.headers")"
check "the token of the session was read" "yes" "$([ -n "${TOKEN}" ] && echo yes || echo no)"
note ""

note "== 4. the cookie alone =="
curl -s -D "${OUT}/cookie.headers" -o "${OUT}/cookie.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/cookie.headers")"
check "status of the request with the cookie" "200" "${STATUS}"
VIEW="$(awk 'tolower($1) == "x-tower-front-view:" {gsub(/\r/, ""); print $2}' "${OUT}/cookie.headers")"
check "the view with the cookie" "full" "${VIEW}"
# The top of the repository is a map of the work and does not dump the tickets (MCT-0028), so
# the private ticket is looked for on the page of the milestone that holds it.
curl -s -D "${OUT}/cookie-milestone.headers" -o "${OUT}/cookie-milestone.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/emulator@m19"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/cookie-milestone.headers")"
check "status of the milestone page with the cookie" "200" "${STATUS}"
contains "the full view holds the private ticket" "FRONT-0005" "${OUT}/cookie-milestone.html"
note ""

note "== 5. the sign in at the root of the tower =="
curl -s -D "${OUT}/root.headers" -o "${OUT}/root.html" "${BASE}/login"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/root.headers")"
if [ "${STATUS}" = "302" ]; then
    printf 'PASS  %-46s 302\n' "status of the root sign in (one repository)"
    contains "the root sign in redirects to a login page" "Location: /" "${OUT}/root.headers"
elif [ "${STATUS}" = "200" ]; then
    printf 'PASS  %-46s 200\n' "status of the root sign in (several repositories)"
    contains "the root sign in lists the repositories" "picker-link" "${OUT}/root.html"
else
    printf 'FAIL  %-46s expected 302 or 200, observed %s\n' "status of the root sign in" "${STATUS}"
    FAILURES=$((FAILURES + 1))
fi
note ""

note "== 6. the sign out =="
curl -s -D "${OUT}/logout.headers" -o "${OUT}/logout.html" "${BASE}/${REPOSITORY}.mewmew/logout"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/logout.headers")"
check "status of the sign out" "302" "${STATUS}"
contains "the sign out redirects to the top of the repository" "Location: /${REPOSITORY}.mewmew" "${OUT}/logout.headers"
contains "the sign out expires the session cookie" "Set-Cookie: mewmew_front_session=;" "${OUT}/logout.headers"
contains "the sign out expires the session cookie at once" "Max-Age=0" "${OUT}/logout.headers"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
