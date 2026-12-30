#!/usr/bin/env bash
#
# The smoke test of the actor profiles on the front screens (MCT-0063, TOWER-M2-4D).
#
# The test walks the acceptance items of the instruction:
#
#   1. the own page of an owner (/me) lists the actors the owner owns, the item carries the actor
#      id as the main display, the namespace as the secondary one and the complete identity
#      `actor:{namespace}:{actor_id}` in the title attribute,
#   2. the page of another account (/users/{user_name}) by the boss lists the actors of that
#      account, and it does not list the actors of another account,
#   3. the admin page (/admin) by the boss carries the actor section that lists the actors of every
#      user (the ruling U-7 of the auditor, 2026-12-20),
#   4. the own page of an owner does not carry the actors of another owner,
#   5. an actor with an icon on the tower carries the image of the icon, and an actor without an
#      icon carries the initial of its name in the circle, and the two never sit side by side,
#   6. the count of the actors of a user is the real count: the summary of a user that owns an
#      actor answers with 1 and the summary of a user that owns none answers with 0,
#   7. the actor section is drawn on every page, even for an account that owns no actor.
#
# The test uses the same bytes for the icon as tools/test_tower_icon_upload.sh, so the icon of the
# tower keeps exactly one file under data/icons/ and that test stays green.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_actor_profiles.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-actor-profiles-test"
PORT="${TOWER_FRONT_ACTOR_PORT:-8222}"
HOST="127.0.0.1"
REPOSITORY="front"
BOSS_USER="boss"
BOSS_PASSWORD="tower-boss"
OWNER_ONE="delegate-1"
OWNER_ONE_PASSWORD="delegate-1-password"
OWNER_ONE_DISPLAY="Delegate One"
OWNER_TWO="delegate-2"
OWNER_TWO_PASSWORD="delegate-2-password"
OWNER_TWO_DISPLAY="Delegate Two"
ACTOR_ONE="writer"
ACTOR_ONE_DISPLAY="Writer One"
ACTOR_TWO="painter"
ACTOR_TWO_DISPLAY="Painter Two"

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

actor_item() {
    # actor_item <file> <identity> — the markup inside the item of one actor.
    python3 - "$1" "$2" <<'PYTHON'
import re
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    page = handle.read()
pattern = re.compile(
    r'<li class="meta-item" data-meta="actor" title="' + re.escape(sys.argv[2]) + r'">(.*?)</li>',
    re.S,
)
match = pattern.search(page)
print(match.group(1) if match else "")
PYTHON
}

note "== 0. the test icon =="
python3 - "${OUT}" <<'PYTHON'
import os
import struct
import sys
import zlib

out = sys.argv[1]


def chunk(kind, payload):
    body = kind + payload
    return struct.pack(">I", len(payload)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)


# The bytes are the bytes of tools/test_tower_icon_upload.sh, so the icon of the tower keeps one
# file under data/icons/ and the icon id is the same in both tests.
header = struct.pack(">IIBBBBB", 2, 2, 8, 2, 0, 0, 0)
raw = b""
for _ in range(2):
    raw += b"\x00" + bytes([255, 0, 0] * 2)
data = (
    b"\x89PNG\r\n\x1a\n"
    + chunk(b"IHDR", header)
    + chunk(b"IDAT", zlib.compress(raw))
    + chunk(b"IEND", b"")
)
with open(os.path.join(out, "icon.png"), "wb") as handle:
    handle.write(data)

print("the test icon is ready")
PYTHON
note ""

note "== 1. the tower comes up =="
note "port ${PORT}, database ${DB}"

TOWER_DATABASE_PATH="${DB}" TOWER_SEED=1 \
    php -S "${HOST}:${PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${OUT}/server.log" 2>&1 &
SERVER_PID=$!

# The tower is up when it answers.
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
note ""

BASE="http://${HOST}:${PORT}"
API="${BASE}/${REPOSITORY}.mewmew/api/v1"

note "== 2. the two owners are made by the API and sign in on the front =="
curl -s -D "${OUT}/register-one.headers" -o "${OUT}/register-one.json" -X POST "${API}/users" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data "{\"user_name\":\"${OWNER_ONE}\",\"password\":\"${OWNER_ONE_PASSWORD}\",\"display_name\":\"${OWNER_ONE_DISPLAY}\",\"role\":\"delegate-owner\"}"
check "status of the registration of ${OWNER_ONE}" "200" "$(status "${OUT}/register-one.headers")"

curl -s -D "${OUT}/register-two.headers" -o "${OUT}/register-two.json" -X POST "${API}/users" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data "{\"user_name\":\"${OWNER_TWO}\",\"password\":\"${OWNER_TWO_PASSWORD}\",\"display_name\":\"${OWNER_TWO_DISPLAY}\",\"role\":\"delegate-owner\"}"
check "status of the registration of ${OWNER_TWO}" "200" "$(status "${OUT}/register-two.headers")"

curl -s -D "${OUT}/signin-one.headers" -o "${OUT}/signin-one.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${OWNER_ONE}&password=${OWNER_ONE_PASSWORD}"
check "status of the sign in of ${OWNER_ONE}" "302" "$(status "${OUT}/signin-one.headers")"
ONE_TOKEN="$(session_token "${OUT}/signin-one.headers")"
check "the token of the session of ${OWNER_ONE} was read" "yes" \
    "$([ -n "${ONE_TOKEN}" ] && echo yes || echo no)"

curl -s -D "${OUT}/signin-two.headers" -o "${OUT}/signin-two.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${OWNER_TWO}&password=${OWNER_TWO_PASSWORD}"
check "status of the sign in of ${OWNER_TWO}" "302" "$(status "${OUT}/signin-two.headers")"
TWO_TOKEN="$(session_token "${OUT}/signin-two.headers")"
check "the token of the session of ${OWNER_TWO} was read" "yes" \
    "$([ -n "${TWO_TOKEN}" ] && echo yes || echo no)"

curl -s -D "${OUT}/signin-boss.headers" -o "${OUT}/signin-boss.html" -X POST \
    "${BASE}/${REPOSITORY}.mewmew/login" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    --data "user_name=${BOSS_USER}&password=${BOSS_PASSWORD}"
check "status of the sign in of ${BOSS_USER}" "302" "$(status "${OUT}/signin-boss.headers")"
BOSS_TOKEN="$(session_token "${OUT}/signin-boss.headers")"
check "the token of the session of ${BOSS_USER} was read" "yes" \
    "$([ -n "${BOSS_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 3. the actors are registered by their owners =="
curl -s -D "${OUT}/actor-one.headers" -o "${OUT}/actor-one.json" -X POST "${API}/actors" \
    -H "Authorization: Bearer ${ONE_TOKEN}" \
    -H "Content-Type: application/json" \
    --data "{\"actor_id\":\"${ACTOR_ONE}\",\"display_name\":\"${ACTOR_ONE_DISPLAY}\"}"
check "status of the registration of ${ACTOR_ONE}" "200" "$(status "${OUT}/actor-one.headers")"
check "the identity of ${ACTOR_ONE}" "actor:${OWNER_ONE}:${ACTOR_ONE}" \
    "$(json "${OUT}/actor-one.json" actor_id)"

curl -s -D "${OUT}/actor-two.headers" -o "${OUT}/actor-two.json" -X POST "${API}/actors" \
    -H "Authorization: Bearer ${TWO_TOKEN}" \
    -H "Content-Type: application/json" \
    --data "{\"actor_id\":\"${ACTOR_TWO}\",\"display_name\":\"${ACTOR_TWO_DISPLAY}\"}"
check "status of the registration of ${ACTOR_TWO}" "200" "$(status "${OUT}/actor-two.headers")"
check "the identity of ${ACTOR_TWO}" "actor:${OWNER_TWO}:${ACTOR_TWO}" \
    "$(json "${OUT}/actor-two.json" actor_id)"
note ""

note "== 4. the icon of one actor is uploaded and the entry carries it =="
curl -s -D "${OUT}/icon.headers" -o "${OUT}/icon.json" -X POST \
    "${API}/actors/${OWNER_ONE}/${ACTOR_ONE}/icon" \
    -H "Authorization: Bearer token-boss" \
    -F "icon=@${OUT}/icon.png"
check "status of the upload of the icon" "200" "$(status "${OUT}/icon.headers")"
ICON_ID="$(json "${OUT}/icon.json" icon_id)"
check "the icon id is 16 hex digits" "yes" \
    "$(printf '%s' "${ICON_ID}" | grep -Eq '^[0-9a-f]{16}$' && echo yes || echo no)"

curl -s -D "${OUT}/icon-link.headers" -o "${OUT}/icon-link.json" -X PATCH \
    "${API}/actors/${OWNER_ONE}/${ACTOR_ONE}" \
    -H "Authorization: Bearer ${ONE_TOKEN}" \
    -H "Content-Type: application/json" \
    --data "{\"icon_id\":\"${ICON_ID}\"}"
check "status of the change that carries the icon" "200" "$(status "${OUT}/icon-link.headers")"
check "the entry of the actor carries the icon" "${ICON_ID}" \
    "$(json "${OUT}/icon-link.json" icon_id)"
note ""

note "== 5. the own page of the owner lists the actors it owns =="
curl -s -D "${OUT}/me-one.headers" -o "${OUT}/me-one.html" \
    -H "Cookie: mewmew_front_session=${ONE_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/me"
check "status of the own page of ${OWNER_ONE}" "200" "$(status "${OUT}/me-one.headers")"
contains "the page carries the identity of ${ACTOR_ONE}" "title=\"actor:${OWNER_ONE}:${ACTOR_ONE}\"" \
    "${OUT}/me-one.html"

actor_item "${OUT}/me-one.html" "actor:${OWNER_ONE}:${ACTOR_ONE}" > "${OUT}/item-one.html"
contains "the item carries the actor id as the main display" ">${ACTOR_ONE}<" "${OUT}/item-one.html"
contains "the item carries the namespace in the secondary display" "（${OWNER_ONE}）" "${OUT}/item-one.html"
contains "the item carries the image of the icon" 'class="header-avatar-image"' "${OUT}/item-one.html"
contains "the image of the icon is the icon of the tower" "src=\"/${REPOSITORY}.mewmew/assets/icon/${ICON_ID}\"" \
    "${OUT}/item-one.html"
absent "the item carries no letter beside the image" 'class="header-avatar-letter"' "${OUT}/item-one.html"

# The own page carries no actor of another owner (acceptance item 4).
absent "the page carries no actor of another owner" "actor:${OWNER_TWO}:${ACTOR_TWO}" \
    "${OUT}/me-one.html"
note ""

note "== 6. the page of another account by the boss lists the actors of that account =="
curl -s -D "${OUT}/users-one.headers" -o "${OUT}/users-one.html" \
    -H "Cookie: mewmew_front_session=${BOSS_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/users/${OWNER_ONE}"
check "status of the page of ${OWNER_ONE} by ${BOSS_USER}" "200" "$(status "${OUT}/users-one.headers")"
contains "the page carries the identity of ${ACTOR_ONE}" "title=\"actor:${OWNER_ONE}:${ACTOR_ONE}\"" \
    "${OUT}/users-one.html"

curl -s -D "${OUT}/users-two.headers" -o "${OUT}/users-two.html" \
    -H "Cookie: mewmew_front_session=${BOSS_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/users/${OWNER_TWO}"
check "status of the page of ${OWNER_TWO} by ${BOSS_USER}" "200" "$(status "${OUT}/users-two.headers")"
contains "the page carries the identity of ${ACTOR_TWO}" "title=\"actor:${OWNER_TWO}:${ACTOR_TWO}\"" \
    "${OUT}/users-two.html"

# The page of one account carries no actor of the other account (acceptance item 2).
absent "the page of ${OWNER_ONE} carries no actor of ${OWNER_TWO}" "actor:${OWNER_TWO}:${ACTOR_TWO}" \
    "${OUT}/users-one.html"
absent "the page of ${OWNER_TWO} carries no actor of ${OWNER_ONE}" "actor:${OWNER_ONE}:${ACTOR_ONE}" \
    "${OUT}/users-two.html"

# The actor without an icon carries the initial of its name (acceptance item 5).
actor_item "${OUT}/users-two.html" "actor:${OWNER_TWO}:${ACTOR_TWO}" > "${OUT}/item-two.html"
contains "the item of the actor without an icon carries the initial" 'class="header-avatar-letter">P<' \
    "${OUT}/item-two.html"
absent "the item of the actor without an icon carries no image" 'class="header-avatar-image"' \
    "${OUT}/item-two.html"
note ""

note "== 7. the admin page carries the actor section of every user =="
curl -s -D "${OUT}/admin.headers" -o "${OUT}/admin.html" \
    -H "Cookie: mewmew_front_session=${BOSS_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/admin"
check "status of the admin page by ${BOSS_USER}" "200" "$(status "${OUT}/admin.headers")"
contains "the admin page carries the section of the actors" "アクター一覧" "${OUT}/admin.html"
contains "the admin page carries the identity of ${ACTOR_ONE}" "title=\"actor:${OWNER_ONE}:${ACTOR_ONE}\"" \
    "${OUT}/admin.html"
contains "the admin page carries the identity of ${ACTOR_TWO}" "title=\"actor:${OWNER_TWO}:${ACTOR_TWO}\"" \
    "${OUT}/admin.html"
note ""

note "== 8. the count of the actors is the real count =="
curl -s -o "${OUT}/detail-one.json" -H "Authorization: Bearer token-boss" \
    "${API}/users/${OWNER_ONE}"
check "the summary of ${OWNER_ONE} carries the count" "1" "$(json "${OUT}/detail-one.json" has_actors)"

curl -s -o "${OUT}/detail-two.json" -H "Authorization: Bearer token-boss" \
    "${API}/users/${OWNER_TWO}"
check "the summary of ${OWNER_TWO} carries the count" "1" "$(json "${OUT}/detail-two.json" has_actors)"

curl -s -o "${OUT}/detail-boss.json" -H "Authorization: Bearer token-boss" \
    "${API}/users/${BOSS_USER}"
check "the summary of ${BOSS_USER} carries the count" "0" "$(json "${OUT}/detail-boss.json" has_actors)"
note ""

note "== 9. the actor section is drawn even for an account that owns no actor =="
curl -s -D "${OUT}/me-boss.headers" -o "${OUT}/me-boss.html" \
    -H "Cookie: mewmew_front_session=${BOSS_TOKEN}" \
    "${BASE}/${REPOSITORY}.mewmew/me"
check "status of the own page of ${BOSS_USER}" "200" "$(status "${OUT}/me-boss.headers")"
contains "the own page of ${BOSS_USER} carries the actor section" \
    '<h2 class="section-title">アクター</h2>' "${OUT}/me-boss.html"
absent "the own page of ${BOSS_USER} carries no actor item" 'data-meta="actor"' "${OUT}/me-boss.html"
note ""

note "== 10. the themes carry the rule of the secondary display =="
THEME_COUNT=0
THEME_WITH_RULE=0
for theme in "${REPOSITORY_ROOT}"/src/TowerPhp/Presentation/Front/Themes/*.css; do
    THEME_COUNT=$((THEME_COUNT + 1))
    if grep -q -- '.meta-namespace' "${theme}"; then
        THEME_WITH_RULE=$((THEME_WITH_RULE + 1))
    fi
done
check "the number of the themes" "7" "${THEME_COUNT}"
check "the number of the themes that style the secondary display" "7" "${THEME_WITH_RULE}"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1