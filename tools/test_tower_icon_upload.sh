#!/usr/bin/env bash
#
# The smoke test of the upload and of the delivery of the icons (TOWER-M2-4B).
#
# The test walks the acceptance items of the instruction:
#
#   1. a PNG of at most 512 KiB is accepted by the API plane
#      (POST /api/v1/users/{user_name}/icon) and by the front plane (POST /me/icon), and the
#      answer carries an icon id of 16 hex digits,
#   2. a file of more than 512 KiB, a file that is not an image, a GIF and an SVG are refused
#      with the reason invalid_icon, and so is a PNG of more than 512 by 512 pixels,
#   3. the icon is delivered by GET /assets/icon/{icon_id}: the bytes are the bytes that were
#      uploaded, the media type is the one of the format, the cache is a day and the ETag is
#      there. The delivery needs no authentication at all,
#   4. an icon id of a wrong shape and an icon id of a right shape that the tower does not hold
#      are both a 404,
#   5. the upload leaves exactly one file under data/icons/ and puts the 16 hex digits of the
#      identification into front_accounts.icon_id. The table of the accounts holds no path,
#   6. the header of the front carries the image of the icon when the viewer has one, and the
#      letter of the viewer is not drawn beside it.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_tower_icon_upload.sh
#

set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/icon-upload-test"
PORT="${TOWER_ICON_UPLOAD_PORT:-8219}"
HOST="127.0.0.1"
REPOSITORY="front"
USER_NAME="icon-user"
USER_PASSWORD="icon-user-password"
USER_DISPLAY="Icon User"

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
        printf 'PASS  %-58s %s\n' "${name}" "${observed}"
    else
        printf 'FAIL  %-58s expected %s, observed %s\n' "${name}" "${expected}" "${observed}"
        FAILURES=$((FAILURES + 1))
    fi
}

matches() {
    # matches <name> <expected regex> <observed>
    local name="$1"
    local expected="$2"
    local observed="$3"
    if printf '%s' "${observed}" | grep -Eq -- "${expected}"; then
        printf 'PASS  %-58s %s\n' "${name}" "${observed}"
    else
        printf 'FAIL  %-58s expected a match of %s, observed %s\n' "${name}" "${expected}" "${observed}"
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

header_of() {
    # header_of <headers file> <name> — the value of a header of an answer.
    awk -v wanted="$2" 'BEGIN {IGNORECASE=1} {
        name = $0
        sub(/:.*/, "", name)
        gsub(/\r/, "", name)
        if (tolower(name) == tolower(wanted)) {
            value = $0
            sub(/^[^:]*:[[:space:]]*/, "", value)
            gsub(/\r/, "", value)
            print value
            exit;
        }
    }' "$1"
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

account_column() {
    # account_column <database> <column> — the value of a column of the row of the user.
    python3 - "$1" "$2" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
row = connection.execute(
    "SELECT " + sys.argv[2] + " FROM front_accounts WHERE user_name = 'icon-user'"
).fetchone()
connection.close()
print("" if row is None or row[0] is None else str(row[0]))
PYTHON
}

account_columns() {
    # account_columns <database> — the names of the columns of the table of the accounts.
    python3 - "$1" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
columns = [row[1] for row in connection.execute("PRAGMA table_info('front_accounts')")]
connection.close()
print(",".join(columns))
PYTHON
}

note "== 0. the test images =="
python3 - "${OUT}" <<'PYTHON'
import os
import struct
import sys
import zlib

out = sys.argv[1]


def chunk(kind, payload):
    body = kind + payload
    return struct.pack(">I", len(payload)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)


def png(width, height, path):
    header = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    raw = b""
    for _ in range(height):
        raw += b"\x00" + bytes([255, 0, 0] * width)
    data = (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", header)
        + chunk(b"IDAT", zlib.compress(raw))
        + chunk(b"IEND", b"")
    )
    with open(path, "wb") as handle:
        handle.write(data)
    return data


small = png(2, 2, os.path.join(out, "icon.png"))
png(600, 600, os.path.join(out, "too-wide.png"))
png(512, 512, os.path.join(out, "edge.png"))

# A valid PNG that is more than 512 KiB: the size rule must refuse it before the format rule.
with open(os.path.join(out, "too-big.png"), "wb") as handle:
    handle.write(small + b"\x00" * (524289 - len(small)))

# A GIF, an SVG and a file that is not an image at all.
with open(os.path.join(out, "icon.gif"), "wb") as handle:
    handle.write(b"GIF89a" + b"\x00" * 64)
with open(os.path.join(out, "icon.svg"), "wb") as handle:
    handle.write(b'<svg xmlns="http://www.w3.org/2000/svg"></svg>')
with open(os.path.join(out, "icon.bin"), "wb") as handle:
    handle.write(b"this is not an image at all")

print("the test images are ready")
PYTHON
note ""

note "== 1. the tower comes up =="
TOWER_DATABASE_PATH="${DB}" TOWER_SEED=1 \
    php -S "${HOST}:${PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${OUT}/server.log" 2>&1 &
SERVER_PID=$!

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

BASE="http://${HOST}:${PORT}"
API="${BASE}/${REPOSITORY}.mewmew/api/v1"

# The boss registers the user of the test.
curl -s -D "${OUT}/register.headers" -o "${OUT}/register.json" -X POST "${API}/users" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data "{\"user_name\":\"${USER_NAME}\",\"password\":\"${USER_PASSWORD}\",\"display_name\":\"${USER_DISPLAY}\"}"
check "status of the registration" "200" "$(status "${OUT}/register.headers")"

# The user signs in on the front.
curl -s -D "${OUT}/signin.headers" -o "${OUT}/signin.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${USER_NAME}&password=${USER_PASSWORD}"
check "status of the sign in" "302" "$(status "${OUT}/signin.headers")"
USER_TOKEN="$(session_token "${OUT}/signin.headers")"
check "the token of the session was read" "yes" \
    "$([ -n "${USER_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 2. the upload of a PNG by the API plane =="
curl -s -D "${OUT}/upload.headers" -o "${OUT}/upload.json" -X POST \
    "${API}/users/${USER_NAME}/icon" \
    -H "Authorization: Bearer ${USER_TOKEN}" \
    -F "icon=@${OUT}/icon.png"
check "status of the upload" "200" "$(status "${OUT}/upload.headers")"
check "the answer carries the status" "ok" "$(json "${OUT}/upload.json" status)"

ICON_ID="$(json "${OUT}/upload.json" icon_id)"
matches "the icon id is 16 hex digits" '^[0-9a-f]{16}$' "${ICON_ID}"
note ""

note "== 3. the upload of a PNG by the front plane =="
curl -s -D "${OUT}/upload-front.headers" -o "${OUT}/upload-front.json" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/me/icon" \
    -H "Cookie: mewmew_front_session=${USER_TOKEN}" \
    -F "icon=@${OUT}/icon.png"
check "status of the upload of the front plane" "200" "$(status "${OUT}/upload-front.headers")"
check "the front plane gives the same icon id" "${ICON_ID}" "$(json "${OUT}/upload-front.json" icon_id)"

# The upload of the front plane needs a session.
curl -s -D "${OUT}/upload-anon.headers" -o "${OUT}/upload-anon.json" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/me/icon" \
    -F "icon=@${OUT}/icon.png"
check "status of the upload without a session" "401" "$(status "${OUT}/upload-anon.headers")"
note ""

note "== 4. the refusals =="
for candidate in too-big.png icon.gif icon.svg icon.bin too-wide.png; do
    curl -s -D "${OUT}/bad.headers" -o "${OUT}/bad.json" -X POST \
        "${API}/users/${USER_NAME}/icon" \
        -H "Authorization: Bearer ${USER_TOKEN}" \
        -F "icon=@${OUT}/${candidate}"
    check "status of the upload of ${candidate}" "400" "$(status "${OUT}/bad.headers")"
    check "the reason of the upload of ${candidate}" "invalid_icon" "$(json "${OUT}/bad.json" code)"
done
note ""

note "== 5. the delivery of the icon =="
curl -s -D "${OUT}/icon.headers" -o "${OUT}/icon.out" "${BASE}/${REPOSITORY}.mewmew/assets/icon/${ICON_ID}"
check "status of the delivery" "200" "$(status "${OUT}/icon.headers")"
check "the media type of the delivery" "image/png" "$(header_of "${OUT}/icon.headers" content-type)"
check "the cache of the delivery" "public, max-age=86400" "$(header_of "${OUT}/icon.headers" cache-control)"

ETAG="$(header_of "${OUT}/icon.headers" etag)"
matches "the ETag of the delivery is a sha256" '^[0-9a-f]{64}$' "$(printf '%s' "${ETAG}" | tr -d '"')"

if cmp -s "${OUT}/icon.png" "${OUT}/icon.out"; then
    printf 'PASS  %-58s the bytes are the bytes that were uploaded\n' "the bytes of the delivery"
else
    printf 'FAIL  %-58s the bytes differ\n' "the bytes of the delivery"
    FAILURES=$((FAILURES + 1))
fi

# The delivery needs no authentication at all.
curl -s -D "${OUT}/icon-anon.headers" -o /dev/null \
    "${BASE}/${REPOSITORY}.mewmew/assets/icon/${ICON_ID}"
check "status of the delivery without a credential" "200" "$(status "${OUT}/icon-anon.headers")"
note ""

note "== 6. the refusals of the delivery =="
curl -s -D "${OUT}/icon-bad.headers" -o /dev/null \
    "${BASE}/${REPOSITORY}.mewmew/assets/icon/ZZZZ"
check "status of an icon id of a wrong shape" "404" "$(status "${OUT}/icon-bad.headers")"

curl -s -D "${OUT}/icon-missing.headers" -o /dev/null \
    "${BASE}/${REPOSITORY}.mewmew/assets/icon/0123456789abcdef"
check "status of an icon id the tower does not hold" "404" "$(status "${OUT}/icon-missing.headers")"
note ""

note "== 7. the file of the icon and the row of the account =="
check "the icon id of the row of the account" "${ICON_ID}" "$(account_column "${DB}" icon_id)"
check "the account table holds no path column" "" \
    "$(account_columns "${DB}" | tr ',' '\n' | grep -E 'icon_path|icon_file|path' || true)"

# The icon of the tower lives under data/icons/, and the file name is the icon id itself.
ICON_DIRECTORY="${REPOSITORY_ROOT}/data/icons"
FILE_COUNT="$(find "${ICON_DIRECTORY}" -type f 2>/dev/null | wc -l | tr -d ' ')"
check "the number of the files under data/icons" "1" "${FILE_COUNT}"
if [ -f "${ICON_DIRECTORY}/${ICON_ID}.png" ]; then
    printf 'PASS  %-58s %s\n' "the file of the icon" "data/icons/${ICON_ID}.png"
else
    printf 'FAIL  %-58s data/icons/%s.png is missing\n' "the file of the icon" "${ICON_ID}"
    FAILURES=$((FAILURES + 1))
fi
note ""

note "== 8. the header of the front =="
curl -s -D "${OUT}/top.headers" -o "${OUT}/top.html" \
    -H "Cookie: mewmew_front_session=${USER_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew"
check "status of the top page" "200" "$(status "${OUT}/top.headers")"
contains "the header carries the image of the icon" 'class="header-avatar-image"' "${OUT}/top.html"
absent "the header carries no letter beside the image" 'class="header-avatar-letter"' "${OUT}/top.html"

# A viewer without an icon keeps the letter of the avatar.
curl -s -D "${OUT}/signin-boss.headers" -o /dev/null -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=boss&password=tower-boss"
BOSS_TOKEN="$(session_token "${OUT}/signin-boss.headers")"
curl -s -o "${OUT}/top-boss.html" \
    -H "Cookie: mewmew_front_session=${BOSS_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew"
contains "the header of a viewer without an icon carries the letter" 'class="header-avatar-letter"' "${OUT}/top-boss.html"
absent "the header of a viewer without an icon carries no image" 'class="header-avatar-image"' "${OUT}/top-boss.html"

# The themes carry the rule of the image.
THEME_COUNT=0
THEME_WITH_RULE=0
for theme in "${REPOSITORY_ROOT}"/src/TowerPhp/Presentation/Front/Themes/*.css; do
    THEME_COUNT=$((THEME_COUNT + 1))
    if grep -q -- '.header-avatar-image' "${theme}"; then
        THEME_WITH_RULE=$((THEME_WITH_RULE + 1))
    fi
done
check "the number of the themes" "7" "${THEME_COUNT}"
check "the number of the themes that style the image" "7" "${THEME_WITH_RULE}"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
