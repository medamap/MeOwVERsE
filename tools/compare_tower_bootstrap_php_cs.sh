#!/usr/bin/env bash
#
# The comparison of the PHP tower and of the C# tower on the operations of the bootstrap
# (TOWER-M2-6A).
#
# The script boots the two towers side by side — the PHP one with `php -S` on one port, the C#
# one with the host of the tower on another — and it sends the same bootstrap requests to both.
# It compares the status codes and the load bearing fields of the answers, and it reports every
# difference it finds.
#
# The load bearing fields are the ones the design fixes (TOWER-M2 design 3.2):
#
#   - the status of the bootstrap: bootstrap_available and administrator_registered,
#   - the outcome of a registration: the user id, the user name, the role, the display name and
#     the fact that the bootstrap was consumed,
#   - the reason code of a refusal, and the detail that goes with it,
#   - the state of the tower in the database: the row of the administrator and the row of the
#     state of the bootstrap.
#
# The session token and the instants are NOT compared: they are random and they are the clock
# of the run, so they differ between two runs of the same tower.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/compare_tower_bootstrap_php_cs.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/bootstrap-compare"
PHP_PORT="${TOWER_BOOTSTRAP_COMPARE_PHP_PORT:-8195}"
CS_PORT="${TOWER_BOOTSTRAP_COMPARE_CS_PORT:-8196}"
HOST="127.0.0.1"
REPOSITORY="boot"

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

# The two towers answer on two ports, and they are driven with the same requests.
php_base() { printf 'http://%s:%s' "${HOST}" "${PHP_PORT}"; }
cs_base() { printf 'http://%s:%s' "${HOST}" "${CS_PORT}"; }

# ask <side> <out dir> <method> <path> <body> — sends one request and writes the status and
# the body into the directory of the side.
ask() {
    local side="$1"
    local dir="$2"
    local method="$3"
    local path="$4"
    local body="${5:-}"
    local base
    if [ "${side}" = "php" ]; then
        base="$(php_base)"
    else
        base="$(cs_base)"
    fi
    if [ -n "${body}" ]; then
        curl -s -D "${dir}/headers" -o "${dir}/body.json" -X "${method}" "${base}${path}" \
            -H "Content-Type: application/json" --data "${body}"
    else
        curl -s -D "${dir}/headers" -o "${dir}/body.json" -X "${method}" "${base}${path}"
    fi
}

# field <dir> <name> — reads a load bearing field out of the body of the answer.
field() {
    json "$1/body.json" "$2"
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
rm -f "${PHP_CONFIG}" "${CS_CONFIG}"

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
    if [ "${side}" = "php" ]; then
        base="$(php_base)"
    else
        base="$(cs_base)"
    fi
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

# The configuration file of the bootstrap is written for both towers. The credential is the
# same on both sides, so that the two towers answer the same requests.
write_config() {
    printf '%s\n' \
        'bootstrap_user = boss' \
        'bootstrap_password = boss' \
        "bootstrap_enabled = $1" > "$2"
}
write_config true "${PHP_CONFIG}"
write_config true "${CS_CONFIG}"
note ""

BODY='{"bootstrap_user":"boss","bootstrap_password":"boss","user_name":"boss-admin","password":"boss-admin-password","display_name":"Boss Admin"}'
WRONG='{"bootstrap_user":"boss","bootstrap_password":"wrong","user_name":"boss-admin","password":"boss-admin-password","display_name":"Boss Admin"}'
BAD_USER='{"bootstrap_user":"boss","bootstrap_password":"boss","user_name":"A","password":"boss-admin-password","display_name":"Boss Admin"}'
BAD_PASSWORD='{"bootstrap_user":"boss","bootstrap_password":"boss","user_name":"boss-admin","password":"short","display_name":"Boss Admin"}'

note "== 0. the screens of the initialization =="
# The screens are compared through their markers, not through their markup: the two fronts do
# not share a theme, so the markup of the document is not the same. What has to be the same is
# what the screen says: the heading, the three steps, the API call, the notice, and the absence
# of a registration form.
screen_marker() {
    # screen_marker <file> <marker> — counts the lines that hold the marker.
    grep -c -- "$2" "$1" 2>/dev/null || true
}
for side in php cs; do
    if [ "${side}" = "php" ]; then
        base="$(php_base)"
    else
        base="$(cs_base)"
    fi
    curl -s -D "${OUT}/${side}/guidance.headers" -o "${OUT}/${side}/guidance.html" \
        "${base}/${REPOSITORY}.mewmew"
done
report "the guidance screen answers 200 on both towers" \
    "$(status_of "${OUT}/php/guidance.headers")" "$(status_of "${OUT}/cs/guidance.headers")"
for marker in "タワーの初期化" "ウェブルートの外に置き" "api/v1/bootstrap/register" \
    "管理画面から他の利用者を登録" "curl -X POST" "初期資格情報は最初の管理者が登録された瞬間に失効します"; do
    report "the guidance screen holds: ${marker}" \
        "$(screen_marker "${OUT}/php/guidance.html" "${marker}")" \
        "$(screen_marker "${OUT}/cs/guidance.html" "${marker}")"
done
report "the guidance screen holds three numbered steps on both towers" \
    "$(grep -c '<li>' "${OUT}/php/guidance.html" || true)" \
    "$(grep -c '<li>' "${OUT}/cs/guidance.html" || true)"
report "the guidance screen holds no registration form on both towers" \
    "$(grep -c '<input' "${OUT}/php/guidance.html" || true)" \
    "$(grep -c '<input' "${OUT}/cs/guidance.html" || true)"

# The screen of the tower that holds no configuration file.
write_config false "${PHP_CONFIG}"
write_config false "${CS_CONFIG}"
for side in php cs; do
    if [ "${side}" = "php" ]; then
        base="$(php_base)"
    else
        base="$(cs_base)"
    fi
    curl -s -D "${OUT}/${side}/disabled.headers" -o "${OUT}/${side}/disabled.html" \
        "${base}/${REPOSITORY}.mewmew"
done
report "the disabled screen answers 200 on both towers" \
    "$(status_of "${OUT}/php/disabled.headers")" "$(status_of "${OUT}/cs/disabled.headers")"
report "the disabled screen holds the disabled notice" \
    "$(screen_marker "${OUT}/php/disabled.html" "初期資格情報は無効です")" \
    "$(screen_marker "${OUT}/cs/disabled.html" "初期資格情報は無効です")"

# The credential is turned on again for the rest of the walk.
write_config true "${PHP_CONFIG}"
write_config true "${CS_CONFIG}"
note ""

note "== 1. the status of the bootstrap, before the registration =="
for side in php cs; do
    ask "${side}" "${OUT}/${side}" GET "/${REPOSITORY}.mewmew/api/v1/bootstrap/status"
done
report "status code of the status operation" \
    "$(status_of "${OUT}/php/headers")" "$(status_of "${OUT}/cs/headers")"
report "the status carries ok" \
    "$(field "${OUT}/php" status)" "$(field "${OUT}/cs" status)"
report "bootstrap_available before the registration" \
    "$(field "${OUT}/php" bootstrap_available)" "$(field "${OUT}/cs" bootstrap_available)"
report "administrator_registered before the registration" \
    "$(field "${OUT}/php" administrator_registered)" "$(field "${OUT}/cs" administrator_registered)"
note ""

note "== 2. the registration of the first administrator =="
for side in php cs; do
    ask "${side}" "${OUT}/${side}" POST "/${REPOSITORY}.mewmew/api/v1/bootstrap/register" "${BODY}"
done
report "status code of the registration" \
    "$(status_of "${OUT}/php/headers")" "$(status_of "${OUT}/cs/headers")"
report "the registration carries ok" \
    "$(field "${OUT}/php" status)" "$(field "${OUT}/cs" status)"
report "the registration carries the user id" \
    "$(field "${OUT}/php" user_id)" "$(field "${OUT}/cs" user_id)"
report "the registration carries the user name" \
    "$(field "${OUT}/php" user_name)" "$(field "${OUT}/cs" user_name)"
report "the registration carries the role" \
    "$(field "${OUT}/php" role)" "$(field "${OUT}/cs" role)"
report "the registration carries the display name" \
    "$(field "${OUT}/php" display_name)" "$(field "${OUT}/cs" display_name)"
report "the registration carries the consumed bootstrap" \
    "$(field "${OUT}/php" bootstrap_consumed)" "$(field "${OUT}/cs" bootstrap_consumed)"
PHP_TOKEN="$(field "${OUT}/php" session_token)"
CS_TOKEN="$(field "${OUT}/cs" session_token)"
report "the registration carries a session token" \
    "$([ -n "${PHP_TOKEN}" ] && echo yes || echo no)" \
    "$([ -n "${CS_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 3. the row of the administrator in the database =="
ROLE_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT role FROM front_accounts WHERE user_name = ?", ("boss-admin",)
).fetchone()
print(row[0] if row is not None else "")
PYTHON
}
report "the row of the administrator has the role boss" \
    "$(ROLE_OF "${PHP_DB}")" "$(ROLE_OF "${CS_DB}")"
note ""

note "== 4. the same registration a second time =="
for side in php cs; do
    ask "${side}" "${OUT}/${side}" POST "/${REPOSITORY}.mewmew/api/v1/bootstrap/register" "${BODY}"
done
report "status code of the second registration" \
    "$(status_of "${OUT}/php/headers")" "$(status_of "${OUT}/cs/headers")"
report "the reason of the second registration" \
    "$(field "${OUT}/php" code)" "$(field "${OUT}/cs" code)"
report "the detail of the second registration" \
    "$(field "${OUT}/php" detail)" "$(field "${OUT}/cs" detail)"
note ""

note "== booting the two towers of the shape walk =="
# A second pair of towers is booted, so that the shape of the request and the wrong credential
# are checked on a tower that holds no administrator yet.
SHAPE_OUT="${OUT}/shape"
mkdir -p "${SHAPE_OUT}/php" "${SHAPE_OUT}/cs"
SHAPE_PHP_PORT=$((PHP_PORT + 10))
SHAPE_CS_PORT=$((CS_PORT + 10))
SHAPE_PHP_PID=""
SHAPE_CS_PID=""

shape_cleanup() {
    for pid in "${SHAPE_PHP_PID:-}" "${SHAPE_CS_PID:-}"; do
        if [ -n "${pid}" ]; then
            kill "${pid}" 2>/dev/null || true
            wait "${pid}" 2>/dev/null || true
        fi
    done
}
trap 'cleanup; shape_cleanup' EXIT

write_config true "${SHAPE_OUT}/php/tower-bootstrap.ini"
write_config true "${SHAPE_OUT}/cs/tower-bootstrap.ini"

TOWER_DATABASE_PATH="${SHAPE_OUT}/php/tower.sqlite" \
TOWER_BOOTSTRAP_CONFIG="${SHAPE_OUT}/php/tower-bootstrap.ini" \
    php -S "${HOST}:${SHAPE_PHP_PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${SHAPE_OUT}/php-server.log" 2>&1 &
SHAPE_PHP_PID=$!

TOWER_DATABASE_PATH="${SHAPE_OUT}/cs/tower.sqlite" \
TOWER_BOOTSTRAP_CONFIG="${SHAPE_OUT}/cs/tower-bootstrap.ini" \
    zsh -lc "cd '${REPOSITORY_ROOT}' && NUGET_PACKAGES=/tmp/kkt-nuget-pkgs \
        DOTNET_CLI_UI_LANGUAGE=en-US exec dotnet '${CS_DLL}' --port ${SHAPE_CS_PORT}" \
    > "${SHAPE_OUT}/cs-server.log" 2>&1 &
SHAPE_CS_PID=$!

for side in php cs; do
    if [ "${side}" = "php" ]; then
        base="http://${HOST}:${SHAPE_PHP_PORT}"
    else
        base="http://${HOST}:${SHAPE_CS_PORT}"
    fi
    attempt=0
    until curl -s -o /dev/null "${base}/${REPOSITORY}.mewmew"; do
        attempt=$((attempt + 1))
        if [ "${attempt}" -ge 100 ]; then
            note "the ${side} tower of the shape walk did not come up:"
            cat "${SHAPE_OUT}/${side}-server.log"
            exit 2
        fi
        sleep 0.2
    done
    note "the ${side} tower of the shape walk is up"
done
note ""

shape_ask() {
    local side="$1"
    local method="$2"
    local body="$3"
    local base
    if [ "${side}" = "php" ]; then
        base="http://${HOST}:${SHAPE_PHP_PORT}"
    else
        base="http://${HOST}:${SHAPE_CS_PORT}"
    fi
    curl -s -D "${SHAPE_OUT}/${side}/headers" -o "${SHAPE_OUT}/${side}/body.json" \
        -X "${method}" "${base}/${REPOSITORY}.mewmew/api/v1/bootstrap/register" \
        -H "Content-Type: application/json" --data "${body}"
}

shape_field() {
    json "$1/body.json" "$2"
}

note "== 5. the credential is read only when the tower holds no administrator =="
# The wrong credential is refused with the same reason as a missing file: the detail never tells
# which of the three it was (design 3.2.1). The walk runs on the towers of the shape walk,
# because the administrator is decided before the credential is read, and the two towers of the
# main walk hold an administrator already.
for side in php cs; do
    if [ "${side}" = "php" ]; then
        base="http://${HOST}:${SHAPE_PHP_PORT}"
    else
        base="http://${HOST}:${SHAPE_CS_PORT}"
    fi
    curl -s -D "${OUT}/${side}/wrong.headers" -o "${OUT}/${side}/wrong.json" \
        -X POST "${base}/${REPOSITORY}.mewmew/api/v1/bootstrap/register" \
        -H "Content-Type: application/json" --data "${WRONG}"
done
report "status code of the registration with a wrong credential" \
    "$(awk 'NR==1 {print $2}' "${OUT}/php/wrong.headers")" \
    "$(awk 'NR==1 {print $2}' "${OUT}/cs/wrong.headers")"
report "the reason of the registration with a wrong credential" \
    "$(json "${OUT}/php/wrong.json" code)" "$(json "${OUT}/cs/wrong.json" code)"
report "the detail of the registration with a wrong credential" \
    "$(json "${OUT}/php/wrong.json" detail)" "$(json "${OUT}/cs/wrong.json" detail)"
note ""

note "== 6. the shape of the request is checked, when the tower holds no administrator =="
for body_name in bad_user bad_password; do
    case "${body_name}" in
        bad_user) body="${BAD_USER}" ;;
        bad_password) body="${BAD_PASSWORD}" ;;
    esac
    for side in php cs; do
        shape_ask "${side}" POST "${body}"
    done
    report "status code of the registration with a ${body_name}" \
        "$(awk 'NR==1 {print $2}' "${SHAPE_OUT}/php/headers")" \
        "$(awk 'NR==1 {print $2}' "${SHAPE_OUT}/cs/headers")"
    report "the reason of the registration with a ${body_name}" \
        "$(shape_field "${SHAPE_OUT}/php" code)" "$(shape_field "${SHAPE_OUT}/cs" code)"
    report "the detail of the registration with a ${body_name}" \
        "$(shape_field "${SHAPE_OUT}/php" detail)" "$(shape_field "${SHAPE_OUT}/cs" detail)"
done

# The method of the two operations is checked as well.
for side in php cs; do
    shape_ask "${side}" GET ""
done
report "status code of the registration with a GET" \
    "$(awk 'NR==1 {print $2}' "${SHAPE_OUT}/php/headers")" \
    "$(awk 'NR==1 {print $2}' "${SHAPE_OUT}/cs/headers")"
report "the reason of the registration with a GET" \
    "$(shape_field "${SHAPE_OUT}/php" code)" "$(shape_field "${SHAPE_OUT}/cs" code)"
note ""

note "== 7. the administrator is deleted, and then the configuration file =="
python3 - "${PHP_DB}" "${CS_DB}" <<'PYTHON'
import sqlite3
import sys

for path in sys.argv[1:]:
    connection = sqlite3.connect(path)
    connection.execute("DELETE FROM front_accounts WHERE user_name = ?", ("boss-admin",))
    connection.execute("DELETE FROM front_sessions WHERE user_id = ?", ("user:boss-admin",))
    connection.commit()
PYTHON

rm -f "${PHP_CONFIG}" "${CS_CONFIG}"
for side in php cs; do
    ask "${side}" "${OUT}/${side}" POST "/${REPOSITORY}.mewmew/api/v1/bootstrap/register" "${BODY}"
done
report "status code of the registration without the file" \
    "$(status_of "${OUT}/php/headers")" "$(status_of "${OUT}/cs/headers")"
report "the reason of the registration without the file" \
    "$(field "${OUT}/php" code)" "$(field "${OUT}/cs" code)"
report "the detail of the registration without the file" \
    "$(field "${OUT}/php" detail)" "$(field "${OUT}/cs" detail)"
note ""

note "== 8. the configuration file comes back, the credential does not =="
printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = true' > "${PHP_CONFIG}"
printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = true' > "${CS_CONFIG}"
for side in php cs; do
    ask "${side}" "${OUT}/${side}" POST "/${REPOSITORY}.mewmew/api/v1/bootstrap/register" "${BODY}"
done
report "status code of the registration after the deletion" \
    "$(status_of "${OUT}/php/headers")" "$(status_of "${OUT}/cs/headers")"
report "the reason of the registration after the deletion" \
    "$(field "${OUT}/php" code)" "$(field "${OUT}/cs" code)"
report "the detail of the registration after the deletion" \
    "$(field "${OUT}/php" detail)" "$(field "${OUT}/cs" detail)"

STATE_OF() {
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT administrator_registered_at FROM tower_bootstrap_state WHERE id = 1"
).fetchone()
print("set" if row is not None and row[0] is not None else "unset")
PYTHON
}
report "the state of the tower remembers the registration" \
    "$(STATE_OF "${PHP_DB}")" "$(STATE_OF "${CS_DB}")"
note ""

note "== 9. the status of the bootstrap, after the registration =="
for side in php cs; do
    ask "${side}" "${OUT}/${side}" GET "/${REPOSITORY}.mewmew/api/v1/bootstrap/status"
done
report "status code of the status operation" \
    "$(status_of "${OUT}/php/headers")" "$(status_of "${OUT}/cs/headers")"
report "bootstrap_available after the registration" \
    "$(field "${OUT}/php" bootstrap_available)" "$(field "${OUT}/cs" bootstrap_available)"
report "administrator_registered after the registration" \
    "$(field "${OUT}/php" administrator_registered)" "$(field "${OUT}/cs" administrator_registered)"
note ""

note "== 10. the screen of the initialization does not come back =="
for side in php cs; do
    if [ "${side}" = "php" ]; then
        base="$(php_base)"
    else
        base="$(cs_base)"
    fi
    curl -s -D "${OUT}/${side}/front.headers" -o "${OUT}/${side}/front.html" \
        "${base}/${REPOSITORY}.mewmew"
done
report "the front answers 200 after the registration" \
    "$(status_of "${OUT}/php/front.headers")" "$(status_of "${OUT}/cs/front.headers")"
SCREEN_PHP="$(grep -c 'タワーは未初期化です' "${OUT}/php/front.html" || true)"
SCREEN_CS="$(grep -c 'タワーは未初期化です' "${OUT}/cs/front.html" || true)"
report "the screen of the initialization does not come back" \
    "${SCREEN_PHP}" "${SCREEN_CS}"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "the PHP tower and the C# tower answer the same"
    exit 0
fi
note "${FAILURES} difference(s) found"
exit 1
