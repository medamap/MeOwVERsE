#!/usr/bin/env bash
#
# The smoke test of the registration and of the administration of the users of the C# tower
# (TOWER-M2-6B, the C# mirror of TOWER-M2-2).
#
# The test walks the five acceptance items of the instruction, and it walks them in the same
# order and with the same checks as the PHP smoke (tools/test_tower_user_registration.sh):
#
#   1. the session of the administrator registered by the bootstrap answers 200 on
#      POST /api/v1/users, the user is created, and the role delegate-owner may be named,
#   2. the session of a delegate-owner answers 403 permission_denied on the same request (and not
#      401),
#   3. the administrator reads GET /api/v1/users and the answer carries no hash of a password,
#   4. a duplicate user name answers 400 user_name_taken,
#   5. the deletion of the last administrator answers 409 last_administrator.
#
# The test walks the rest of the API of the users too: the detail, the change and the deletion,
# the boss actor token of the machine plane, and the reasons of the design 3.6.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_tower_user_registration_cs.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/user-registration-test-cs"
PORT="${TOWER_USER_REGISTRATION_CS_PORT:-8199}"
HOST="127.0.0.1"
REPOSITORY="users"

rm -rf "${OUT}"
mkdir -p "${OUT}"

DB="${OUT}/tower.sqlite"
CONFIG="${OUT}/tower-bootstrap.ini"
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

json() {
    # json <file> <path> — reads a member out of a JSON document.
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
        # A member that the answer does not carry reads as absent. The check that asks for it
        # tells the difference between a member that is there and a member that is not.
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
    # status <headers file> — the status line of an answer.
    awk 'NR==1 {print $2}' "$1"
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

printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = true' > "${CONFIG}"

TOWER_DATABASE_PATH="${DB}" \
TOWER_BOOTSTRAP_CONFIG="${CONFIG}" \
    zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
        DOTNET_CLI_UI_LANGUAGE=en-US exec dotnet '${HOST_DLL}' --port ${PORT}" \
    > "${OUT}/server.log" 2>&1 &
SERVER_PID=$!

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

# The nodes and the actor tokens of the conformance plan are registered, so that the machine
# plane may be walked too. The plan of the front accounts is NOT applied: the front accounts of
# the test are made by the bootstrap registration, so that the tower holds exactly one
# administrator.
TOWER_DATABASE_PATH="${DB}" TOWER_BOOTSTRAP_CONFIG="${CONFIG}" \
    zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
        DOTNET_CLI_UI_LANGUAGE=en-US exec dotnet '${HOST_DLL}' --seed-actors" \
    > "${OUT}/seed.log" 2>&1
check "the actor tokens of the plan are registered" "the actor tokens of the plan are registered" \
    "$(cat "${OUT}/seed.log" | tail -n 1)"

BASE="http://${HOST}:${PORT}"
API="${BASE}/${REPOSITORY}.mewmew/api/v1"
REGISTER="${API}/bootstrap/register"

note "== the bootstrap registers the first administrator =="
curl -s -D "${OUT}/bootstrap.headers" -o "${OUT}/bootstrap.json" -X POST "${REGISTER}" \
    -H "Content-Type: application/json" \
    --data '{"bootstrap_user":"boss","bootstrap_password":"boss","user_name":"boss-admin","password":"boss-admin-password","display_name":"Boss Admin"}'
check "status of the bootstrap registration" "200" "$(status "${OUT}/bootstrap.headers")"
BOSS_TOKEN="$(json "${OUT}/bootstrap.json" session_token)"
check "the bootstrap carries a session token" "yes" "$([ -n "${BOSS_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 1. the administrator registers a user =="
curl -s -D "${OUT}/register.headers" -o "${OUT}/register.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-1","password":"delegate-1-password","display_name":"Delegate One","role":"delegate-owner"}'
check "status of the registration of a user" "200" "$(status "${OUT}/register.headers")"
check "the answer carries the user id" "user:delegate-1" "$(json "${OUT}/register.json" user_id)"
check "the answer carries the user name" "delegate-1" "$(json "${OUT}/register.json" user_name)"
check "the answer carries the role" "delegate-owner" "$(json "${OUT}/register.json" role)"
check "the answer carries the display name" "Delegate One" "$(json "${OUT}/register.json" display_name)"
check "the answer carries no session token" "" "$(json "${OUT}/register.json" session_token)"

# The row of the user is in the database, with the role delegate-owner.
ROLE="$(python3 - "${DB}" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT role FROM front_accounts WHERE user_name = ?", ("delegate-1",)
).fetchone()
print(row[0] if row is not None else "")
PYTHON
)"
check "the row of the user has the role delegate-owner" "delegate-owner" "${ROLE}"

# The registered user signs in on its own and holds a session of its own.
curl -s -D "${OUT}/signin.headers" -o "${OUT}/signin.json" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/sign-in" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-1","password":"delegate-1-password"}'
check "the registered user signs in" "200" "$(status "${OUT}/signin.headers")"
DELEGATE_TOKEN="$(json "${OUT}/signin.json" token)"
check "the sign in carries a token" "yes" "$([ -n "${DELEGATE_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 2. a delegate-owner may not register a user =="
curl -s -D "${OUT}/delegate-register.headers" -o "${OUT}/delegate-register.json" -X POST \
    "${API}/users" \
    -H "Authorization: Bearer ${DELEGATE_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-2","password":"delegate-2-password","role":"delegate-owner"}'
check "status of the registration by a delegate-owner" "403" "$(status "${OUT}/delegate-register.headers")"
check "the reason of the refusal" "permission_denied" "$(json "${OUT}/delegate-register.json" code)"
check "the refusal is not a 401" "no" "$([ "$(status "${OUT}/delegate-register.headers")" = "401" ] && echo yes || echo no)"
check "the refusal carries the error envelope" "error" "$(json "${OUT}/delegate-register.json" status)"

# The delegate-owner may not read the list of the users either.
curl -s -D "${OUT}/delegate-list.headers" -o "${OUT}/delegate-list.json" \
    -H "Authorization: Bearer ${DELEGATE_TOKEN}" "${API}/users"
check "status of the list by a delegate-owner" "403" "$(status "${OUT}/delegate-list.headers")"
check "the reason of the refusal of the list" "permission_denied" "$(json "${OUT}/delegate-list.json" code)"
note ""

note "== 3. the administrator reads the list of the users =="
curl -s -D "${OUT}/list.headers" -o "${OUT}/list.json" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" "${API}/users"
check "status of the list" "200" "$(status "${OUT}/list.headers")"
check "the list carries the number of the users" "2" "$(json "${OUT}/list.json" count)"
absent "the list carries no hash of a password" "password_hash" "${OUT}/list.json"
absent "the list carries no password at all" "password" "${OUT}/list.json"
absent "the list carries no session" "session" "${OUT}/list.json"

# The detail of one user has the same shape.
curl -s -D "${OUT}/detail.headers" -o "${OUT}/detail.json" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" "${API}/users/delegate-1"
check "status of the detail" "200" "$(status "${OUT}/detail.headers")"
check "the detail carries the user id" "user:delegate-1" "$(json "${OUT}/detail.json" user_id)"
check "the detail carries the role" "delegate-owner" "$(json "${OUT}/detail.json" role)"
absent "the detail carries no hash of a password" "password_hash" "${OUT}/detail.json"
absent "the detail carries no password at all" "password" "${OUT}/detail.json"
note ""

note "== 4. a duplicate user name =="
curl -s -D "${OUT}/duplicate.headers" -o "${OUT}/duplicate.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-1","password":"another-password","role":"viewer"}'
check "status of the duplicate" "400" "$(status "${OUT}/duplicate.headers")"
check "the reason of the duplicate" "user_name_taken" "$(json "${OUT}/duplicate.json" code)"
note ""

note "== 5. the deletion of the last administrator =="
# The tower holds one administrator only: the deletion of it by another administrator is refused
# with a 409 `last_administrator`.
#
# The second administrator is made by a promotion with a PATCH, and not by a registration
# (design 3.3.1 and 3.4). The promotion needs two administrators, so it is made after the
# administrator that is not the last one was deleted, in the walk of the change of a user.
#
# The order of the two refusals is the order of the design 3.3.5: a user may not delete itself
# (a 400 `self_delete_forbidden`), and the last administrator is never deleted (a 409
# `last_administrator`).

# The administrator that deletes itself is refused.
curl -s -D "${OUT}/self-delete.headers" -o "${OUT}/self-delete.json" -X DELETE \
    "${API}/users/boss-admin" -H "Authorization: Bearer ${BOSS_TOKEN}"
check "status of the self deletion" "400" "$(status "${OUT}/self-delete.headers")"
check "the reason of the self deletion" "self_delete_forbidden" "$(json "${OUT}/self-delete.json" code)"

# The role of the last administrator may not be taken away either.
curl -s -D "${OUT}/demote-last.headers" -o "${OUT}/demote-last.json" -X PATCH \
    "${API}/users/boss-admin" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"role":"viewer"}'
check "status of the demotion of the last administrator" "409" \
    "$(status "${OUT}/demote-last.headers")"
check "the reason of the demotion of the last administrator" "last_administrator" \
    "$(json "${OUT}/demote-last.json" code)"
note ""

note "== the change of a user =="
# A second administrator is registered and promoted, so that the administrator of the rest of the
# walk is not the user the walk changes. The promotion is the way the second administrator is
# made: a registration never makes one (design 3.3.1 and 3.4).
curl -s -o "${OUT}/register-admin.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"admin-2","password":"admin-2-password","role":"delegate-owner"}'
check "the second administrator is registered" "delegate-owner" \
    "$(json "${OUT}/register-admin.json" role)"
curl -s -o "${OUT}/promote-admin.json" -X PATCH "${API}/users/admin-2" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"role":"boss"}'
check "the second administrator is promoted" "boss" "$(json "${OUT}/promote-admin.json" role)"

curl -s -D "${OUT}/signin-admin.headers" -o "${OUT}/signin-admin.json" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/sign-in" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"admin-2","password":"admin-2-password"}'
ADMIN2_TOKEN="$(json "${OUT}/signin-admin.json" token)"
check "the second administrator signs in" "200" "$(status "${OUT}/signin-admin.headers")"

# The tower holds two administrators now. The deletion of one of them by the other is allowed,
# and the deletion of the last one is refused with a 409 `last_administrator`.
curl -s -D "${OUT}/delete-admin.headers" -o "${OUT}/delete-admin.json" -X DELETE \
    "${API}/users/boss-admin" -H "Authorization: Bearer ${ADMIN2_TOKEN}"
check "status of the deletion of an administrator that is not the last one" "200" \
    "$(status "${OUT}/delete-admin.headers")"
check "the answer carries the identity of the deleted administrator" "user:boss-admin" \
    "$(json "${OUT}/delete-admin.json" deleted)"

# Now the tower holds one administrator again, and the deletion of it is refused.
#
# The administrator that tries the deletion is the boss actor of the machine plane: it is an
# administrator and it is not the user, so the refusal is the one of the last administrator and
# not the one of the self deletion (design 3.3.5 and 8.3).
curl -s -D "${OUT}/last-admin.headers" -o "${OUT}/last-admin.json" -X DELETE \
    "${API}/users/admin-2" -H "Authorization: Bearer token-boss"
check "status of the deletion of the last administrator" "409" "$(status "${OUT}/last-admin.headers")"
check "the reason of the deletion of the last administrator" "last_administrator" \
    "$(json "${OUT}/last-admin.json" code)"

# The last administrator may not lose its role either.
curl -s -D "${OUT}/demote-last.headers" -o "${OUT}/demote-last.json" -X PATCH \
    "${API}/users/admin-2" \
    -H "Authorization: Bearer ${ADMIN2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"role":"viewer"}'
check "status of the demotion of the last administrator" "409" \
    "$(status "${OUT}/demote-last.headers")"
check "the reason of the demotion of the last administrator" "last_administrator" \
    "$(json "${OUT}/demote-last.json" code)"


# A third user, a plain delegate owner, is the one the walk changes.
curl -s -o "${OUT}/register-delegate.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${ADMIN2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-2","password":"delegate-2-password","role":"delegate-owner"}'
check "the third user is registered" "delegate-owner" "$(json "${OUT}/register-delegate.json" role)"
curl -s -o "${OUT}/signin-delegate.json" -X POST "${BASE}/${REPOSITORY}.mewmew/sign-in" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-2","password":"delegate-2-password"}'
DELEGATE2_TOKEN="$(json "${OUT}/signin-delegate.json" token)"

# The role of an administrator may be taken away when another administrator is left.
curl -s -D "${OUT}/demote.headers" -o "${OUT}/demote.json" -X PATCH \
    "${API}/users/delegate-1" \
    -H "Authorization: Bearer ${ADMIN2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"role":"viewer","display_name":"Demoted"}'
check "status of the demotion" "200" "$(status "${OUT}/demote.headers")"
check "the demoted user carries the role viewer" "viewer" "$(json "${OUT}/demote.json" role)"
check "the demoted user carries the new display name" "Demoted" "$(json "${OUT}/demote.json" display_name)"

# A user may change its own display name and its own password.
curl -s -D "${OUT}/self-change.headers" -o "${OUT}/self-change.json" -X PATCH \
    "${API}/users/delegate-2" \
    -H "Authorization: Bearer ${DELEGATE2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"display_name":"Renamed","password":"delegate-2-new-password"}'
check "status of the change of oneself" "200" "$(status "${OUT}/self-change.headers")"
check "the changed user carries the new display name" "Renamed" "$(json "${OUT}/self-change.json" display_name)"

# A user may not change its own role.
curl -s -D "${OUT}/self-role.headers" -o "${OUT}/self-role.json" -X PATCH \
    "${API}/users/delegate-2" \
    -H "Authorization: Bearer ${DELEGATE2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"role":"boss"}'
check "status of the change of the own role" "403" "$(status "${OUT}/self-role.headers")"
check "the reason of the change of the own role" "permission_denied" "$(json "${OUT}/self-role.json" code)"

# A user may not read the detail of somebody else.
curl -s -D "${OUT}/other-detail.headers" -o "${OUT}/other-detail.json" \
    -H "Authorization: Bearer ${DELEGATE2_TOKEN}" "${API}/users/admin-2"
check "status of the detail of somebody else" "403" "$(status "${OUT}/other-detail.headers")"
check "the reason of the detail of somebody else" "permission_denied" \
    "$(json "${OUT}/other-detail.json" code)"

# The refusal of the change of somebody else comes before the user is looked up, so that the
# existence of a user that does not exist is not told apart from the existence of a user that
# does (design 3.3.3 and 3.6).
curl -s -D "${OUT}/other-change.headers" -o "${OUT}/other-change.json" -X PATCH \
    "${API}/users/admin-2" \
    -H "Authorization: Bearer ${DELEGATE2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"display_name":"Hijacked"}'
check "status of the change of somebody else" "403" "$(status "${OUT}/other-change.headers")"
check "the reason of the change of somebody else" "permission_denied" \
    "$(json "${OUT}/other-change.json" code)"

# The same holds for a user that does not exist: the refusal is the same.
curl -s -D "${OUT}/other-change-missing.headers" -o "${OUT}/other-change-missing.json" -X PATCH \
    "${API}/users/nobody" \
    -H "Authorization: Bearer ${DELEGATE2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"display_name":"Hijacked"}'
check "status of the change of a user that does not exist" "403" \
    "$(status "${OUT}/other-change-missing.headers")"
check "the reason of the change of a user that does not exist" "permission_denied" \
    "$(json "${OUT}/other-change-missing.json" code)"

# The new password works and the old one does not.
curl -s -D "${OUT}/signin-new.headers" -o "${OUT}/signin-new.json" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/sign-in" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-2","password":"delegate-2-new-password"}'
check "the new password signs in" "200" "$(status "${OUT}/signin-new.headers")"
curl -s -D "${OUT}/signin-old.headers" -o "${OUT}/signin-old.json" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/sign-in" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-2","password":"delegate-2-password"}'
check "the old password does not sign in" "401" "$(status "${OUT}/signin-old.headers")"
note ""

note "== the deletion of a user =="
# The session of the deleted user is lost with it.
curl -s -D "${OUT}/delete.headers" -o "${OUT}/delete.json" -X DELETE \
    "${API}/users/delegate-2" -H "Authorization: Bearer ${ADMIN2_TOKEN}"
check "status of the deletion" "200" "$(status "${OUT}/delete.headers")"
check "the answer carries the identity of the deleted user" "user:delegate-2" \
    "$(json "${OUT}/delete.json" deleted)"
curl -s -D "${OUT}/deleted-session.headers" -o "${OUT}/deleted-session.json" \
    -H "Authorization: Bearer ${DELEGATE2_TOKEN}" "${API}/users"
check "the session of the deleted user is lost" "401" "$(status "${OUT}/deleted-session.headers")"
note ""

note "== the other reasons of the design 3.6 =="
# A registration without a credential at all is a 401.
curl -s -D "${OUT}/no-credential.headers" -o "${OUT}/no-credential.json" -X POST "${API}/users" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"viewer-1","password":"viewer-1-password"}'
check "status of the registration without a credential" "401" "$(status "${OUT}/no-credential.headers")"

# A registration with an unknown role is a 400 invalid_role.
curl -s -D "${OUT}/invalid-role.headers" -o "${OUT}/invalid-role.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${ADMIN2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"viewer-1","password":"viewer-1-password","role":"plain-member"}'
check "status of the registration with an unknown role" "400" "$(status "${OUT}/invalid-role.headers")"
check "the reason of the unknown role" "invalid_role" "$(json "${OUT}/invalid-role.json" code)"

# A registration that names the boss role is refused: the boss is made by a promotion.
curl -s -D "${OUT}/boss-role.headers" -o "${OUT}/boss-role.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${ADMIN2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"boss-2","password":"boss-2-password","role":"boss"}'
check "status of the registration that names the boss role" "400" \
    "$(status "${OUT}/boss-role.headers")"
check "the reason of the registration that names the boss role" "invalid_role" \
    "$(json "${OUT}/boss-role.json" code)"

# A registration without a role names the delegate-owner.
curl -s -D "${OUT}/default-role.headers" -o "${OUT}/default-role.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${ADMIN2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-3","password":"delegate-3-password"}'
check "status of the registration without a role" "200" "$(status "${OUT}/default-role.headers")"
check "the registration without a role names the delegate-owner" "delegate-owner" \
    "$(json "${OUT}/default-role.json" role)"

# A registration with a malformed user name is a 400.
curl -s -D "${OUT}/bad-name.headers" -o "${OUT}/bad-name.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${ADMIN2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"Bad Name","password":"bad-name-password"}'
check "status of the registration with a malformed user name" "400" \
    "$(status "${OUT}/bad-name.headers")"
check "the reason of the malformed user name" "invalid_request" "$(json "${OUT}/bad-name.json" code)"

# A registration with a short password is a 400.
curl -s -D "${OUT}/bad-password.headers" -o "${OUT}/bad-password.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${ADMIN2_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"shorty","password":"short"}'
check "status of the registration with a short password" "400" \
    "$(status "${OUT}/bad-password.headers")"

# The detail of a user that does not exist is a 404.
curl -s -D "${OUT}/missing.headers" -o "${OUT}/missing.json" \
    -H "Authorization: Bearer ${ADMIN2_TOKEN}" "${API}/users/nobody"
check "status of the detail of a user that does not exist" "404" "$(status "${OUT}/missing.headers")"
note ""

note "== the actor token of the boss of the machine plane =="
# The seed of the tower provides a node that speaks as the boss, with the token token-boss.
curl -s -D "${OUT}/actor-register.headers" -o "${OUT}/actor-register.json" -X POST \
    "${API}/users" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-4","password":"delegate-4-password","role":"worker"}'
check "status of the registration by a boss actor token" "200" \
    "$(status "${OUT}/actor-register.headers")"
check "the answer carries the role worker" "worker" "$(json "${OUT}/actor-register.json" role)"

# An actor token that is not a boss may not register a user.
curl -s -D "${OUT}/worker-register.headers" -o "${OUT}/worker-register.json" -X POST \
    "${API}/users" \
    -H "Authorization: Bearer token-full" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-5","password":"delegate-5-password","role":"worker"}'
check "status of the registration by a worker actor token" "403" \
    "$(status "${OUT}/worker-register.headers")"
check "the reason of the refusal of the worker actor token" "permission_denied" \
    "$(json "${OUT}/worker-register.json" code)"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
