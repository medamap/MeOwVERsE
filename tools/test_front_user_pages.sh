#!/usr/bin/env bash
#
# The smoke test of the user pages of the front (MCT-0054, TOWER-M2-3A).
#
# The test:
#
#   1. boots the PHP tower with the conformance seed on a local port, in a throwaway database,
#   2. checks with curl:
#        - the page of the own account without a cookie is a 401,
#        - the page of the own account with the cookie of the seeded boss is a 200, and the page
#          carries the display name and the role of the boss,
#        - a delegate-owner user is made by the API and signs in on the front,
#        - the page of another account by a delegate-owner is a 403, before the lookup,
#        - the page of the created account by the boss is a 200,
#        - the page of an account that does not exist is a 404,
#        - the page of the own account in an unknown repository is a 404.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_user_pages.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-user-pages-test"
PORT="${TOWER_FRONT_USER_PAGES_PORT:-8207}"
HOST="127.0.0.1"
REPOSITORY="front"
BOSS_USER="boss"
BOSS_PASSWORD="tower-boss"
DELEGATE_USER="delegate-owner-1"
DELEGATE_PASSWORD="delegate-owner-1-password"
DELEGATE_DISPLAY="Delegate Owner One"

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

session_token() {
    # session_token <headers file> — the session cookie of a sign in.
    awk '/^Set-Cookie:/ {
        sub(/^Set-Cookie: mewmew_front_session=/, "");
        sub(/;.*/, "");
        gsub(/\r/, "");
        print;
        exit;
    }' "$1"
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

BASE="http://${HOST}:${PORT}"

note "== 1. the page of the own account without a credential =="
curl -s -D "${OUT}/me-anon.headers" -o "${OUT}/me-anon.html" \
    "${BASE}/${REPOSITORY}.mewmew/me"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/me-anon.headers")"
check "status of the own page without a cookie" "401" "${STATUS}"
note ""

note "== 2. the sign in of the boss =="
curl -s -D "${OUT}/signin.headers" -o "${OUT}/signin.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${BOSS_USER}&password=${BOSS_PASSWORD}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/signin.headers")"
check "status of the sign in" "302" "${STATUS}"

TOKEN="$(session_token "${OUT}/signin.headers")"
check "the token of the session was read" "yes" "$([ -n "${TOKEN}" ] && echo yes || echo no)"
note ""

note "== 3. the page of the own account with the cookie of the boss =="
curl -s -D "${OUT}/me.headers" -o "${OUT}/me.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/me"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/me.headers")"
check "status of the own page with the cookie" "200" "${STATUS}"
contains "the page carries the display name of the boss" "Boss" "${OUT}/me.html"
contains "the page carries the role of the boss" ">boss<" "${OUT}/me.html"
contains "the page carries the user name of the boss" ">${BOSS_USER}<" "${OUT}/me.html"
note ""

note "== 4. a delegate-owner user is made by the API =="
curl -s -D "${OUT}/register.headers" -o "${OUT}/register.json" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/api/v1/users" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data "{\"user_name\":\"${DELEGATE_USER}\",\"password\":\"${DELEGATE_PASSWORD}\",\"display_name\":\"${DELEGATE_DISPLAY}\",\"role\":\"delegate-owner\"}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/register.headers")"
check "status of the registration" "200" "${STATUS}"

# The delegate-owner signs in on the front, and holds a session of its own.
curl -s -D "${OUT}/delegate-signin.headers" -o "${OUT}/delegate-signin.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${DELEGATE_USER}&password=${DELEGATE_PASSWORD}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/delegate-signin.headers")"
check "status of the sign in of the delegate-owner" "302" "${STATUS}"

DELEGATE_TOKEN="$(session_token "${OUT}/delegate-signin.headers")"
check "the token of the delegate session was read" "yes" \
    "$([ -n "${DELEGATE_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 5. the page of another account by a delegate-owner =="
curl -s -D "${OUT}/users-by-delegate.headers" -o "${OUT}/users-by-delegate.html" \
    -H "Cookie: mewmew_front_session=${DELEGATE_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/users/boss"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/users-by-delegate.headers")"
check "status of the page of another account by a delegate-owner" "403" "${STATUS}"
note ""

note "== 6. the page of the created account by the boss =="
curl -s -D "${OUT}/users-by-boss.headers" -o "${OUT}/users-by-boss.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/users/${DELEGATE_USER}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/users-by-boss.headers")"
check "status of the page of the created account by the boss" "200" "${STATUS}"
contains "the page carries the display name of the created account" "${DELEGATE_DISPLAY}" \
    "${OUT}/users-by-boss.html"
contains "the page carries the role of the created account" ">delegate-owner<" \
    "${OUT}/users-by-boss.html"
note ""

note "== 7. the page of an account that does not exist =="
curl -s -D "${OUT}/users-missing.headers" -o "${OUT}/users-missing.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/users/nonexistent"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/users-missing.headers")"
check "status of the page of an account that does not exist" "404" "${STATUS}"
note ""

note "== 8. the own page in an unknown repository =="
curl -s -D "${OUT}/me-unknown.headers" -o "${OUT}/me-unknown.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/unknownrepo.mewmew/me"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/me-unknown.headers")"
check "status of the own page in an unknown repository" "404" "${STATUS}"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1