#!/usr/bin/env bash
#
# The smoke test of the administration page of the C# tower (TOWER-M2-6C, the C# mirror of
# TOWER-M2-3B).
#
# The test mirrors the PHP smoke (tools/test_front_admin_page.sh) item for item:
#
#   1. boots the C# tower with the conformance seed on a local port, in a throwaway database,
#   2. checks with curl:
#        - the page of the administration without a cookie is a 401,
#        - a delegate-owner user is made by the API and signs in on the front, and the page of
#          the administration with its session is a 403,
#        - the page of the administration with the cookie of the boss is a 200, and the list
#          carries the boss,
#        - the registration form offers the roles without the boss, with delegate-owner in charge,
#        - the form is submitted by the boss and the answer is a redirect to the page, and the new
#          user is in the list of the API afterwards,
#        - a duplicate submission redisplays the form with an error, and the page of the
#          administration still answers 200 afterwards,
#        - the page of the administration in an unknown repository is a 404.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_admin_cs.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-admin-test-cs"
PORT="${TOWER_FRONT_ADMIN_CS_PORT:-8237}"
HOST="127.0.0.1"
REPOSITORY="front"
BOSS_USER="boss"
BOSS_PASSWORD="tower-boss"
BOSS_ACTOR_TOKEN="token-boss"
DELEGATE_USER="delegate-owner-1"
DELEGATE_PASSWORD="delegate-owner-1-password"
NEW_USER="admin-form-user"
NEW_PASSWORD="admin-form-password"
NEW_DISPLAY="Admin Form User"

rm -rf "${OUT}"
mkdir -p "${OUT}"

DB="${OUT}/tower.sqlite"
SERVER_PID=""

HOST_DLL="${REPOSITORY_ROOT}/src/Tower/Host/bin/Release/net10.0/MeOwVERsE.Tower.Host.dll"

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
    if grep -q -- "${needle}" "${file}"; then
        printf 'PASS  %-58s found\n' "${name}"
    else
        printf 'FAIL  %-58s %s was not found\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    fi
}

not_contains() {
    # not_contains <name> <needle> <file>
    local name="$1"
    local needle="$2"
    local file="$3"
    if grep -q -- "${needle}" "${file}"; then
        printf 'FAIL  %-58s %s was found but must not be\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    else
        printf 'PASS  %-58s absent\n' "${name}"
    fi
}

status() {
    # status <headers file> — the status line of an answer.
    awk 'NR==1 {print $2}' "$1"
}

location() {
    # location <headers file> — the address the browser is sent to.
    awk 'tolower($1) == "location:" {print $2}' "$1" | tr -d '\r'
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

note "== building the C# tower =="
if [ ! -f "${HOST_DLL}" ]; then
    zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
        NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
        dotnet build src/Tower/Host/MeOwVERsE.Tower.Host.csproj -c Release" > "${OUT}/build.log" 2>&1 || {
        note "the tower did not build:"
        cat "${OUT}/build.log"
        exit 2
    }
fi

note "== booting the tower =="
note "port ${PORT}, database ${DB}"

TOWER_DATABASE_PATH="${DB}" TOWER_SEED=1 \
    zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
        DOTNET_CLI_UI_LANGUAGE=en-US exec dotnet '${HOST_DLL}' --port ${PORT}" \
    > "${OUT}/server.log" 2>&1 &
SERVER_PID=$!

# The tower is up when it answers.
attempt=0
until curl -s -o /dev/null "http://${HOST}:${PORT}/${REPOSITORY}.mewmew"; do
    attempt=$((attempt + 1))
    if [ "${attempt}" -ge 100 ]; then
        note "the tower did not come up:"
        cat "${OUT}/server.log"
        exit 2
    fi
    sleep 0.2
done
note "the tower is up"
note ""

BASE="http://${HOST}:${PORT}"

note "== 1. the page of the administration without a credential =="
curl -s -D "${OUT}/admin-anon.headers" -o "${OUT}/admin-anon.html" \
    "${BASE}/${REPOSITORY}.mewmew/admin"
check "status of the admin page without a cookie" "401" "$(status "${OUT}/admin-anon.headers")"
note ""

note "== 2. a delegate-owner user is made by the API =="
curl -s -D "${OUT}/register-delegate.headers" -o "${OUT}/register-delegate.json" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/api/v1/users" \
    -H "Authorization: Bearer ${BOSS_ACTOR_TOKEN}" \
    -H "Content-Type: application/json" \
    --data "{\"user_name\":\"${DELEGATE_USER}\",\"password\":\"${DELEGATE_PASSWORD}\",\"role\":\"delegate-owner\"}"
check "status of the registration of the delegate-owner" "200" \
    "$(status "${OUT}/register-delegate.headers")"

# The delegate-owner signs in on the front, and holds a session of its own.
curl -s -D "${OUT}/delegate-signin.headers" -o "${OUT}/delegate-signin.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${DELEGATE_USER}&password=${DELEGATE_PASSWORD}"
check "status of the sign in of the delegate-owner" "302" \
    "$(status "${OUT}/delegate-signin.headers")"

DELEGATE_TOKEN="$(session_token "${OUT}/delegate-signin.headers")"
check "the token of the delegate session was read" "yes" \
    "$([ -n "${DELEGATE_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 3. the page of the administration by a delegate-owner =="
curl -s -D "${OUT}/admin-by-delegate.headers" -o "${OUT}/admin-by-delegate.html" \
    -H "Cookie: mewmew_front_session=${DELEGATE_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/admin"
check "status of the admin page by a delegate-owner" "403" \
    "$(status "${OUT}/admin-by-delegate.headers")"
note ""

note "== 4. the sign in of the boss =="
curl -s -D "${OUT}/signin.headers" -o "${OUT}/signin.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${BOSS_USER}&password=${BOSS_PASSWORD}"
check "status of the sign in" "302" "$(status "${OUT}/signin.headers")"

TOKEN="$(session_token "${OUT}/signin.headers")"
check "the token of the session was read" "yes" "$([ -n "${TOKEN}" ] && echo yes || echo no)"
note ""

note "== 5. the page of the administration with the cookie of the boss =="
curl -s -D "${OUT}/admin.headers" -o "${OUT}/admin.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/admin"
check "status of the admin page with the cookie" "200" "$(status "${OUT}/admin.headers")"
contains "the list carries the boss" ">${BOSS_USER}<" "${OUT}/admin.html"
contains "the form offers the delegate-owner role" 'value="delegate-owner"' "${OUT}/admin.html"
contains "the delegate-owner role is in charge" 'value="delegate-owner" selected' "${OUT}/admin.html"
not_contains "the form does not offer the boss role" 'value="boss"' "${OUT}/admin.html"
not_contains "the page carries no password" "${DELEGATE_PASSWORD}" "${OUT}/admin.html"
not_contains "the page carries no hash of a password" "password_hash" "${OUT}/admin.html"
note ""

note "== 6. the registration form is submitted by the boss =="
curl -s -D "${OUT}/form-post.headers" -o "${OUT}/form-post.html" -X POST \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${NEW_USER}&password=${NEW_PASSWORD}&display_name=${NEW_DISPLAY}&role=delegate-owner" \
    "${BASE}/${REPOSITORY}.mewmew/admin/users"
check "status of the form submission" "302" "$(status "${OUT}/form-post.headers")"
check "the redirect goes to the admin page" "/${REPOSITORY}.mewmew/admin" \
    "$(location "${OUT}/form-post.headers")"

# The new user is in the list of the API, with the boss actor token.
curl -s -D "${OUT}/users-list.headers" -o "${OUT}/users-list.json" \
    -H "Authorization: Bearer ${BOSS_ACTOR_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/api/v1/users"
check "status of the list of the API" "200" "$(status "${OUT}/users-list.headers")"
contains "the API list carries the new user" "${NEW_USER}" "${OUT}/users-list.json"
note ""

note "== 7. a duplicate submission redisplays the form =="
curl -s -D "${OUT}/form-dup.headers" -o "${OUT}/form-dup.html" -X POST \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${NEW_USER}&password=${NEW_PASSWORD}&display_name=${NEW_DISPLAY}&role=delegate-owner" \
    "${BASE}/${REPOSITORY}.mewmew/admin/users"
check "status of the duplicate submission" "200" "$(status "${OUT}/form-dup.headers")"
contains "the redisplayed form carries the error element" 'class="form-error"' "${OUT}/form-dup.html"

# The tower still answers the page afterwards.
curl -s -D "${OUT}/admin-after.headers" -o "${OUT}/admin-after.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/admin"
check "status of the admin page after the duplicate" "200" \
    "$(status "${OUT}/admin-after.headers")"
note ""

note "== 8. the admin page in an unknown repository =="
curl -s -D "${OUT}/admin-unknown.headers" -o "${OUT}/admin-unknown.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/unknownrepo.mewmew/admin"
check "status of the admin page in an unknown repository" "404" \
    "$(status "${OUT}/admin-unknown.headers")"
note ""

note "== 9. the registration without a credential =="
curl -s -D "${OUT}/form-anon.headers" -o "${OUT}/form-anon.html" -X POST \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=anon-form-user&password=${NEW_PASSWORD}&role=delegate-owner" \
    "${BASE}/${REPOSITORY}.mewmew/admin/users"
check "status of the registration without a cookie" "401" \
    "$(status "${OUT}/form-anon.headers")"
note ""

note "== 10. the registration by a delegate-owner =="
curl -s -D "${OUT}/form-delegate.headers" -o "${OUT}/form-delegate.html" -X POST \
    -H "Cookie: mewmew_front_session=${DELEGATE_TOKEN}" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=delegate-form-user&password=${NEW_PASSWORD}&role=delegate-owner" \
    "${BASE}/${REPOSITORY}.mewmew/admin/users"
check "status of the registration by a delegate-owner" "403" \
    "$(status "${OUT}/form-delegate.headers")"
note ""

note "== 11. the registration with a GET =="
curl -s -D "${OUT}/form-get.headers" -o "${OUT}/form-get.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/admin/users"
check "status of the registration with a GET" "405" "$(status "${OUT}/form-get.headers")"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
