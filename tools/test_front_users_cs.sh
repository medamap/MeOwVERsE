#!/usr/bin/env bash
#
# The smoke test of the user pages of the C# tower (TOWER-M2-6C, the C# mirror of TOWER-M2-3A).
#
# The test mirrors the PHP smoke (tools/test_front_user_pages.sh) item for item:
#
#   1. boots the C# tower with the conformance seed on a local port, in a throwaway database,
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
#     bash tools/test_front_users_cs.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-users-test-cs"
PORT="${TOWER_FRONT_USERS_CS_PORT:-8227}"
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

absent() {
    # absent <name> <needle> <file>
    local name="$1"
    local needle="$2"
    local file="$3"
    if grep -q -- "${needle}" "${file}"; then
        printf 'FAIL  %-58s %s was found\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    else
        printf 'PASS  %-58s absent\n' "${name}"
    fi
}

status() {
    # status <headers file> — the status line of an answer.
    awk 'NR==1 {print $2}' "$1"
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

note "== 1. the page of the own account without a credential =="
curl -s -D "${OUT}/me-anon.headers" -o "${OUT}/me-anon.html" \
    "${BASE}/${REPOSITORY}.mewmew/me"
check "status of the own page without a cookie" "401" "$(status "${OUT}/me-anon.headers")"
note ""

note "== 2. the sign in of the boss =="
curl -s -D "${OUT}/signin.headers" -o "${OUT}/signin.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${BOSS_USER}&password=${BOSS_PASSWORD}"
check "status of the sign in" "302" "$(status "${OUT}/signin.headers")"

TOKEN="$(session_token "${OUT}/signin.headers")"
check "the token of the session was read" "yes" "$([ -n "${TOKEN}" ] && echo yes || echo no)"
note ""

note "== 3. the page of the own account with the cookie of the boss =="
curl -s -D "${OUT}/me.headers" -o "${OUT}/me.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/me"
check "status of the own page with the cookie" "200" "$(status "${OUT}/me.headers")"
contains "the page carries the display name of the boss" "Boss" "${OUT}/me.html"
contains "the page carries the role of the boss" ">boss<" "${OUT}/me.html"
contains "the page carries the user name of the boss" ">${BOSS_USER}<" "${OUT}/me.html"
absent "the page carries no hash of a password" "password_hash" "${OUT}/me.html"
note ""

note "== 4. a delegate-owner user is made by the API =="
curl -s -D "${OUT}/register.headers" -o "${OUT}/register.json" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/api/v1/users" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data "{\"user_name\":\"${DELEGATE_USER}\",\"password\":\"${DELEGATE_PASSWORD}\",\"display_name\":\"${DELEGATE_DISPLAY}\",\"role\":\"delegate-owner\"}"
check "status of the registration" "200" "$(status "${OUT}/register.headers")"

# The delegate-owner signs in on the front, and holds a session of its own.
curl -s -D "${OUT}/delegate-signin.headers" -o "${OUT}/delegate-signin.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${DELEGATE_USER}&password=${DELEGATE_PASSWORD}"
check "status of the sign in of the delegate-owner" "302" "$(status "${OUT}/delegate-signin.headers")"

DELEGATE_TOKEN="$(session_token "${OUT}/delegate-signin.headers")"
check "the token of the delegate session was read" "yes" \
    "$([ -n "${DELEGATE_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 5. the page of another account by a delegate-owner =="
curl -s -D "${OUT}/users-by-delegate.headers" -o "${OUT}/users-by-delegate.html" \
    -H "Cookie: mewmew_front_session=${DELEGATE_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/users/boss"
check "status of the page of another account by a delegate-owner" "403" \
    "$(status "${OUT}/users-by-delegate.headers")"
note ""

note "== 6. the page of the created account by the boss =="
curl -s -D "${OUT}/users-by-boss.headers" -o "${OUT}/users-by-boss.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/users/${DELEGATE_USER}"
check "status of the page of the created account by the boss" "200" \
    "$(status "${OUT}/users-by-boss.headers")"
contains "the page carries the display name of the created account" "${DELEGATE_DISPLAY}" \
    "${OUT}/users-by-boss.html"
contains "the page carries the role of the created account" ">delegate-owner<" \
    "${OUT}/users-by-boss.html"
note ""

note "== 7. the page of an account that does not exist =="
curl -s -D "${OUT}/users-missing.headers" -o "${OUT}/users-missing.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/users/nonexistent"
check "status of the page of an account that does not exist" "404" \
    "$(status "${OUT}/users-missing.headers")"
note ""

note "== 8. the own page in an unknown repository =="
curl -s -D "${OUT}/me-unknown.headers" -o "${OUT}/me-unknown.html" \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/unknownrepo.mewmew/me"
check "status of the own page in an unknown repository" "404" \
    "$(status "${OUT}/me-unknown.headers")"
note ""

note "== 9. the page of another account without a credential =="
curl -s -D "${OUT}/users-anon.headers" -o "${OUT}/users-anon.html" \
    "${BASE}/${REPOSITORY}.mewmew/users/boss"
check "status of the page of another account without a cookie" "401" \
    "$(status "${OUT}/users-anon.headers")"
note ""

note "== 10. the method of the page of another account =="
# The page of an account is a GET page, and the controller does not refuse another method on
# it: the page of the account is answered as it is. The 405 of the front belongs to the paths
# that are not reserved.
curl -s -D "${OUT}/users-post.headers" -o "${OUT}/users-post.html" -X POST \
    -H "Cookie: mewmew_front_session=${TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/users/boss"
check "status of a POST on the page of another account" "200" \
    "$(status "${OUT}/users-post.headers")"
note ""

note "== 11. the logo of the tower =="
curl -s -D "${OUT}/logo.headers" -o "${OUT}/logo.png" \
    "${BASE}/${REPOSITORY}.mewmew/assets/logo"
check "status of the logo" "200" "$(status "${OUT}/logo.headers")"
check "the media type of the logo" "image/png" \
    "$(awk 'tolower($1) == "content-type:" {print $2}' "${OUT}/logo.headers" | tr -d '\r')"
check "the cache of the logo" "public" \
    "$(awk 'tolower($1) == "cache-control:" {print $2}' "${OUT}/logo.headers" | tr -d '\r' | cut -d, -f1)"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
