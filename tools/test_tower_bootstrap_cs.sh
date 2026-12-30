#!/usr/bin/env bash
#
# The smoke test of the initialization and of the first registration of the C# tower
# (TOWER-M2-6A, the C# mirror of TOWER-M2-1).
#
# The test walks the six acceptance items of the instruction, and it walks them in the same
# order and with the same checks as the PHP smoke (tools/test_tower_bootstrap.sh):
#
#   1. a tower whose tower-bootstrap.ini is missing answers the uninitialized screen on
#      /{repository}.mewmew: three numbered steps, the missing file notice, and no form at all,
#   1b. the configuration file exists but is turned off: the disabled notice and no form,
#   1c. the guidance screen with the configuration file: three numbered steps, the API call and
#      the notice, and no form at all,
#   2. POST .../bootstrap/register with boss/boss and user_name=boss-admin answers 200, writes a
#      row with role=boss and returns a session_token,
#   3. the same request a second time answers 409 administrator_exists (and not 401),
#   4. after the configuration file is deleted the same request answers 401 bootstrap_unavailable,
#   5. after the administrator is deleted the request still answers 401 (the state of the tower
#      remembers that an administrator was registered),
#   6. GET .../bootstrap/status answers {"bootstrap_available":true,"administrator_registered":false}
#      before the registration, and false/true after it.
#
# The test also checks that the password of the bootstrap credential is never written into the
# database, and that the table tower_bootstrap_state holds its three columns.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_tower_bootstrap_cs.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/bootstrap-test-cs"
PORT="${TOWER_BOOTSTRAP_CS_PORT:-8198}"
HOST="127.0.0.1"
REPOSITORY="boot"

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
    value = value[key]
if isinstance(value, bool):
    print("true" if value else "false")
elif value is None:
    print("")
else:
    print(value)
PYTHON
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

# The configuration file does not exist yet: the tower is uninitialized.
rm -f "${CONFIG}"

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

BASE="http://${HOST}:${PORT}"
REGISTER="${BASE}/${REPOSITORY}.mewmew/api/v1/bootstrap/register"
STATUS_URL="${BASE}/${REPOSITORY}.mewmew/api/v1/bootstrap/status"

# The body of the registration. The credential of the bootstrap travels in the body, as two
# members, and not in an authorization header.
BODY='{"bootstrap_user":"boss","bootstrap_password":"boss","user_name":"boss-admin","password":"boss-admin-password","display_name":"Boss Admin"}'

note "== 1. the screen of the initialization, without the configuration file =="
curl -s -D "${OUT}/uninitialized.headers" -o "${OUT}/uninitialized.html" \
    "${BASE}/${REPOSITORY}.mewmew"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/uninitialized.headers")"
check "status of the front without an administrator" "200" "${STATUS}"
contains "the screen holds the heading of the initialization" "タワーは未初期化です" "${OUT}/uninitialized.html"
contains "the screen holds the missing file notice" "tower-bootstrap.ini が見つかりません" "${OUT}/uninitialized.html"
absent "the screen holds no registration form" 'method="post"' "${OUT}/uninitialized.html"
absent "the screen holds no password field" 'type="password"' "${OUT}/uninitialized.html"
absent "the screen holds no input field" "<input" "${OUT}/uninitialized.html"
absent "the screen shows no path of the configuration file" "${OUT}" "${OUT}/uninitialized.html"
note ""

note "== 1b. the configuration file exists but is turned off =="
printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = false' > "${CONFIG}"
curl -s -D "${OUT}/disabled.headers" -o "${OUT}/disabled.html" "${BASE}/${REPOSITORY}.mewmew"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/disabled.headers")"
check "status of the front with a turned off credential" "200" "${STATUS}"
contains "the screen holds the disabled notice" "初期資格情報は無効です" "${OUT}/disabled.html"
absent "the screen holds no registration form" 'method="post"' "${OUT}/disabled.html"
absent "the screen holds no password field" 'type="password"' "${OUT}/disabled.html"
absent "the screen holds no input field" "<input" "${OUT}/disabled.html"
curl -s -o "${OUT}/status-disabled.json" "${STATUS_URL}"
check "bootstrap_available with a turned off credential" "false" "$(json "${OUT}/status-disabled.json" bootstrap_available)"

# The credential is turned on again, and the file is the one the acceptance walk uses.
printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = true' > "${CONFIG}"
note ""

note "== 1c. the guidance screen, with the configuration file =="
curl -s -D "${OUT}/guidance.headers" -o "${OUT}/guidance.html" "${BASE}/${REPOSITORY}.mewmew"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/guidance.headers")"
check "status of the guidance screen" "200" "${STATUS}"
contains "the guidance screen holds the heading" "MeOwVERsE タワーの初期化" "${OUT}/guidance.html"
contains "the guidance screen holds the first step" "tower-bootstrap.ini をウェブルートの外に置き" "${OUT}/guidance.html"
contains "the guidance screen holds the second step" "api/v1/bootstrap/register" "${OUT}/guidance.html"
contains "the guidance screen holds the third step" "管理画面から他の利用者を登録" "${OUT}/guidance.html"
contains "the guidance screen holds the API call" "curl -X POST" "${OUT}/guidance.html"
contains "the guidance screen holds the API call of the repository" "/${REPOSITORY}.mewmew/api/v1/bootstrap/register" "${OUT}/guidance.html"
contains "the guidance screen holds the notice" "初期資格情報は最初の管理者が登録された瞬間に失効します" "${OUT}/guidance.html"
absent "the guidance screen holds no registration form" 'method="post"' "${OUT}/guidance.html"
absent "the guidance screen holds no password field" 'type="password"' "${OUT}/guidance.html"
absent "the guidance screen holds no input field" "<input" "${OUT}/guidance.html"
absent "the guidance screen shows no password" "boss</code>" "${OUT}/guidance.html"
# The three steps are numbered: the list of the steps has three items.
STEPS="$(grep -c '<li>' "${OUT}/guidance.html" || true)"
check "the guidance screen holds three numbered steps" "3" "${STEPS}"

# The JSON form of the front answers the JSON form of the initialization.
curl -s -D "${OUT}/guidance-json.headers" -o "${OUT}/guidance-json.json" \
    "${BASE}/${REPOSITORY}.mewmew?format=json"
CONTENT_TYPE="$(awk 'tolower($1) == "content-type:" {gsub(/\r/, ""); sub(/^[^ ]+ /, ""); print}' "${OUT}/guidance-json.headers")"
check "the JSON form of the front is JSON" "application/json; charset=utf-8" "${CONTENT_TYPE}"
check "the JSON form says the tower is not initialized" "false" "$(json "${OUT}/guidance-json.json" initialized)"
check "the JSON form carries the bootstrap availability" "true" "$(json "${OUT}/guidance-json.json" bootstrap_available)"
check "the JSON form carries the endpoint of the registration" \
    "/${REPOSITORY}.mewmew/api/v1/bootstrap/register" \
    "$(json "${OUT}/guidance-json.json" guidance.endpoint)"

# The status of the bootstrap, before the registration (acceptance item 6).
curl -s -o "${OUT}/status-before.json" "${STATUS_URL}"
check "bootstrap_available before the registration" "true" "$(json "${OUT}/status-before.json" bootstrap_available)"
check "administrator_registered before the registration" "false" "$(json "${OUT}/status-before.json" administrator_registered)"
note ""

note "== 2. the registration of the first administrator =="
curl -s -D "${OUT}/register.headers" -o "${OUT}/register.json" -X POST "${REGISTER}" \
    -H "Content-Type: application/json" \
    --data "${BODY}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/register.headers")"
check "status of the registration" "200" "${STATUS}"
check "the answer carries the user id" "user:boss-admin" "$(json "${OUT}/register.json" user_id)"
check "the answer carries the user name" "boss-admin" "$(json "${OUT}/register.json" user_name)"
check "the answer carries the role" "boss" "$(json "${OUT}/register.json" role)"
check "the answer carries the display name" "Boss Admin" "$(json "${OUT}/register.json" display_name)"
SESSION_TOKEN="$(json "${OUT}/register.json" session_token)"
check "the answer carries a session token" "yes" "$([ -n "${SESSION_TOKEN}" ] && echo yes || echo no)"

# The row of the administrator is in the database, with the role boss.
ROLE="$(python3 - "${DB}" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT role FROM front_accounts WHERE user_name = ?", ("boss-admin",)
).fetchone()
print(row[0] if row is not None else "")
PYTHON
)"
check "the row of the administrator has the role boss" "boss" "${ROLE}"

# The password of the bootstrap credential is nowhere in the database. The password of the
# bootstrap credential is `boss`, and the digest of the password of an account is a salted
# digest, so the plain password cannot be in the table.
LEAK="$(python3 - "${DB}" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
found = ""
for table, column in (
    ("front_accounts", "password_hash"),
    ("tower_bootstrap_state", "bootstrap_used_at"),
    ("tower_bootstrap_state", "administrator_registered_at"),
):
    for row in connection.execute(f"SELECT {column} FROM {table}"):
        value = row[0]
        if value is None:
            continue
        text = str(value)
        # The plain bootstrap password is never stored, and neither is a digest of it.
        if text == "boss" or text.startswith("boss:"):
            found = found + f"{table}.{column}={text};"
print(found)
PYTHON
)"
check "the password of the bootstrap credential is not in the database" "" "${LEAK}"

# The table of the state of the bootstrap holds its three columns.
COLUMNS="$(python3 - "${DB}" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
rows = connection.execute("PRAGMA table_info('tower_bootstrap_state')").fetchall()
print(",".join(row[1] for row in rows))
PYTHON
)"
check "the state table holds its three columns" \
    "id,administrator_registered_at,bootstrap_used_at" "${COLUMNS}"
note ""

note "== 3. the same registration a second time =="
curl -s -D "${OUT}/second.headers" -o "${OUT}/second.json" -X POST "${REGISTER}" \
    -H "Content-Type: application/json" \
    --data "${BODY}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/second.headers")"
check "status of the second registration" "409" "${STATUS}"
check "the reason of the second registration" "administrator_exists" "$(json "${OUT}/second.json" code)"
check "the second registration is not a 401" "no" "$([ "${STATUS}" = "401" ] && echo yes || echo no)"
note ""

note "== 4. the administrator is deleted, and then the configuration file =="
# The administrator is removed straight out of the database, because the deletion of the users
# is a later ticket (TOWER-M2-2).
python3 - "${DB}" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
connection.execute("DELETE FROM front_accounts WHERE user_name = ?", ("boss-admin",))
connection.execute("DELETE FROM front_sessions WHERE user_id = ?", ("user:boss-admin",))
connection.commit()
PYTHON

# The configuration file is deleted as well.
rm -f "${CONFIG}"
curl -s -D "${OUT}/deleted.headers" -o "${OUT}/deleted.json" -X POST "${REGISTER}" \
    -H "Content-Type: application/json" \
    --data "${BODY}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/deleted.headers")"
check "status of the registration without the file" "401" "${STATUS}"
check "the reason without the file" "bootstrap_unavailable" "$(json "${OUT}/deleted.json" code)"
note ""

note "== 5. the configuration file comes back, the credential does not =="
printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = true' > "${CONFIG}"
curl -s -D "${OUT}/after-delete.headers" -o "${OUT}/after-delete.json" -X POST "${REGISTER}" \
    -H "Content-Type: application/json" \
    --data "${BODY}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/after-delete.headers")"
check "status of the registration after the deletion" "401" "${STATUS}"
check "the reason after the deletion" "bootstrap_unavailable" "$(json "${OUT}/after-delete.json" code)"

# The state of the tower remembers that an administrator was registered.
REGISTERED="$(python3 - "${DB}" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT administrator_registered_at FROM tower_bootstrap_state WHERE id = 1"
).fetchone()
print("set" if row is not None and row[0] is not None else "unset")
PYTHON
)"
check "the state of the tower remembers the registration" "set" "${REGISTERED}"

# The screen of the initialization does not come back.
curl -s -D "${OUT}/after-delete-front.headers" -o "${OUT}/after-delete-front.html" \
    "${BASE}/${REPOSITORY}.mewmew"
contains "the screen of the initialization does not come back" "X-Tower-Front-Renderer: plain-html" \
    "${OUT}/after-delete-front.headers"
note ""

note "== 6. the status of the bootstrap =="
curl -s -o "${OUT}/status-after.json" "${STATUS_URL}"
check "bootstrap_available after the registration" "false" "$(json "${OUT}/status-after.json" bootstrap_available)"
check "administrator_registered after the registration" "true" "$(json "${OUT}/status-after.json" administrator_registered)"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
