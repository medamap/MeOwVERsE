#!/usr/bin/env bash
#
# The smoke test of the badges of the tickets (MCT-0041, TOWER-M2-5).
#
# The test walks the acceptance items of the instruction:
#
#   1. the badge of the creator carries the actor of the entry that registered the ticket,
#   2. the ticket whose payload carries a report has the badge of the worker, and the ticket whose
#      payload carries none has the empty badge of the worker (the grey circle),
#   3. the ticket whose payload carries a verdict with the decision `accept` and the stage
#      `final_audit` has the badge of the top auditor,
#   4. the ticket whose payload carries an `operator` has the badge of the operator,
#   5. the actor that is the creator and the top auditor of the same ticket has two badges, one
#      for each role,
#   6. the anonymous JSON projection carries no `badges` at all, and the authenticated one does,
#   7. the order of the badges is the fixed one: the creator, the operator, the worker, the
#      auditor and the top auditor,
#   8. the page of the ticket draws the row of the badges under the head of the section, and the
#      rows of the lists draw the reduced form of the row,
#   9. an actor that has an icon is drawn with the image of it, and an actor that has none is
#      drawn with the initial of its name in the circle, and the two never sit side by side,
#  10. every theme of the front styles the badges of the actors.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_ticket_badges.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-ticket-badges-test"
PORT="${TOWER_FRONT_BADGES_PORT:-8230}"
HOST="127.0.0.1"
REPOSITORY="front"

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

json_absent() {
    # json_absent <file> <path> — whether the member is missing from the document.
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
        print("yes")
        sys.exit(0)
print("no")
PYTHON
}

status() {
    # status <headers file> — the status line of an answer.
    awk 'NR==1 {print $2}' "$1"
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
# file under data/icons/ and that test stays green.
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

BASE="http://${HOST}:${PORT}/${REPOSITORY}.mewmew"
API="${BASE}/api/v1"

note "== 2. the icon is uploaded and its identification is known =="
# The icon of the test is uploaded through the API of the actors. The actor `chief` lives in the
# namespace `delegate-1`, and the boss may change the actors of anybody.
curl -s -D "${OUT}/icon.headers" -o "${OUT}/icon.json" -X POST \
    "${API}/actors/delegate-1/chief/icon" \
    -H "Authorization: Bearer token-boss" \
    -F "icon=@${OUT}/icon.png"
check "status of the upload of the icon" "200" "$(status "${OUT}/icon.headers")"
ICON_ID="$(json "${OUT}/icon.json" icon_id)"
check "the icon id is 16 hex digits" "yes" \
    "$(printf '%s' "${ICON_ID}" | grep -Eq '^[0-9a-f]{16}$' && echo yes || echo no)"
note ""

note "== 3. the seed of the tickets is pushed =="
SETUP="${OUT}/setup.json"
php "${REPOSITORY_ROOT}/tools/build_front_ticket_badges_seed.php" "${ICON_ID}" > "${SETUP}"

PUSH="$(curl -s -X POST "${API}/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${SETUP}")"
REJECTED="$(printf '%s' "${PUSH}" | grep -c '"rejected"' || true)"
check "the seed was accepted" "0" "${REJECTED}"
note ""

note "== 4. the anonymous JSON projection carries no badges =="
# The anonymous viewer is capped at the vitals (TOWER-11-DISCLOSURE-STAGES), so the lists are not
# there for it at all. The projection it does get carries no `badges` key: the key is left out
# entirely, and it is never an empty array (TOWER-M2 design 6.3).
curl -s -D "${OUT}/anon-one.headers" -o "${OUT}/anon-one.json" "${BASE}?format=json"
check "status of the anonymous page of the repository" "200" "$(status "${OUT}/anon-one.headers")"
check "the anonymous projection carries no badges key" "yes" "$(json_absent "${OUT}/anon-one.json" badges)"
check "the anonymous item carries no badges key" "yes" \
    "$(json_absent "${OUT}/anon-one.json" items.0.badges)"
check "the anonymous unassigned item carries no badges key" "yes" \
    "$(json_absent "${OUT}/anon-one.json" unassigned.0.badges)"

# The page of the ticket answers a 404 for the anonymous viewer: the vitals cap is below the
# lists (TOWER-11-DISCLOSURE-STAGES), and the tower never tells that the node exists.
curl -s -o /dev/null -w "%{http_code}" "${BASE}/work@badges!1?format=json" > "${OUT}/anon-ticket.status"
check "the anonymous page of the ticket answers a 404" "404" "$(cat "${OUT}/anon-ticket.status")"
note ""

note "== 5. the authenticated JSON projection carries the badges =="
AUTH=(-H "Authorization: Bearer front-session-boss")
curl -s -D "${OUT}/auth-one.headers" -o "${OUT}/auth-one.json" "${AUTH[@]}" \
    "${BASE}/work@badges!1?format=json"
check "status of the authenticated page of the ticket" "200" "$(status "${OUT}/auth-one.headers")"
check "the number of the badges of the ticket" "5" "$(json "${OUT}/auth-one.json" badges.0.role > /dev/null; python3 -c "import json; print(len(json.load(open('${OUT}/auth-one.json'))['badges']))")"
check "the first badge is the creator" "creator" "$(json "${OUT}/auth-one.json" badges.0.role)"
check "the second badge is the operator" "operator" "$(json "${OUT}/auth-one.json" badges.1.role)"
check "the third badge is the worker" "worker" "$(json "${OUT}/auth-one.json" badges.2.role)"
check "the fourth badge is the auditor" "auditor" "$(json "${OUT}/auth-one.json" badges.3.role)"
check "the fifth badge is the top auditor" "top-auditor" "$(json "${OUT}/auth-one.json" badges.4.role)"
check "the label of the creator" "起票者" "$(json "${OUT}/auth-one.json" badges.0.label)"
check "the label of the operator" "オペレータ" "$(json "${OUT}/auth-one.json" badges.1.label)"
check "the label of the worker" "ワーカー" "$(json "${OUT}/auth-one.json" badges.2.label)"
check "the label of the auditor" "監査者" "$(json "${OUT}/auth-one.json" badges.3.label)"
check "the label of the top auditor" "トップ監査者" "$(json "${OUT}/auth-one.json" badges.4.label)"
note ""

note "== 6. acceptance item 1: the badge of the creator =="
check "the actor of the creator badge" "actor:delegate-1:creator" \
    "$(json "${OUT}/auth-one.json" badges.0.actor_id)"
check "the name of the creator badge" "Creator" "$(json "${OUT}/auth-one.json" badges.0.display_name)"
note ""

note "== 7. acceptance item 2: the badge of the worker =="
check "the actor of the worker badge" "actor:delegate-1:worker" \
    "$(json "${OUT}/auth-one.json" badges.2.actor_id)"

curl -s -o "${OUT}/auth-two.json" "${AUTH[@]}" "${BASE}/work@badges!2?format=json"
check "the number of the badges of the ticket without the extensions" "5" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/auth-two.json'))['badges']))")"
check "the worker badge of the ticket without the extensions is empty" "" \
    "$(json "${OUT}/auth-two.json" badges.2.actor_id)"
check "the operator badge of the ticket without the extensions is empty" "" \
    "$(json "${OUT}/auth-two.json" badges.1.actor_id)"
check "the auditor badge of the ticket without the extensions is empty" "" \
    "$(json "${OUT}/auth-two.json" badges.3.actor_id)"
check "the top auditor badge of the ticket without the extensions is empty" "" \
    "$(json "${OUT}/auth-two.json" badges.4.actor_id)"
check "the creator badge of the ticket without the extensions is filled" "actor:delegate-1:creator" \
    "$(json "${OUT}/auth-two.json" badges.0.actor_id)"
note ""

note "== 8. acceptance item 3: the badge of the top auditor =="
check "the actor of the top auditor badge" "actor:delegate-1:chief" \
    "$(json "${OUT}/auth-one.json" badges.4.actor_id)"
note ""

note "== 9. acceptance item 4: the badge of the operator =="
check "the actor of the operator badge" "actor:delegate-1:operator" \
    "$(json "${OUT}/auth-one.json" badges.1.actor_id)"
note ""

note "== 10. acceptance item 5: the same actor holds two roles =="
curl -s -o "${OUT}/auth-three.json" "${AUTH[@]}" "${BASE}/work@badges!3?format=json"
check "the number of the badges of the ticket of the two roles" "5" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/auth-three.json'))['badges']))")"
check "the creator badge holds the actor" "actor:delegate-1:creator" \
    "$(json "${OUT}/auth-three.json" badges.0.actor_id)"
check "the top auditor badge holds the same actor" "actor:delegate-1:creator" \
    "$(json "${OUT}/auth-three.json" badges.4.actor_id)"
check "the top auditor badge is a badge of its own" "top-auditor" \
    "$(json "${OUT}/auth-three.json" badges.4.role)"
note ""

note "== 11. the icon of the actor and the initial of the actor =="
check "the icon url of the top auditor badge" "/${REPOSITORY}.mewmew/assets/icon/${ICON_ID}" \
    "$(json "${OUT}/auth-one.json" badges.4.icon_url)"
check "the creator badge carries no icon url" "" "$(json "${OUT}/auth-one.json" badges.0.icon_url)"
note ""

note "== 12. the page of the ticket draws the row of the badges =="
curl -s -D "${OUT}/page-one.headers" -o "${OUT}/page-one.html" "${AUTH[@]}" "${BASE}/work@badges!1"
check "status of the page of the ticket" "200" "$(status "${OUT}/page-one.headers")"
contains "the page carries the row of the badges" 'data-badges="ticket"' "${OUT}/page-one.html"
contains "the page carries the badge of the creator" 'data-badge="creator"' "${OUT}/page-one.html"
contains "the page carries the badge of the operator" 'data-badge="operator"' "${OUT}/page-one.html"
contains "the page carries the badge of the worker" 'data-badge="worker"' "${OUT}/page-one.html"
contains "the page carries the badge of the auditor" 'data-badge="auditor"' "${OUT}/page-one.html"
contains "the page carries the badge of the top auditor" 'data-badge="top-auditor"' "${OUT}/page-one.html"
contains "the badge is tied to the title of the target" 'title="起票者：Creator"' "${OUT}/page-one.html"
contains "the actor with an icon carries the image of it" 'class="actor-badge-image"' "${OUT}/page-one.html"
contains "the image of the icon is the icon of the tower" \
    "src=\"/${REPOSITORY}.mewmew/assets/icon/${ICON_ID}\"" "${OUT}/page-one.html"
contains "the actor without an icon carries the initial of its name" \
    'class="actor-badge-letter">C<' "${OUT}/page-one.html"

# The badge of the actor that has an icon carries the image and no letter beside it, and the badge
# of the actor that has none carries the letter and no image.
python3 - "${OUT}/page-one.html" "${OUT}/badge-chief.html" "${OUT}/badge-creator.html" <<'PYTHON'
import re
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    page = handle.read()


def badge_of(role):
    pattern = re.compile(
        r'<span class="actor-badge[^"]*" data-badge="' + re.escape(role) + r'"(.*?)</span>\s*</span>',
        re.S,
    )
    match = pattern.search(page)
    return match.group(0) if match else ""


for path, role in ((sys.argv[2], "top-auditor"), (sys.argv[3], "creator")):
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(badge_of(role))
PYTHON
contains "the badge of the actor with an icon carries the image" 'class="actor-badge-image"' \
    "${OUT}/badge-chief.html"
absent "the badge of the actor with an icon carries no letter beside the image" \
    'class="actor-badge-letter"' "${OUT}/badge-chief.html"
contains "the badge of the actor without an icon carries the letter" 'class="actor-badge-letter">C<' \
    "${OUT}/badge-creator.html"
absent "the badge of the actor without an icon carries no image" 'class="actor-badge-image"' \
    "${OUT}/badge-creator.html"

# The page of the ticket whose payload carries none of the extensions: the four roles that come
# from the payload are the empty badge, the grey circle.
curl -s -D "${OUT}/page-two.headers" -o "${OUT}/page-two.html" "${AUTH[@]}" "${BASE}/work@badges!2"
check "status of the page of the ticket without the extensions" "200" "$(status "${OUT}/page-two.headers")"
contains "the page carries the empty badge" 'class="actor-badge actor-badge-empty"' "${OUT}/page-two.html"
contains "the empty badge is tied to the name of the role alone" 'title="ワーカー"' "${OUT}/page-two.html"
note ""

note "== 13. the anonymous page draws no badge =="
curl -s -o "${OUT}/page-anon.html" "${BASE}/work@badges!1"
absent "the anonymous page carries no row of badges" 'data-badges="ticket"' "${OUT}/page-anon.html"
absent "the anonymous page carries no badge" 'data-badge="creator"' "${OUT}/page-anon.html"
note ""

note "== 14. the rows of the lists draw the reduced form of the row =="
curl -s -D "${OUT}/list.headers" -o "${OUT}/list.html" "${AUTH[@]}" "${BASE}/work@badges"
check "status of the page of the milestone" "200" "$(status "${OUT}/list.headers")"
contains "the list carries the reduced row of the badges" 'actor-badges actor-badges-small' \
    "${OUT}/list.html"
contains "the list carries the badge of the creator" 'data-badge="creator"' "${OUT}/list.html"
note ""

note "== 15. every theme styles the badges of the actors =="
THEME_COUNT=0
THEME_WITH_RULE=0
for theme in "${REPOSITORY_ROOT}"/src/TowerPhp/Presentation/Front/Themes/*.css; do
    THEME_COUNT=$((THEME_COUNT + 1))
    if grep -q -- '.actor-badge {' "${theme}" && grep -q -- '.actor-badge-empty {' "${theme}"; then
        THEME_WITH_RULE=$((THEME_WITH_RULE + 1))
    fi
done
check "the number of the themes" "7" "${THEME_COUNT}"
check "the number of the themes that style the badges of the actors" "7" "${THEME_WITH_RULE}"
note ""

note "== 16. the order of the badges is the fixed one =="
ORDER="$(python3 - "${OUT}/auth-one.json" <<'PYTHON'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    document = json.load(handle)
print(",".join(badge["role"] for badge in document["badges"]))
PYTHON
)"
check "the order of the badges of the ticket" \
    "creator,operator,worker,auditor,top-auditor" "${ORDER}"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
