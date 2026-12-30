#!/usr/bin/env bash
#
# The comparison of the PHP tower and of the C# tower on the operations of the users
# (TOWER-M2-6B, the C# mirror of TOWER-M2-2).
#
# The script boots the two towers side by side — the PHP one with `php -S` on one port, the C#
# one with the host of the tower on another — and it sends the same requests to both. It compares
# the status codes and the load bearing fields of the answers, and it reports every difference it
# finds.
#
# The load bearing fields are the ones the design fixes (TOWER-M2 design 3.3 and 3.6):
#
#   - the outcome of a registration: the user id, the user name, the role and the display name,
#   - the outcome of a list: the number of the users and the shape of every summary,
#   - the outcome of a detail: the user id, the user name, the display name, the role, the
#     domains, the number of the actors, the stage and the bio,
#   - the outcome of a change: the same fields, plus the identity of the deleted user,
#   - the reason code and the detail of a refusal,
#   - the state of the tower in the database: the rows of the accounts and the rows of the
#     sessions.
#
# The session token and the instants are NOT compared: they are random and they are the clock of
# the run, so they differ between two runs of the same tower. The hash of a password is not
# compared either: it is salted, and the salt is random.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/compare_tower_user_registration_php_cs.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/user-registration-compare"
PHP_PORT="${TOWER_USER_REGISTRATION_COMPARE_PHP_PORT:-8193}"
CS_PORT="${TOWER_USER_REGISTRATION_COMPARE_CS_PORT:-8194}"
HOST="127.0.0.1"
REPOSITORY="users"

rm -rf "${OUT}"
mkdir -p "${OUT}/php" "${OUT}/cs"

PHP_DB="${OUT}/php/tower.sqlite"
CS_DB="${OUT}/cs/tower.sqlite"
PHP_CONFIG="${OUT}/php/tower-bootstrap.ini"
CS_CONFIG="${OUT}/cs/tower-bootstrap.ini"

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
        printf 'PASS  %-52s %s\n' "${name}" "${cs}"
    else
        printf 'FAIL  %-52s php=%s cs=%s\n' "${name}" "${php}" "${cs}"
        FAILURES=$((FAILURES + 1))
    fi
}

json() {
    # json <file> <path> — reads a member out of a JSON document. An absent member reads as
    # the empty string, so that a missing member and an empty one do not drift apart.
    python3 - "$1" "$2" <<'PYTHON'
import json
import sys

try:
    with open(sys.argv[1], encoding="utf-8") as handle:
        document = json.load(handle)
except (OSError, ValueError):
    print("")
    raise SystemExit(0)
value = document
for key in sys.argv[2].split("."):
    if key == "":
        continue
    if isinstance(value, list):
        try:
            value = value[int(key)]
            continue
        except (ValueError, IndexError):
            print("")
            raise SystemExit(0)
    if not isinstance(value, dict) or key not in value:
        print("")
        raise SystemExit(0)
    value = value[key]
if isinstance(value, bool):
    print("true" if value else "false")
elif value is None:
    print("")
elif isinstance(value, (dict, list)):
    print(json.dumps(value, ensure_ascii=False, sort_keys=True))
else:
    print(value)
PYTHON
}

status_of() {
    # status_of <headers file>
    awk 'NR==1 {print $2}' "$1"
}

php_base() { printf 'http://%s:%s' "${HOST}" "${PHP_PORT}"; }
cs_base() { printf 'http://%s:%s' "${HOST}" "${CS_PORT}"; }

base_of() {
    if [ "$1" = "php" ]; then php_base; else cs_base; fi
}

# ask <side> <out dir> <method> <path> <body> <credential> — sends one request and writes the
# status and the body into the directory of the side.
ask() {
    local side="$1"
    local dir="$2"
    local method="$3"
    local path="$4"
    local body="${5:-}"
    local credential="${6:-}"
    local base
    base="$(base_of "${side}")"
    if [ -n "${credential}" ]; then
        if [ -n "${body}" ]; then
            curl -s -D "${dir}/headers" -o "${dir}/body.json" -X "${method}" "${base}${path}" \
                -H "Authorization: Bearer ${credential}" \
                -H "Content-Type: application/json" --data "${body}"
        else
            curl -s -D "${dir}/headers" -o "${dir}/body.json" -X "${method}" "${base}${path}" \
                -H "Authorization: Bearer ${credential}"
        fi
    else
        if [ -n "${body}" ]; then
            curl -s -D "${dir}/headers" -o "${dir}/body.json" -X "${method}" "${base}${path}" \
                -H "Content-Type: application/json" --data "${body}"
        else
            curl -s -D "${dir}/headers" -o "${dir}/body.json" -X "${method}" "${base}${path}"
        fi
    fi
}

# field <dir> <name> — reads a load bearing field out of the body of the answer.
field() {
    json "$1/body.json" "$2"
}

# The two sides are driven with the same requests, and the answers are compared field by field.
compare() {
    # compare <name> <field path>
    local name="$1"
    local path="$2"
    report "${name}" \
        "$(field "${OUT}/php" "${path}")" "$(field "${OUT}/cs" "${path}")"
}

# compare_status <name>
compare_status() {
    report "$1" \
        "$(status_of "${OUT}/php/headers")" "$(status_of "${OUT}/cs/headers")"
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
printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = true' > "${PHP_CONFIG}"
printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = true' > "${CS_CONFIG}"

TOWER_DATABASE_PATH="${PHP_DB}" \
TOWER_BOOTSTRAP_CONFIG="${PHP_CONFIG}" \
    php -S "${HOST}:${PHP_PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${OUT}/php-server.log" 2>&1 &
PHP_PID=$!

TOWER_DATABASE_PATH="${CS_DB}" \
TOWER_BOOTSTRAP_CONFIG="${CS_CONFIG}" \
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

# The nodes and the actor tokens of the conformance plan are registered on both sides, so that
# the machine plane may be walked too. The plan of the front accounts is NOT applied: the front
# accounts of the walk are made by the bootstrap registration, so that the tower holds exactly
# one administrator.
TOWER_DATABASE_PATH="${PHP_DB}" TOWER_BOOTSTRAP_CONFIG="${PHP_CONFIG}" \
    php "${REPOSITORY_ROOT}/tools/seed_boss_actor.php" > "${OUT}/php-seed.log" 2>&1
TOWER_DATABASE_PATH="${CS_DB}" TOWER_BOOTSTRAP_CONFIG="${CS_CONFIG}" \
    zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
        DOTNET_CLI_UI_LANGUAGE=en-US exec dotnet '${CS_DLL}' --seed-actors" \
    > "${OUT}/cs-seed.log" 2>&1
note "the actor tokens of the plan are registered on both sides"
note ""

API="/${REPOSITORY}.mewmew/api/v1"

note "== 1. the bootstrap registers the first administrator =="
BOOTSTRAP_BODY='{"bootstrap_user":"boss","bootstrap_password":"boss","user_name":"boss-admin","password":"boss-admin-password","display_name":"Boss Admin"}'
for side in php cs; do
    ask "${side}" "${OUT}/${side}" POST "${API}/bootstrap/register" "${BOOTSTRAP_BODY}"
done
compare_status "status code of the bootstrap registration"
compare "the bootstrap registration carries the user id" user_id
compare "the bootstrap registration carries the user name" user_name
compare "the bootstrap registration carries the role" role

PHP_TOKEN="$(field "${OUT}/php" session_token)"
CS_TOKEN="$(field "${OUT}/cs" session_token)"
report "the bootstrap registration carries a session token" \
    "$([ -n "${PHP_TOKEN}" ] && echo yes || echo no)" \
    "$([ -n "${CS_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 2. the registration of a user =="
REGISTER_BODY='{"user_name":"delegate-1","password":"delegate-1-password","display_name":"Delegate One","role":"delegate-owner"}'
ask php "${OUT}/php" POST "${API}/users" "${REGISTER_BODY}" "${PHP_TOKEN}"
ask cs "${OUT}/cs" POST "${API}/users" "${REGISTER_BODY}" "${CS_TOKEN}"
compare_status "status code of the registration of a user"
compare "the registration carries the status" status
compare "the registration carries the user id" user_id
compare "the registration carries the user name" user_name
compare "the registration carries the role" role
compare "the registration carries the display name" display_name
compare "the registration carries no session token" session_token
note ""

note "== 3. the row of the user in the database =="
ROLE_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT role FROM front_accounts WHERE user_name = ?", ("delegate-1",)
).fetchone()
print(row[0] if row is not None else "")
PYTHON
}
report "the row of the user has the role delegate-owner" \
    "$(ROLE_OF "${PHP_DB}")" "$(ROLE_OF "${CS_DB}")"
note ""

note "== 4. the sign in of the registered user =="
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/signin.headers" -o "${OUT}/${side}/signin.json" -X POST \
        "${base}/${REPOSITORY}.mewmew/sign-in" \
        -H "Content-Type: application/json" \
        --data '{"user_name":"delegate-1","password":"delegate-1-password"}'
done
report "status code of the sign in" \
    "$(status_of "${OUT}/php/signin.headers")" "$(status_of "${OUT}/cs/signin.headers")"
PHP_DELEGATE="$(json "${OUT}/php/signin.json" token)"
CS_DELEGATE="$(json "${OUT}/cs/signin.json" token)"
report "the sign in carries a token" \
    "$([ -n "${PHP_DELEGATE}" ] && echo yes || echo no)" \
    "$([ -n "${CS_DELEGATE}" ] && echo yes || echo no)"
note ""

note "== 5. a delegate-owner may not register a user =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"delegate-2","password":"delegate-2-password","role":"delegate-owner"}' \
            "${PHP_DELEGATE}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"delegate-2","password":"delegate-2-password","role":"delegate-owner"}' \
            "${CS_DELEGATE}"
    fi
done
compare_status "status code of the registration by a delegate-owner"
compare "the reason of the refusal of the delegate-owner" code
compare "the detail of the refusal of the delegate-owner" detail
compare "the refusal carries the error envelope" status
note ""

note "== 6. a delegate-owner may not read the list of the users =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" GET "${API}/users" "" "${PHP_DELEGATE}"
    else
        ask "${side}" "${OUT}/${side}" GET "${API}/users" "" "${CS_DELEGATE}"
    fi
done
compare_status "status code of the list by a delegate-owner"
compare "the reason of the refusal of the list" code
compare "the detail of the refusal of the list" detail
note ""

note "== 7. the administrator reads the list of the users =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" GET "${API}/users" "" "${PHP_TOKEN}"
    else
        ask "${side}" "${OUT}/${side}" GET "${API}/users" "" "${CS_TOKEN}"
    fi
done
compare_status "status code of the list"
compare "the list carries the status" status
compare "the list carries the number of the users" count
# The shape of every summary is compared member by member.
SUMMARY_FIELDS="user_id user_name display_name role domain_ids has_actors stage bio"
for index in 0 1; do
    for member in ${SUMMARY_FIELDS}; do
        compare "the summary ${index} carries ${member}" "users.${index}.${member}"
    done
done
note ""

note "== 8. the detail of a user =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" GET "${API}/users/delegate-1" "" "${PHP_TOKEN}"
    else
        ask "${side}" "${OUT}/${side}" GET "${API}/users/delegate-1" "" "${CS_TOKEN}"
    fi
done
compare_status "status code of the detail"
compare "the detail carries the status" status
for member in ${SUMMARY_FIELDS}; do
    compare "the detail carries ${member}" "${member}"
done
note ""

note "== 9. a duplicate user name =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"delegate-1","password":"another-password","role":"viewer"}' "${PHP_TOKEN}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"delegate-1","password":"another-password","role":"viewer"}' "${CS_TOKEN}"
    fi
done
compare_status "status code of the duplicate"
compare "the reason of the duplicate" code
compare "the detail of the duplicate" detail
note ""

note "== 10. the administrator may not delete itself =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" DELETE "${API}/users/boss-admin" "" "${PHP_TOKEN}"
    else
        ask "${side}" "${OUT}/${side}" DELETE "${API}/users/boss-admin" "" "${CS_TOKEN}"
    fi
done
compare_status "status code of the self deletion"
compare "the reason of the self deletion" code
compare "the detail of the self deletion" detail
note ""

note "== 11. the role of the last administrator may not be taken away =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/boss-admin" '{"role":"viewer"}' "${PHP_TOKEN}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/boss-admin" '{"role":"viewer"}' "${CS_TOKEN}"
    fi
done
compare_status "status code of the demotion of the last administrator"
compare "the reason of the demotion of the last administrator" code
compare "the detail of the demotion of the last administrator" detail
note ""

note "== 12. the second administrator is registered and promoted =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"admin-2","password":"admin-2-password","role":"delegate-owner"}' "${PHP_TOKEN}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"admin-2","password":"admin-2-password","role":"delegate-owner"}' "${CS_TOKEN}"
    fi
done
compare_status "status code of the registration of the second administrator"
compare "the second administrator is a delegate-owner" role

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/admin-2" '{"role":"boss"}' "${PHP_TOKEN}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/admin-2" '{"role":"boss"}' "${CS_TOKEN}"
    fi
done
compare_status "status code of the promotion"
compare "the second administrator is a boss" role
note ""

note "== 13. the sign in of the second administrator =="
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/signin2.headers" -o "${OUT}/${side}/signin2.json" -X POST \
        "${base}/${REPOSITORY}.mewmew/sign-in" \
        -H "Content-Type: application/json" \
        --data '{"user_name":"admin-2","password":"admin-2-password"}'
done
report "status code of the sign in of the second administrator" \
    "$(status_of "${OUT}/php/signin2.headers")" "$(status_of "${OUT}/cs/signin2.headers")"
PHP_ADMIN2="$(json "${OUT}/php/signin2.json" token)"
CS_ADMIN2="$(json "${OUT}/cs/signin2.json" token)"
note ""

note "== 14. the deletion of an administrator that is not the last one =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" DELETE "${API}/users/boss-admin" "" "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" DELETE "${API}/users/boss-admin" "" "${CS_ADMIN2}"
    fi
done
compare_status "status code of the deletion of the first administrator"
compare "the deletion carries the status" status
compare "the deletion carries the identity of the deleted user" deleted
note ""

note "== 15. the deletion of the last administrator is refused =="
for side in php cs; do
    ask "${side}" "${OUT}/${side}" DELETE "${API}/users/admin-2" "" "token-boss"
done
compare_status "status code of the deletion of the last administrator"
compare "the reason of the deletion of the last administrator" code
compare "the detail of the deletion of the last administrator" detail
note ""

note "== 16. the change of a user =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"delegate-2","password":"delegate-2-password","role":"delegate-owner"}' \
            "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"delegate-2","password":"delegate-2-password","role":"delegate-owner"}' \
            "${CS_ADMIN2}"
    fi
done
compare_status "status code of the registration of the third user"
compare "the third user is a delegate-owner" role

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/delegate-1" \
            '{"role":"viewer","display_name":"Demoted"}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/delegate-1" \
            '{"role":"viewer","display_name":"Demoted"}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the demotion"
compare "the demoted user carries the status" status
compare "the demoted user carries the role viewer" role
compare "the demoted user carries the new display name" display_name
note ""

note "== 16b. the stage and the bio of a user =="
# The stage and the bio are part of the profile (TOWER-M2 design 5.1 and TOWER-11-DISCLOSURE-
# STAGES design 3.5). The walk checks the four shapes of the stage: the stage that the tower
# knows, the stage that the tower does not know, the stage of null, and the stage that is not
# there at all.
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"staged","password":"staged-password","role":"worker","stage":"2"}' \
            "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"staged","password":"staged-password","role":"worker","stage":"2"}' \
            "${CS_ADMIN2}"
    fi
done
compare_status "status code of the registration with a stage"
compare "the registration carries the stage" stage

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" '{"stage":"3"}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" '{"stage":"3"}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the change of the stage"
compare "the changed user carries the stage" stage

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" '{"stage":"9"}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" '{"stage":"9"}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the change of an unknown stage"
compare "the reason of the unknown stage" code
compare "the detail of the unknown stage" detail

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" '{"stage":null}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" '{"stage":null}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the change of the stage to null"
compare "the stage of null is the stage one" stage

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" '{"bio":"Hello."}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" '{"bio":"Hello."}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the change of the bio"
compare "the changed user carries the bio" bio

LONG_BIO="$(python3 -c 'print("a" * 501)')"
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" "{\"bio\":\"${LONG_BIO}\"}" \
            "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/staged" "{\"bio\":\"${LONG_BIO}\"}" \
            "${CS_ADMIN2}"
    fi
done
compare_status "status code of the change of a long bio"
compare "the reason of the long bio" code
compare "the detail of the long bio" detail

# The stage of the account of a user that changes itself is the business of the administrator.
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"plain","password":"plain-password","role":"worker"}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"plain","password":"plain-password","role":"worker"}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the registration of a plain worker"

for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/signin6.headers" -o "${OUT}/${side}/signin6.json" -X POST \
        "${base}/${REPOSITORY}.mewmew/sign-in" \
        -H "Content-Type: application/json" \
        --data '{"user_name":"plain","password":"plain-password"}'
done
PHP_PLAIN="$(json "${OUT}/php/signin6.json" token)"
CS_PLAIN="$(json "${OUT}/cs/signin6.json" token)"

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/plain" '{"stage":"2"}' "${PHP_PLAIN}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/plain" '{"stage":"2"}' "${CS_PLAIN}"
    fi
done
compare_status "status code of the change of the own stage"
compare "the reason of the change of the own stage" code
compare "the detail of the change of the own stage" detail

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/plain" '{"domain_ids":["d1"]}' "${PHP_PLAIN}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/plain" '{"domain_ids":["d1"]}' "${CS_PLAIN}"
    fi
done
compare_status "status code of the change of the own domains"
compare "the reason of the change of the own domains" code
compare "the detail of the change of the own domains" detail
note ""

note "== 17. a user may not change its own role =="
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/signin3.headers" -o "${OUT}/${side}/signin3.json" -X POST \
        "${base}/${REPOSITORY}.mewmew/sign-in" \
        -H "Content-Type: application/json" \
        --data '{"user_name":"delegate-2","password":"delegate-2-password"}'
done
PHP_DELEGATE2="$(json "${OUT}/php/signin3.json" token)"
CS_DELEGATE2="$(json "${OUT}/cs/signin3.json" token)"

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/delegate-2" '{"role":"boss"}' "${PHP_DELEGATE2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/delegate-2" '{"role":"boss"}' "${CS_DELEGATE2}"
    fi
done
compare_status "status code of the change of the own role"
compare "the reason of the change of the own role" code
compare "the detail of the change of the own role" detail
note ""

note "== 18. a user may not read the detail of somebody else =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" GET "${API}/users/admin-2" "" "${PHP_DELEGATE2}"
    else
        ask "${side}" "${OUT}/${side}" GET "${API}/users/admin-2" "" "${CS_DELEGATE2}"
    fi
done
compare_status "status code of the detail of somebody else"
compare "the reason of the detail of somebody else" code
compare "the detail of the detail of somebody else" detail
note ""

note "== 19. a user may not change somebody else =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/admin-2" '{"display_name":"Hijacked"}' \
            "${PHP_DELEGATE2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/admin-2" '{"display_name":"Hijacked"}' \
            "${CS_DELEGATE2}"
    fi
done
compare_status "status code of the change of somebody else"
compare "the reason of the change of somebody else" code
compare "the detail of the change of somebody else" detail
note ""

note "== 20. the change of a user that does not exist is refused the same way =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/nobody" '{"display_name":"Hijacked"}' \
            "${PHP_DELEGATE2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/nobody" '{"display_name":"Hijacked"}' \
            "${CS_DELEGATE2}"
    fi
done
compare_status "status code of the change of a user that does not exist"
compare "the reason of the change of a user that does not exist" code
compare "the detail of the change of a user that does not exist" detail
note ""

note "== 21. a user may change its own display name and its own password =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/delegate-2" \
            '{"display_name":"Renamed","password":"delegate-2-new-password"}' "${PHP_DELEGATE2}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/delegate-2" \
            '{"display_name":"Renamed","password":"delegate-2-new-password"}' "${CS_DELEGATE2}"
    fi
done
compare_status "status code of the change of oneself"
compare "the changed user carries the display name" display_name
compare "the changed user carries the role" role
note ""

note "== 22. the new password works and the old one does not =="
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/signin4.headers" -o "${OUT}/${side}/signin4.json" -X POST \
        "${base}/${REPOSITORY}.mewmew/sign-in" \
        -H "Content-Type: application/json" \
        --data '{"user_name":"delegate-2","password":"delegate-2-new-password"}'
done
report "status code of the sign in with the new password" \
    "$(status_of "${OUT}/php/signin4.headers")" "$(status_of "${OUT}/cs/signin4.headers")"
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/signin5.headers" -o "${OUT}/${side}/signin5.json" -X POST \
        "${base}/${REPOSITORY}.mewmew/sign-in" \
        -H "Content-Type: application/json" \
        --data '{"user_name":"delegate-2","password":"delegate-2-password"}'
done
report "status code of the sign in with the old password" \
    "$(status_of "${OUT}/php/signin5.headers")" "$(status_of "${OUT}/cs/signin5.headers")"
note ""

note "== 23. the deletion of a user takes its sessions away =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" DELETE "${API}/users/delegate-2" "" "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" DELETE "${API}/users/delegate-2" "" "${CS_ADMIN2}"
    fi
done
compare_status "status code of the deletion of the third user"
compare "the deletion carries the identity of the deleted user" deleted

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" GET "${API}/users" "" "${PHP_DELEGATE2}"
    else
        ask "${side}" "${OUT}/${side}" GET "${API}/users" "" "${CS_DELEGATE2}"
    fi
done
compare_status "the session of the deleted user is lost"
note ""

note "== 24. the other reasons of the design 3.6 =="
for side in php cs; do
    ask "${side}" "${OUT}/${side}" POST "${API}/users" \
        '{"user_name":"viewer-1","password":"viewer-1-password"}'
done
compare_status "status code of the registration without a credential"
compare "the reason of the registration without a credential" code

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"viewer-1","password":"viewer-1-password","role":"plain-member"}' \
            "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"viewer-1","password":"viewer-1-password","role":"plain-member"}' \
            "${CS_ADMIN2}"
    fi
done
compare_status "status code of the registration with an unknown role"
compare "the reason of the unknown role" code
compare "the detail of the unknown role" detail

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"boss-2","password":"boss-2-password","role":"boss"}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"boss-2","password":"boss-2-password","role":"boss"}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the registration that names the boss role"
compare "the reason of the registration that names the boss role" code

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"delegate-3","password":"delegate-3-password"}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"delegate-3","password":"delegate-3-password"}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the registration without a role"
compare "the registration without a role names the delegate-owner" role

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"Bad Name","password":"bad-name-password"}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"Bad Name","password":"bad-name-password"}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the registration with a malformed user name"
compare "the reason of the malformed user name" code
compare "the detail of the malformed user name" detail

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"shorty","password":"short"}' "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            '{"user_name":"shorty","password":"short"}' "${CS_ADMIN2}"
    fi
done
compare_status "status code of the registration with a short password"
compare "the reason of the short password" code
compare "the detail of the short password" detail

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" GET "${API}/users/nobody" "" "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" GET "${API}/users/nobody" "" "${CS_ADMIN2}"
    fi
done
compare_status "status code of the detail of a user that does not exist"
compare "the reason of the missing user" code
compare "the detail of the missing user" detail
note ""

note "== 25. the machine plane =="
for side in php cs; do
    ask "${side}" "${OUT}/${side}" POST "${API}/users" \
        '{"user_name":"delegate-4","password":"delegate-4-password","role":"worker"}' "token-boss"
done
compare_status "status code of the registration by a boss actor token"
compare "the answer carries the role worker" role

for side in php cs; do
    ask "${side}" "${OUT}/${side}" POST "${API}/users" \
        '{"user_name":"delegate-5","password":"delegate-5-password","role":"worker"}' "token-full"
done
compare_status "status code of the registration by a worker actor token"
compare "the reason of the refusal of the worker actor token" code
compare "the detail of the refusal of the worker actor token" detail
note ""

note "== 26. the rows of the accounts in the database =="
ACCOUNTS_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
rows = connection.execute(
    "SELECT user_name, role, display_name, domain_ids, stage, bio, locale FROM front_accounts"
    " ORDER BY user_name"
).fetchall()
for row in rows:
    print("|".join("" if value is None else str(value) for value in row))
PYTHON
}
report "the rows of the accounts are the same" \
    "$(ACCOUNTS_OF "${PHP_DB}")" "$(ACCOUNTS_OF "${CS_DB}")"

SESSIONS_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
rows = connection.execute(
    "SELECT user_id FROM front_sessions ORDER BY user_id"
).fetchall()
print(len(rows))
PYTHON
}
report "the number of the sessions is the same" \
    "$(SESSIONS_OF "${PHP_DB}")" "$(SESSIONS_OF "${CS_DB}")"
note ""

note "== 27. the method of the operations =="
for side in php cs; do
    ask "${side}" "${OUT}/${side}" PUT "${API}/users" '{"user_name":"putter","password":"putter-password"}'
done
compare_status "status code of a PUT on the users"

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users/delegate-1" '{"display_name":"Posted"}' \
            "${PHP_ADMIN2}"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users/delegate-1" '{"display_name":"Posted"}' \
            "${CS_ADMIN2}"
    fi
done
compare_status "status code of a POST on one user"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "the PHP tower and the C# tower answer the same"
    exit 0
fi
note "${FAILURES} difference(s) found"
exit 1
