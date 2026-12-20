#!/usr/bin/env bash
#
# The smoke test of the user profile of the C# tower (TOWER-M2-6D1, the C# mirror of
# TOWER-M2-4A).
#
# The test walks the acceptance items of the instruction that carry a bio, and it walks them in
# the same order and with the same checks as the PHP smoke (tools/test_tower_user_profile.sh):
#
#   1. the fresh database carries the profile columns (bio, icon_id, locale, created_at),
#   2. an existing database of the old shape is migrated, and the rows keep their values,
#   3. the boss registers a user with a bio on POST /api/v1/users, the answer is 200, and the
#      detail of the user carries the bio,
#   4. the user signs in on the front and holds a session of its own,
#   5. the own page (/me) of the user carries the bio row (data-meta="bio"),
#   6. the user changes its own bio with a PATCH, the detail and the own page show the new bio,
#   7. a bio over 500 characters is refused with the reason invalid_request, on the registration
#      and on the change.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_tower_user_profile_cs.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/user-profile-test-cs"
PORT="${TOWER_USER_PROFILE_CS_PORT:-8219}"
LEGACY_PORT="${TOWER_USER_PROFILE_CS_LEGACY_PORT:-8220}"
HOST="127.0.0.1"
REPOSITORY="front"
USER_NAME="profile-user"
USER_PASSWORD="profile-user-password"
USER_DISPLAY="Profile User"
BIO="Hello from the profile smoke."
NEW_BIO="The bio was changed."

rm -rf "${OUT}"
mkdir -p "${OUT}"

DB="${OUT}/tower.sqlite"
DB_LEGACY="${OUT}/tower-legacy.sqlite"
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

profile_columns() {
    # profile_columns <database> — the profile columns of the front_accounts table,
    # in a fixed order, so that the fresh shape and the migrated shape can be compared.
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
columns = {row[1] for row in connection.execute("PRAGMA table_info('front_accounts')")}
connection.close()
print(",".join(name for name in ("bio", "icon_id", "locale", "created_at") if name in columns))
PYTHON
}

note "== building the C# tower =="
zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
    NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
    dotnet build src/Tower/Host/MeOwVERsE.Tower.Host.csproj -c Release" > "${OUT}/build.log" 2>&1 || {
    note "the tower did not build:"
    cat "${OUT}/build.log"
    exit 2
}

note "== 1. the fresh database carries the profile columns =="
note "booting the tower on port ${PORT}, database ${DB}"

printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = true' > "${CONFIG}"

# The seeding is asked for, exactly as in the PHP smoke: the nodes and the actor tokens of the
# plan are registered, so that the boss actor token of the machine plane may administer the users.
TOWER_DATABASE_PATH="${DB}" \
TOWER_BOOTSTRAP_CONFIG="${CONFIG}" \
TOWER_SEED=1 \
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

check "the fresh database carries the profile columns" "bio,icon_id,locale,created_at" \
    "$(profile_columns "${DB}")"
note ""

note "== 2. an existing database of the old shape is migrated =="

# The database of the old shape, with one row that predates the profile columns.
rm -f "${DB_LEGACY}"
python3 - "${DB_LEGACY}" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
connection.execute(
    """CREATE TABLE front_accounts (
        user_id TEXT PRIMARY KEY,
        user_name TEXT NOT NULL UNIQUE,
        password_hash TEXT NOT NULL,
        display_name TEXT NOT NULL,
        role TEXT NOT NULL,
        domain_ids TEXT NOT NULL DEFAULT '[]',
        stage TEXT
    )"""
)
connection.execute(
    "INSERT INTO front_accounts (user_id, user_name, password_hash, display_name, role, domain_ids, stage)"
    " VALUES (?, ?, ?, ?, ?, ?, ?)",
    ("user:legacy-user", "legacy-user", "legacy-hash", "Legacy User", "boss", "[]", "public"),
)
connection.commit()
connection.close()
PYTHON

# The migration runs when a process constructs the database, as in the tower itself. The tower is
# started on the database of the old shape, and the migration of the database runs on the way.
# The tower of the old shape listens on its own port, so that the tower of the walk is not
# disturbed.
TOWER_DATABASE_PATH="${DB_LEGACY}" \
TOWER_BOOTSTRAP_CONFIG="${CONFIG}" \
    zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
        DOTNET_CLI_UI_LANGUAGE=en-US exec dotnet '${HOST_DLL}' --port ${LEGACY_PORT}" \
    > "${OUT}/legacy-server.log" 2>&1 &
LEGACY_PID=$!

attempt=0
until curl -s -o /dev/null "http://${HOST}:${LEGACY_PORT}/${REPOSITORY}.mewmew"; do
    attempt=$((attempt + 1))
    if [ "${attempt}" -ge 100 ]; then
        note "the tower did not come up on the database of the old shape:"
        cat "${OUT}/legacy-server.log"
        kill "${LEGACY_PID}" 2>/dev/null || true
        exit 2
    fi
    sleep 0.2
done
kill "${LEGACY_PID}" 2>/dev/null || true
wait "${LEGACY_PID}" 2>/dev/null || true

check "the migrated database carries the profile columns" "bio,icon_id,locale,created_at" \
    "$(profile_columns "${DB_LEGACY}")"

LEGACY_ROW="$(python3 - "${DB_LEGACY}" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT user_name, display_name, role, stage, bio, icon_id, locale, created_at"
    " FROM front_accounts WHERE user_name = 'legacy-user'"
).fetchone()
connection.close()
print(",".join("NULL" if cell is None else str(cell) for cell in row))
PYTHON
)"
check "the migrated row keeps its values" \
    "legacy-user,Legacy User,boss,public,,NULL,ja,NULL" "${LEGACY_ROW}"
note ""

BASE="http://${HOST}:${PORT}"
API="${BASE}/${REPOSITORY}.mewmew/api/v1"

note "== 3. the boss registers a user with a bio =="
curl -s -D "${OUT}/register.headers" -o "${OUT}/register.json" -X POST "${API}/users" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data "{\"user_name\":\"${USER_NAME}\",\"password\":\"${USER_PASSWORD}\",\"display_name\":\"${USER_DISPLAY}\",\"bio\":\"${BIO}\"}"
check "status of the registration" "200" "$(status "${OUT}/register.headers")"

# The detail of the user carries the bio that was registered.
curl -s -D "${OUT}/detail.headers" -o "${OUT}/detail.json" \
    -H "Authorization: Bearer token-boss" "${API}/users/${USER_NAME}"
check "status of the detail" "200" "$(status "${OUT}/detail.headers")"
check "the detail carries the bio" "${BIO}" "$(json "${OUT}/detail.json" bio)"
note ""

note "== 4. the sign in of the user on the front =="
curl -s -D "${OUT}/signin.headers" -o "${OUT}/signin.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${USER_NAME}&password=${USER_PASSWORD}"
check "status of the sign in" "302" "$(status "${OUT}/signin.headers")"

USER_TOKEN="$(session_token "${OUT}/signin.headers")"
check "the token of the session was read" "yes" \
    "$([ -n "${USER_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 5. the own page of the user carries the bio =="
curl -s -D "${OUT}/me.headers" -o "${OUT}/me.html" \
    -H "Cookie: mewmew_front_session=${USER_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/me"
check "status of the own page" "200" "$(status "${OUT}/me.headers")"
contains "the page carries a bio row" 'data-meta="bio"' "${OUT}/me.html"
contains "the page carries the bio" "${BIO}" "${OUT}/me.html"
note ""

note "== 6. the user changes its own bio =="
curl -s -D "${OUT}/patch.headers" -o "${OUT}/patch.json" -X PATCH \
    "${API}/users/${USER_NAME}" \
    -H "Authorization: Bearer ${USER_TOKEN}" \
    -H "Content-Type: application/json" \
    --data "{\"bio\":\"${NEW_BIO}\"}"
check "status of the change of the bio" "200" "$(status "${OUT}/patch.headers")"
check "the answer carries the new bio" "${NEW_BIO}" "$(json "${OUT}/patch.json" bio)"

# The detail and the own page show the new bio, and the old bio is gone.
curl -s -D "${OUT}/detail-again.headers" -o "${OUT}/detail-again.json" \
    -H "Authorization: Bearer token-boss" "${API}/users/${USER_NAME}"
check "the detail carries the new bio" "${NEW_BIO}" "$(json "${OUT}/detail-again.json" bio)"

curl -s -D "${OUT}/me-again.headers" -o "${OUT}/me-again.html" \
    -H "Cookie: mewmew_front_session=${USER_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/me"
check "status of the own page again" "200" "$(status "${OUT}/me-again.headers")"
contains "the page carries the new bio" "${NEW_BIO}" "${OUT}/me-again.html"
absent "the page carries no old bio" "${BIO}" "${OUT}/me-again.html"
note ""

note "== 7. a bio over 500 characters is refused =="
LONG_BIO="$(python3 -c 'print("a" * 501)')"

# The registration with a long bio is refused.
curl -s -D "${OUT}/long-register.headers" -o "${OUT}/long-register.json" -X POST "${API}/users" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data "{\"user_name\":\"long-bio-user\",\"password\":\"long-bio-password\",\"bio\":\"${LONG_BIO}\"}"
check "status of the registration with a long bio" "400" "$(status "${OUT}/long-register.headers")"
check "the reason of the registration with a long bio" "invalid_request" \
    "$(json "${OUT}/long-register.json" code)"

# The change with a long bio is refused, and the old bio is left alone.
curl -s -D "${OUT}/long-patch.headers" -o "${OUT}/long-patch.json" -X PATCH \
    "${API}/users/${USER_NAME}" \
    -H "Authorization: Bearer ${USER_TOKEN}" \
    -H "Content-Type: application/json" \
    --data "{\"bio\":\"${LONG_BIO}\"}"
check "status of the change with a long bio" "400" "$(status "${OUT}/long-patch.headers")"
check "the reason of the change with a long bio" "invalid_request" \
    "$(json "${OUT}/long-patch.json" code)"

curl -s -D "${OUT}/detail-after-refusal.headers" -o "${OUT}/detail-after-refusal.json" \
    -H "Authorization: Bearer token-boss" "${API}/users/${USER_NAME}"
check "the bio is left alone after the refusal" "${NEW_BIO}" \
    "$(json "${OUT}/detail-after-refusal.json" bio)"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
