#!/usr/bin/env bash
#
# The comparison of the PHP tower and of the C# tower on the profile of a user
# (TOWER-M2-6D1, the C# mirror of TOWER-M2-4A).
#
# The script boots the two towers side by side — the PHP one with `php -S` on one port, the C#
# one with the host of the tower on another — and it sends the same requests to both. It compares
# the status codes and the load bearing fields of the answers, and it reports every difference it
# finds.
#
# The load bearing fields are the ones the profile of a user is made of (TOWER-M2 design 5.1 and
# 5.2):
#
#   - the shape of the columns of the front_accounts table: the four profile columns and their
#     definitions,
#   - the outcome of a registration that names a bio: the user id, the user name, the role, the
#     display name and the bio,
#   - the outcome of a detail: the whole summary, the bio among them,
#   - the outcome of a change of the bio: the whole summary again,
#   - the reason code and the detail of a refusal of a bio over 500 characters,
#   - the state of the tower in the database: the rows of the accounts, with the bio, the icon,
#     the locale and the registration time,
#   - the own page of the user: the row of the bio and the value of it.
#
# The session token and the instants are NOT compared: they are random and they are the clock of
# the run, so they differ between two runs of the same tower. The hash of a password is not
# compared either: it is salted, and the salt is random. The registration time is compared only
# for its shape (it is there, and it is the shape of an instant), and not for its value.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/compare_tower_user_profile_php_cs.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/user-profile-compare"
PHP_PORT="${TOWER_USER_PROFILE_COMPARE_PHP_PORT:-8221}"
CS_PORT="${TOWER_USER_PROFILE_COMPARE_CS_PORT:-8222}"
PHP_LEGACY_PORT="${TOWER_USER_PROFILE_COMPARE_PHP_LEGACY_PORT:-8223}"
CS_LEGACY_PORT="${TOWER_USER_PROFILE_COMPARE_CS_LEGACY_PORT:-8224}"
HOST="127.0.0.1"
REPOSITORY="front"
USER_NAME="profile-user"
USER_PASSWORD="profile-user-password"
USER_DISPLAY="Profile User"
BIO="Hello from the profile smoke."
NEW_BIO="The bio was changed."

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

# compare <name> <field path>
compare() {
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
TOWER_SEED=1 \
    php -S "${HOST}:${PHP_PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${OUT}/php-server.log" 2>&1 &
PHP_PID=$!

TOWER_DATABASE_PATH="${CS_DB}" \
TOWER_BOOTSTRAP_CONFIG="${CS_CONFIG}" \
TOWER_SEED=1 \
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

API="/${REPOSITORY}.mewmew/api/v1"

note "== 1. the shape of the columns of the accounts =="
COLUMNS_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
rows = connection.execute("PRAGMA table_info('front_accounts')").fetchall()
connection.close()
for row in rows:
    name, kind, notnull, default = row[1], row[2], row[3], row[4]
    # The default of a column is compared as its value: an absent default and an empty one are
    # the same default.
    print("|".join([name, kind, str(notnull), "" if default is None else str(default)]))
PYTHON
}
report "the columns of the accounts are the same" \
    "$(COLUMNS_OF "${PHP_DB}")" "$(COLUMNS_OF "${CS_DB}")"

PROFILE_COLUMNS_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
columns = {row[1] for row in connection.execute("PRAGMA table_info('front_accounts')")}
connection.close()
print(",".join(name for name in ("bio", "icon_id", "locale", "created_at") if name in columns))
PYTHON
}
report "the profile columns of the accounts are the same" \
    "$(PROFILE_COLUMNS_OF "${PHP_DB}")" "$(PROFILE_COLUMNS_OF "${CS_DB}")"
note ""

note "== 1b. the migration of a database of the old shape =="
# A database of the old shape, with one row that predates the profile columns, is made on both
# sides. The tower of the old shape is started on it, and the migration of the database runs on
# the way: the columns are added, and the rows keep their values.
PHP_LEGACY_DB="${OUT}/php/tower-legacy.sqlite"
CS_LEGACY_DB="${OUT}/cs/tower-legacy.sqlite"
rm -f "${PHP_LEGACY_DB}" "${CS_LEGACY_DB}"
for legacy in "${PHP_LEGACY_DB}" "${CS_LEGACY_DB}"; do
    python3 - "${legacy}" <<'PYTHON'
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
done

TOWER_DATABASE_PATH="${PHP_LEGACY_DB}" \
TOWER_BOOTSTRAP_CONFIG="${PHP_CONFIG}" \
    php -S "${HOST}:${PHP_LEGACY_PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${OUT}/php-legacy.log" 2>&1 &
PHP_LEGACY_PID=$!
# The kernel of the PHP tower is built on the first request, and the migration of the database
# runs on the way.
attempt=0
until curl -s -o /dev/null "http://${HOST}:${PHP_LEGACY_PORT}/${REPOSITORY}.mewmew"; do
    attempt=$((attempt + 1))
    if [ "${attempt}" -ge 50 ]; then
        note "the PHP tower did not come up on the database of the old shape:"
        cat "${OUT}/php-legacy.log"
        exit 2
    fi
    sleep 0.2
done
kill "${PHP_LEGACY_PID}" 2>/dev/null || true
wait "${PHP_LEGACY_PID}" 2>/dev/null || true

TOWER_DATABASE_PATH="${CS_LEGACY_DB}" \
TOWER_BOOTSTRAP_CONFIG="${CS_CONFIG}" \
    zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
        DOTNET_CLI_UI_LANGUAGE=en-US exec dotnet '${CS_DLL}' --port ${CS_LEGACY_PORT}" \
    > "${OUT}/cs-legacy.log" 2>&1 &
CS_LEGACY_PID=$!
# The kernel of the C# tower is built on the start of the host, and the migration of the
# database runs on the way.
attempt=0
until curl -s -o /dev/null "http://${HOST}:${CS_LEGACY_PORT}/${REPOSITORY}.mewmew"; do
    attempt=$((attempt + 1))
    if [ "${attempt}" -ge 100 ]; then
        note "the C# tower did not come up on the database of the old shape:"
        cat "${OUT}/cs-legacy.log"
        exit 2
    fi
    sleep 0.2
done
kill "${CS_LEGACY_PID}" 2>/dev/null || true
wait "${CS_LEGACY_PID}" 2>/dev/null || true

report "the migrated database carries the same profile columns" \
    "$(PROFILE_COLUMNS_OF "${PHP_LEGACY_DB}")" "$(PROFILE_COLUMNS_OF "${CS_LEGACY_DB}")"

LEGACY_ROW_OF() {
    python3 - "$1" <<'PYTHON'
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
}
report "the migrated row keeps the same values" \
    "$(LEGACY_ROW_OF "${PHP_LEGACY_DB}")" "$(LEGACY_ROW_OF "${CS_LEGACY_DB}")"
note ""

note "== 2. the registration of a user with a bio =="
REGISTER_BODY="{\"user_name\":\"${USER_NAME}\",\"password\":\"${USER_PASSWORD}\",\"display_name\":\"${USER_DISPLAY}\",\"bio\":\"${BIO}\"}"
for side in php cs; do
    ask "${side}" "${OUT}/${side}" POST "${API}/users" "${REGISTER_BODY}" "token-boss"
done
compare_status "status code of the registration with a bio"
compare "the registration carries the status" status
compare "the registration carries the user id" user_id
compare "the registration carries the user name" user_name
compare "the registration carries the role" role
compare "the registration carries the display name" display_name
note ""

note "== 3. the detail of the user =="
for side in php cs; do
    ask "${side}" "${OUT}/${side}" GET "${API}/users/${USER_NAME}" "" "token-boss"
done
compare_status "status code of the detail"
compare "the detail carries the status" status
SUMMARY_FIELDS="user_id user_name display_name role domain_ids has_actors stage bio"
for member in ${SUMMARY_FIELDS}; do
    compare "the detail carries ${member}" "${member}"
done
note ""

note "== 4. the row of the user in the database =="
ROW_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT user_name, display_name, role, domain_ids, stage, bio, icon_id, locale FROM front_accounts"
    " WHERE user_name = ?", ("profile-user",)
).fetchone()
if row is None:
    print("")
    raise SystemExit(0)
print("|".join("" if value is None else str(value) for value in row))
PYTHON
}
report "the row of the user is the same" "$(ROW_OF "${PHP_DB}")" "$(ROW_OF "${CS_DB}")"

# The registration time is compared for its shape and not for its value: it is the clock of the
# run, and it differs between two runs of the same tower.
CREATED_AT_SHAPE_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT created_at FROM front_accounts WHERE user_name = ?", ("profile-user",)
).fetchone()
connection.close()
if row is None or row[0] is None:
    print("absent")
elif len(row[0]) == 20 and row[0][4] == "-" and row[0][10] == "T" and row[0][19] == "Z":
    print("an instant")
else:
    print("something else")
PYTHON
}
report "the registration time of the user has the same shape" \
    "$(CREATED_AT_SHAPE_OF "${PHP_DB}")" "$(CREATED_AT_SHAPE_OF "${CS_DB}")"
note ""

note "== 5. the sign in of the user on the front =="
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/signin.headers" -o "${OUT}/${side}/signin.html" -X POST \
        "${base}/${REPOSITORY}.mewmew/login" \
        -H "Content-Type: application/x-www-form-urlencoded" \
        --data "user_name=${USER_NAME}&password=${USER_PASSWORD}"
done
report "status code of the sign in" \
    "$(status_of "${OUT}/php/signin.headers")" "$(status_of "${OUT}/cs/signin.headers")"

SESSION_OF() {
    awk '/^Set-Cookie:/ {
        sub(/^Set-Cookie: mewmew_front_session=/, "");
        sub(/;.*/, "");
        gsub(/\r/, "");
        print;
        exit;
    }' "$1"
}
PHP_SESSION="$(SESSION_OF "${OUT}/php/signin.headers")"
CS_SESSION="$(SESSION_OF "${OUT}/cs/signin.headers")"
report "the sign in carries a session cookie" \
    "$([ -n "${PHP_SESSION}" ] && echo yes || echo no)" \
    "$([ -n "${CS_SESSION}" ] && echo yes || echo no)"
note ""

note "== 6. the own page of the user =="
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/me.headers" -o "${OUT}/${side}/me.html" \
        -H "Cookie: mewmew_front_session=$(SESSION_OF "${OUT}/${side}/signin.headers")" \
        "${base}/${REPOSITORY}.mewmew/me"
done
report "status code of the own page" \
    "$(status_of "${OUT}/php/me.headers")" "$(status_of "${OUT}/cs/me.headers")"

BIO_ROW_OF() {
    # The row of the bio of the own page: the line that carries the data-meta="bio" marker.
    grep -o 'data-meta="bio"[^<]*<[^>]*>[^<]*' "$1" | head -n 1
}
report "the own page carries the same row of the bio" \
    "$(BIO_ROW_OF "${OUT}/php/me.html")" "$(BIO_ROW_OF "${OUT}/cs/me.html")"

BIO_VALUE_OF() {
    # The value of the bio of the own page: the text of the span of the value.
    grep -A 2 'data-meta="bio"' "$1" | grep -o 'meta-value">[^<]*' | head -n 1 | sed 's/^meta-value">//'
}
report "the own page carries the same bio" \
    "$(BIO_VALUE_OF "${OUT}/php/me.html")" "$(BIO_VALUE_OF "${OUT}/cs/me.html")"

# The locale is a column only: it is never drawn on the page (the auditor ruling of the
# instruction).
LOCALE_DRAWN() {
    if grep -q 'data-meta="locale"' "$1"; then echo yes; else echo no; fi
}
report "the own page draws no locale" \
    "$(LOCALE_DRAWN "${OUT}/php/me.html")" "$(LOCALE_DRAWN "${OUT}/cs/me.html")"
note ""

note "== 7. the change of the bio by the user itself =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/${USER_NAME}" \
            "{\"bio\":\"${NEW_BIO}\"}" "${PHP_SESSION}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/${USER_NAME}" \
            "{\"bio\":\"${NEW_BIO}\"}" "${CS_SESSION}"
    fi
done
compare_status "status code of the change of the bio"
compare "the change carries the status" status
for member in ${SUMMARY_FIELDS}; do
    compare "the change carries ${member}" "${member}"
done
note ""

note "== 8. the own page after the change =="
for side in php cs; do
    base="$(base_of "${side}")"
    curl -s -D "${OUT}/${side}/me-again.headers" -o "${OUT}/${side}/me-again.html" \
        -H "Cookie: mewmew_front_session=$(SESSION_OF "${OUT}/${side}/signin.headers")" \
        "${base}/${REPOSITORY}.mewmew/me"
done
report "status code of the own page after the change" \
    "$(status_of "${OUT}/php/me-again.headers")" "$(status_of "${OUT}/cs/me-again.headers")"
report "the own page carries the same new bio" \
    "$(BIO_VALUE_OF "${OUT}/php/me-again.html")" "$(BIO_VALUE_OF "${OUT}/cs/me-again.html")"

OLD_BIO_DRAWN() {
    if grep -q -- "${BIO}" "$1"; then echo yes; else echo no; fi
}
report "the own page draws no old bio" \
    "$(OLD_BIO_DRAWN "${OUT}/php/me-again.html")" "$(OLD_BIO_DRAWN "${OUT}/cs/me-again.html")"
note ""

note "== 9. a bio over 500 characters is refused =="
LONG_BIO="$(python3 -c 'print("a" * 501)')"
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            "{\"user_name\":\"long-bio-user\",\"password\":\"long-bio-password\",\"bio\":\"${LONG_BIO}\"}" \
            "token-boss"
    else
        ask "${side}" "${OUT}/${side}" POST "${API}/users" \
            "{\"user_name\":\"long-bio-user\",\"password\":\"long-bio-password\",\"bio\":\"${LONG_BIO}\"}" \
            "token-boss"
    fi
done
compare_status "status code of the registration with a long bio"
compare "the reason of the registration with a long bio" code
compare "the detail of the registration with a long bio" detail

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/${USER_NAME}" \
            "{\"bio\":\"${LONG_BIO}\"}" "${PHP_SESSION}"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/${USER_NAME}" \
            "{\"bio\":\"${LONG_BIO}\"}" "${CS_SESSION}"
    fi
done
compare_status "status code of the change with a long bio"
compare "the reason of the change with a long bio" code
compare "the detail of the change with a long bio" detail

# The bio is left alone after the refusal.
for side in php cs; do
    ask "${side}" "${OUT}/${side}" GET "${API}/users/${USER_NAME}" "" "token-boss"
done
compare "the bio is left alone after the refusal" bio
note ""

note "== 10. the registration time is write once =="
# A change of a user that does not name the registration time leaves it alone, and a change that
# names it does not write it either: the registration time is the time of the registration.
# The value itself is the clock of the run, so it is compared inside one side and not across the
# two sides.
CREATED_AT_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT created_at FROM front_accounts WHERE user_name = ?", ("profile-user",)
).fetchone()
connection.close()
print("" if row is None or row[0] is None else str(row[0]))
PYTHON
}
PHP_BEFORE="$(CREATED_AT_OF "${PHP_DB}")"
CS_BEFORE="$(CREATED_AT_OF "${CS_DB}")"

for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/${USER_NAME}" \
            '{"display_name":"Renamed"}' "token-boss"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/${USER_NAME}" \
            '{"display_name":"Renamed"}' "token-boss"
    fi
done
compare_status "status code of the change of the display name"
report "the registration time of the user is not changed by the change of the display name" \
    "$([ "${PHP_BEFORE}" = "$(CREATED_AT_OF "${PHP_DB}")" ] && echo unchanged || echo changed)" \
    "$([ "${CS_BEFORE}" = "$(CREATED_AT_OF "${CS_DB}")" ] && echo unchanged || echo changed)"

# The registration time is write once even when a change names it: the column of the update
# leaves it alone.
for side in php cs; do
    if [ "${side}" = "php" ]; then
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/${USER_NAME}" \
            '{"created_at":"1999-01-01T00:00:00Z"}' "token-boss"
    else
        ask "${side}" "${OUT}/${side}" PATCH "${API}/users/${USER_NAME}" \
            '{"created_at":"1999-01-01T00:00:00Z"}' "token-boss"
    fi
done
compare_status "status code of the change that names the registration time"
report "the registration time is write once" \
    "$([ "${PHP_BEFORE}" = "$(CREATED_AT_OF "${PHP_DB}")" ] && echo unchanged || echo changed)" \
    "$([ "${CS_BEFORE}" = "$(CREATED_AT_OF "${CS_DB}")" ] && echo unchanged || echo changed)"
note ""

note "== 11. the rows of the accounts in the database =="
ACCOUNTS_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
rows = connection.execute(
    "SELECT user_name, role, display_name, domain_ids, stage, bio, icon_id, locale FROM front_accounts"
    " ORDER BY user_name"
).fetchall()
for row in rows:
    print("|".join("" if value is None else str(value) for value in row))
PYTHON
}
report "the rows of the accounts are the same" \
    "$(ACCOUNTS_OF "${PHP_DB}")" "$(ACCOUNTS_OF "${CS_DB}")"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "the PHP tower and the C# tower answer the same"
    exit 0
fi
note "${FAILURES} difference(s) found"
exit 1
