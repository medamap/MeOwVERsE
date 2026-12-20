#!/usr/bin/env bash
#
# The comparison of the PHP tower and of the C# tower on the pages of the users and of the
# administration (TOWER-M2-6C, the C# mirror of TOWER-M2-3A and TOWER-M2-3B).
#
# The script boots the two towers side by side — the PHP one with `php -S` on one port, the C#
# one with the host of the tower on another — and it sends the same requests to both. It compares
# the status codes, the redirects and the load bearing HTML markers of the answers, and it reports
# every difference it finds.
#
# The load bearing markers are the ones the design fixes (TOWER-M2 design 3.3 and 3.4):
#
#   - the profile of an account: the user name, the display name, the role and the bio,
#   - the list of the users of the administration page, with the role of every account,
#   - the registration form: the roles it offers (without the `boss`) and the choice in charge,
#   - the error element of a failed registration,
#   - the section of the actors, which is always drawn.
#
# The session token is NOT compared: it is random and it is the clock of the run, so it differs
# between two runs of the same tower.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/compare_front_users_admin_php_cs.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-users-admin-compare"
PHP_PORT="${TOWER_FRONT_USERS_ADMIN_COMPARE_PHP_PORT:-8245}"
CS_PORT="${TOWER_FRONT_USERS_ADMIN_COMPARE_CS_PORT:-8246}"
HOST="127.0.0.1"
REPOSITORY="front"
BOSS_USER="boss"
BOSS_PASSWORD="tower-boss"
DELEGATE_USER="delegate-owner-1"
DELEGATE_PASSWORD="delegate-owner-1-password"
NEW_USER="admin-form-user"
NEW_PASSWORD="admin-form-password"

rm -rf "${OUT}"
mkdir -p "${OUT}/php" "${OUT}/cs"

PHP_DB="${OUT}/php/tower.sqlite"
CS_DB="${OUT}/cs/tower.sqlite"

PHP_PID=""
CS_PID=""
FAILURES=0

cleanup() {
    for pid in "${PHP_PID:-}" "${CS_PID:-}"; do
        if [ -n "${pid}" ]; then
            kill "${pid}" 2>/dev/null || true
            wait "${pid}" 2>/dev/null || true
        fi
    done
    PHP_PID=""
    CS_PID=""
}
trap cleanup EXIT

note() {
    printf '%s\n' "$*"
}

report() {
    # report <name> <php value> <cs value>
    local name="$1"
    local php="$2"
    local cs="$3"
    if [ "${php}" = "${cs}" ]; then
        printf 'PASS  %-56s %s\n' "${name}" "${cs}"
    else
        printf 'FAIL  %-56s php=%s cs=%s\n' "${name}" "${php}" "${cs}"
        FAILURES=$((FAILURES + 1))
    fi
}

status_of() {
    # status_of <headers file>
    awk 'NR==1 {print $2}' "$1"
}

location_of() {
    # location_of <headers file>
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

php_base() { printf 'http://%s:%s' "${HOST}" "${PHP_PORT}"; }
cs_base() { printf 'http://%s:%s' "${HOST}" "${CS_PORT}"; }

base_of() {
    if [ "$1" = "php" ]; then php_base; else cs_base; fi
}

# ask <side> <name> <method> <path> [cookie] [form body]
#
# It sends one request to one side and writes the headers and the body into the directory of the
# side. The name is the name of the request, so that the two sides may be compared afterwards.
ask() {
    local side="$1"
    local name="$2"
    local method="$3"
    local path="$4"
    local cookie="${5:-}"
    local form="${6:-}"
    local dir="${OUT}/${side}"
    local base
    base="$(base_of "${side}")"
    local args=(-s -D "${dir}/${name}.headers" -o "${dir}/${name}.body" -X "${method}")
    if [ -n "${cookie}" ]; then
        args+=(-H "Cookie: mewmew_front_session=${cookie}")
    fi
    if [ -n "${form}" ]; then
        args+=(-H "Content-Type: application/x-www-form-urlencoded" --data "${form}")
    fi
    curl "${args[@]}" "${base}${path}"
}

# compare_status <name> <request name>
compare_status() {
    report "$1" \
        "$(status_of "${OUT}/php/$2.headers")" "$(status_of "${OUT}/cs/$2.headers")"
}

# compare_location <name> <request name>
compare_location() {
    report "$1" \
        "$(location_of "${OUT}/php/$2.headers")" "$(location_of "${OUT}/cs/$2.headers")"
}

# compare_marker <name> <request name> <needle>
#
# The needle is counted in the two bodies, and the counts are compared. A marker that is in one
# body and not in the other is a difference, and so is a marker that appears a different number
# of times.
compare_marker() {
    local name="$1"
    local request="$2"
    local needle="$3"
    local php
    local cs
    php="$(grep -c -- "${needle}" "${OUT}/php/${request}.body" || true)"
    cs="$(grep -c -- "${needle}" "${OUT}/cs/${request}.body" || true)"
    report "${name}" "${php}" "${cs}"
}

# compare_body <name> <request name>
#
# The two documents are compared as they are. The documents of the front hold the style sheet of
# the theme in charge, and the style sheet is the same file on the two sides.
compare_body() {
    local name="$1"
    local request="$2"
    if diff -q "${OUT}/php/${request}.body" "${OUT}/cs/${request}.body" > /dev/null 2>&1; then
        printf 'PASS  %-56s identical\n' "${name}"
    else
        printf 'FAIL  %-56s the documents differ\n' "${name}"
        diff "${OUT}/php/${request}.body" "${OUT}/cs/${request}.body" | head -n 20
        FAILURES=$((FAILURES + 1))
    fi
}

note "== building the C# tower =="
CS_DLL="${REPOSITORY_ROOT}/src/Tower/Host/bin/Release/net10.0/MeOwVERsE.Tower.Host.dll"
zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
    NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
    dotnet build src/Tower/Host/MeOwVERsE.Tower.Host.csproj -c Release" > "${OUT}/build.log" 2>&1 || {
    note "the C# tower did not build:"
    cat "${OUT}/build.log"
    exit 2
}

note "== booting the two towers =="
TOWER_DATABASE_PATH="${PHP_DB}" TOWER_SEED=1 \
    php -S "${HOST}:${PHP_PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${OUT}/php-server.log" 2>&1 &
PHP_PID=$!

TOWER_DATABASE_PATH="${CS_DB}" TOWER_SEED=1 \
    zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
        DOTNET_CLI_UI_LANGUAGE=en-US exec dotnet '${CS_DLL}' --port ${CS_PORT}" \
    > "${OUT}/cs-server.log" 2>&1 &
CS_PID=$!

for side in php cs; do
    base="$(base_of "${side}")"
    attempt=0
    until curl -s -o /dev/null "${base}/${REPOSITORY}.mewmew"; do
        attempt=$((attempt + 1))
        if [ "${attempt}" -ge 100 ]; then
            note "the ${side} tower did not come up:"
            cat "${OUT}/${side}-server.log"
            exit 2
        fi
        sleep 0.2
    done
    note "the ${side} tower is up"
done
note ""

note "== the two sides hold the same seeded state =="
# The two towers are seeded with the same plan: the boss, the viewer and the three accounts of
# the stages. The list of the users of the administration page is compared, so the seeded state
# has to be the same on the two sides.
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -o /dev/null -X POST "${base}/${REPOSITORY}.mewmew/api/v1/users" \
        -H "Authorization: Bearer token-boss" \
        -H "Content-Type: application/json" \
        --data "{\"user_name\":\"${DELEGATE_USER}\",\"password\":\"${DELEGATE_PASSWORD}\",\"display_name\":\"Delegate Owner One\",\"role\":\"delegate-owner\"}"
done
note ""

note "== 1. the page of the own account without a credential =="
for side in php cs; do
    ask "${side}" "me-anon" GET "/${REPOSITORY}.mewmew/me"
done
compare_status "status of the own page without a cookie" "me-anon"
note ""

note "== 2. the sign in of the boss =="
for side in php cs; do
    ask "${side}" "signin" POST "/${REPOSITORY}.mewmew/login" "" \
        "user_name=${BOSS_USER}&password=${BOSS_PASSWORD}"
done
compare_status "status of the sign in" "signin"
compare_location "the sign in sends the browser to the top of the repository" "signin"

PHP_TOKEN="$(session_token "${OUT}/php/signin.headers")"
CS_TOKEN="$(session_token "${OUT}/cs/signin.headers")"
note "the token of the session was read on both sides: $([ -n "${PHP_TOKEN}" ] && echo yes || echo no)/$([ -n "${CS_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 3. the page of the own account with the cookie of the boss =="
ask php "me" GET "/${REPOSITORY}.mewmew/me" "${PHP_TOKEN}"
ask cs "me" GET "/${REPOSITORY}.mewmew/me" "${CS_TOKEN}"
compare_status "status of the own page with the cookie" "me"
compare_marker "the page carries the user name of the boss" "me" 'data-meta="user_name"'
compare_marker "the page carries the display name of the boss" "me" 'data-meta="display_name"'
compare_marker "the page carries the role of the boss" "me" 'data-meta="role"'
compare_marker "the page carries the bio of the account" "me" 'data-meta="bio"'
compare_marker "the page carries the section of the actors" "me" '<h2 class="section-title">アクター</h2>'
compare_marker "the page carries no hash of a password" "me" 'password_hash'
compare_body "the documents of the own page are the same" "me"
note ""

note "== 4. the page of another account by a delegate-owner =="
for side in php cs; do
    base="$(base_of "${side}")"
    token="$(session_token "${OUT}/${side}/signin.headers")"
    curl -s -D "${OUT}/${side}/delegate-signin.headers" -o "${OUT}/${side}/delegate-signin.body" \
        -X POST "${base}/${REPOSITORY}.mewmew/login" \
        -H "Content-Type: application/x-www-form-urlencoded" \
        --data "user_name=${DELEGATE_USER}&password=${DELEGATE_PASSWORD}"
    delegate_token="$(session_token "${OUT}/${side}/delegate-signin.headers")"
    ask "${side}" "users-by-delegate" GET "/${REPOSITORY}.mewmew/users/boss" "${delegate_token}"
done
compare_status "status of the page of another account by a delegate-owner" "users-by-delegate"
note ""

note "== 5. the page of the created account by the boss =="
ask php "users-by-boss" GET "/${REPOSITORY}.mewmew/users/${DELEGATE_USER}" "${PHP_TOKEN}"
ask cs "users-by-boss" GET "/${REPOSITORY}.mewmew/users/${DELEGATE_USER}" "${CS_TOKEN}"
compare_status "status of the page of the created account by the boss" "users-by-boss"
compare_marker "the page carries the display name of the created account" "users-by-boss" \
    'Delegate Owner One'
compare_marker "the page carries the role of the created account" "users-by-boss" \
    '<span class="meta-value">delegate-owner</span>'
compare_body "the documents of the page of an account are the same" "users-by-boss"
note ""

note "== 6. the page of an account that does not exist =="
ask php "users-missing" GET "/${REPOSITORY}.mewmew/users/nonexistent" "${PHP_TOKEN}"
ask cs "users-missing" GET "/${REPOSITORY}.mewmew/users/nonexistent" "${CS_TOKEN}"
compare_status "status of the page of an account that does not exist" "users-missing"
note ""

note "== 7. the own page in an unknown repository =="
ask php "me-unknown" GET "/unknownrepo.mewmew/me" "${PHP_TOKEN}"
ask cs "me-unknown" GET "/unknownrepo.mewmew/me" "${CS_TOKEN}"
compare_status "status of the own page in an unknown repository" "me-unknown"
note ""

note "== 8. the page of the administration without a credential =="
for side in php cs; do
    ask "${side}" "admin-anon" GET "/${REPOSITORY}.mewmew/admin"
done
compare_status "status of the admin page without a cookie" "admin-anon"
note ""

note "== 9. the page of the administration by a delegate-owner =="
for side in php cs; do
    delegate_token="$(session_token "${OUT}/${side}/delegate-signin.headers")"
    ask "${side}" "admin-by-delegate" GET "/${REPOSITORY}.mewmew/admin" "${delegate_token}"
done
compare_status "status of the admin page by a delegate-owner" "admin-by-delegate"
note ""

note "== 10. the page of the administration with the cookie of the boss =="
ask php "admin" GET "/${REPOSITORY}.mewmew/admin" "${PHP_TOKEN}"
ask cs "admin" GET "/${REPOSITORY}.mewmew/admin" "${CS_TOKEN}"
compare_status "status of the admin page with the cookie" "admin"
compare_marker "the list carries the boss" "admin" \
    '<span class="meta-label">boss</span><span class="meta-value">Boss</span>'
compare_marker "the list carries the viewer" "admin" \
    '<span class="meta-label">viewer</span><span class="meta-value">Viewer</span>'
compare_marker "the list carries the created account" "admin" \
    '<span class="meta-label">delegate-owner-1</span>'
compare_marker "the form offers the delegate-owner role" "admin" 'value="delegate-owner"'
compare_marker "the delegate-owner role is in charge" "admin" 'value="delegate-owner" selected'
compare_marker "the form offers the top-auditor role" "admin" 'value="top-auditor"'
compare_marker "the form does not offer the boss role" "admin" 'value="boss"'
compare_marker "the page carries the section of the actors" "admin" \
    '<h2 class="section-title">アクター一覧</h2>'
compare_marker "the page carries the registration form" "admin" \
    '<form method="post" action="/front.mewmew/admin/users">'
compare_marker "the page carries no hash of a password" "admin" 'password_hash'
compare_body "the documents of the admin page are the same" "admin"
note ""

note "== 11. the registration form is submitted by the boss =="
for side in php cs; do
    token="${PHP_TOKEN}"
    if [ "${side}" = "cs" ]; then token="${CS_TOKEN}"; fi
    ask "${side}" "form-post" POST "/${REPOSITORY}.mewmew/admin/users" "${token}" \
        "user_name=${NEW_USER}&password=${NEW_PASSWORD}&display_name=Admin Form User&role=delegate-owner"
done
compare_status "status of the form submission" "form-post"
compare_location "the redirect goes to the admin page" "form-post"
note ""

note "== 12. a duplicate submission redisplays the form =="
for side in php cs; do
    token="${PHP_TOKEN}"
    if [ "${side}" = "cs" ]; then token="${CS_TOKEN}"; fi
    ask "${side}" "form-dup" POST "/${REPOSITORY}.mewmew/admin/users" "${token}" \
        "user_name=${NEW_USER}&password=${NEW_PASSWORD}&display_name=Admin Form User&role=delegate-owner"
done
compare_status "status of the duplicate submission" "form-dup"
compare_marker "the redisplayed form carries the error element" "form-dup" 'class="form-error"'
note ""

note "== 13. the registration without a credential =="
for side in php cs; do
    ask "${side}" "form-anon" POST "/${REPOSITORY}.mewmew/admin/users" "" \
        "user_name=anon-form-user&password=${NEW_PASSWORD}&role=delegate-owner"
done
compare_status "status of the registration without a cookie" "form-anon"
note ""

note "== 14. the registration by a delegate-owner =="
for side in php cs; do
    delegate_token="$(session_token "${OUT}/${side}/delegate-signin.headers")"
    ask "${side}" "form-delegate" POST "/${REPOSITORY}.mewmew/admin/users" "${delegate_token}" \
        "user_name=delegate-form-user&password=${NEW_PASSWORD}&role=delegate-owner"
done
compare_status "status of the registration by a delegate-owner" "form-delegate"
note ""

note "== 15. the registration with a GET =="
for side in php cs; do
    token="${PHP_TOKEN}"
    if [ "${side}" = "cs" ]; then token="${CS_TOKEN}"; fi
    ask "${side}" "form-get" GET "/${REPOSITORY}.mewmew/admin/users" "${token}"
done
compare_status "status of the registration with a GET" "form-get"
note ""

note "== 16. the admin page in an unknown repository =="
ask php "admin-unknown" GET "/unknownrepo.mewmew/admin" "${PHP_TOKEN}"
ask cs "admin-unknown" GET "/unknownrepo.mewmew/admin" "${CS_TOKEN}"
compare_status "status of the admin page in an unknown repository" "admin-unknown"
note ""

note "== 17. the logo of the tower =="
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/logo.headers" -o "${OUT}/${side}/logo.body" \
        "${base}/${REPOSITORY}.mewmew/assets/logo"
done
compare_status "status of the logo" "logo"
report "the media type of the logo" \
    "$(awk 'tolower($1) == "content-type:" {print $2}' "${OUT}/php/logo.headers" | tr -d '\r')" \
    "$(awk 'tolower($1) == "content-type:" {print $2}' "${OUT}/cs/logo.headers" | tr -d '\r')"
report "the cache of the logo" \
    "$(awk 'tolower($1) == "cache-control:" {print $2}' "${OUT}/php/logo.headers" | tr -d '\r')" \
    "$(awk 'tolower($1) == "cache-control:" {print $2}' "${OUT}/cs/logo.headers" | tr -d '\r')"
if cmp -s "${OUT}/php/logo.body" "${OUT}/cs/logo.body"; then
    printf 'PASS  %-56s the bytes are the same\n' "the bytes of the logo"
else
    printf 'FAIL  %-56s the bytes differ\n' "the bytes of the logo"
    FAILURES=$((FAILURES + 1))
fi
note ""

note "== 18. the page of the sign in =="
for side in php cs; do
    ask "${side}" "login" GET "/${REPOSITORY}.mewmew/login"
done
compare_status "status of the page of the sign in" "login"
compare_marker "the page carries the form of the sign in" "login" \
    '<form method="post" action="/front.mewmew/login">'
compare_body "the documents of the page of the sign in are the same" "login"
note ""

note "== 19. the sign in at the root of the tower =="
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/root-login.headers" -o "${OUT}/${side}/root-login.body" \
        "${base}/login"
done
compare_status "status of the sign in at the root of the tower" "root-login"
compare_location "the sign in at the root goes to the sign in of the repository" "root-login"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "the two towers answered the same on every request"
    exit 0
fi
note "${FAILURES} difference(s) found"
exit 1
