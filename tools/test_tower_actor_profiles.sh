#!/usr/bin/env bash
#
# The smoke test of the actor profiles (TOWER-M2-4C).
#
# The test walks the acceptance items of the instruction:
#
#   1. the session of an owner registers an actor with POST /api/v1/actors and the answer carries
#      the identity, the namespace and the display name of the actor,
#   2. the entry of the kind `actor-profile` is in the ledger and the pull of GET /api/v1/pull
#      delivers it with the payload of the design 5.5,
#   3. another owner registers the same actor id and the two actors live side by side: the
#      namespaces of the two entries differ and so do the identities,
#   4. a registration outside the namespace of the caller is refused with 403 permission_denied,
#      a request without a credential is refused with 401, and an actor id that breaks the
#      grammar of the design 4.1 is refused with 400,
#   5. the change of an actor with PATCH adds a new entry, the merged view carries the new
#      display name and the new bio, the old entry stays in the ledger, and a change in the
#      namespace of somebody else is refused with 403.
#
# The test walks the rest of the API of the actors too: the list, the detail, the icon entrance of
# the design 5.7 and the reasons of the design 3.6.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_tower_actor_profiles.sh
#

set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/actor-profile-test"
PORT="${TOWER_ACTOR_PROFILE_PORT:-8220}"
HOST="127.0.0.1"
REPOSITORY="actors"

rm -rf "${OUT}"
mkdir -p "${OUT}"

DB="${OUT}/tower.sqlite"
CONFIG="${OUT}/tower-bootstrap.ini"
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

json_text() {
    # json_text <json text> <path> — reads a member out of a JSON text.
    python3 - "$1" "$2" <<'PYTHON'
import json
import sys

document = json.loads(sys.argv[1])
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

entries_of_kind() {
    # entries_of_kind <pull file> <kind> — the payloads of the entries of a kind, one per line.
    python3 - "$1" "$2" <<'PYTHON'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    document = json.load(handle)
for entry in document.get("entries", []):
    if entry.get("kind") == sys.argv[2]:
        print(json.dumps(entry["payload"], ensure_ascii=False, sort_keys=True))
PYTHON
}

payload_of_kind() {
    # payload_of_kind <pull file> <kind> — the payload of the first entry of a kind.
    python3 - "$1" "$2" <<'PYTHON'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    document = json.load(handle)
for entry in document.get("entries", []):
    if entry.get("kind") == sys.argv[2]:
        print(json.dumps(entry["payload"], ensure_ascii=False, sort_keys=True))
        break
PYTHON
}

count_of_kind() {
    # count_of_kind <pull file> <kind> — the number of the entries of a kind.
    python3 - "$1" "$2" <<'PYTHON'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    document = json.load(handle)
print(sum(1 for entry in document.get("entries", []) if entry.get("kind") == sys.argv[2]))
PYTHON
}

count_of_bio() {
    # count_of_bio <pull file> <bio> — the number of the entries that carry the given bio.
    python3 - "$1" "$2" <<'PYTHON'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    document = json.load(handle)
print(sum(
    1
    for entry in document.get("entries", [])
    if entry.get("kind") == "actor-profile" and entry.get("payload", {}).get("bio") == sys.argv[2]
))
PYTHON
}

actor_id_of_kind() {
    # actor_id_of_kind <pull file> <kind> — the actor ids of the entries of a kind, one per line.
    python3 - "$1" "$2" <<'PYTHON'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    document = json.load(handle)
for entry in document.get("entries", []):
    if entry.get("kind") == sys.argv[2]:
        print(entry.get("actor_id", ""))
PYTHON
}

domain_ids_of_kind() {
    # domain_ids_of_kind <database> <kind> — the domain attribution of the entries of a kind.
    python3 - "$1" "$2" <<'PYTHON'
import sqlite3
import sys

connection = sqlite3.connect(sys.argv[1])
rows = connection.execute(
    "SELECT domain_id FROM entries WHERE kind = ? ORDER BY watermark", (sys.argv[2],)
).fetchall()
connection.close()
print(",".join("null" if row[0] is None else str(row[0]) for row in rows))
PYTHON
}

note "== 1. the tower comes up =="
printf '%s\n' \
    'bootstrap_user = boss' \
    'bootstrap_password = boss' \
    'bootstrap_enabled = true' > "${CONFIG}"

TOWER_DATABASE_PATH="${DB}" TOWER_BOOTSTRAP_CONFIG="${CONFIG}" \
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

# The nodes and the actor tokens of the conformance plan are registered, so that the pull of the
# machine plane may be walked too.
TOWER_DATABASE_PATH="${DB}" TOWER_BOOTSTRAP_CONFIG="${CONFIG}" \
    php "${REPOSITORY_ROOT}/tools/seed_boss_actor.php" > "${OUT}/seed.log" 2>&1
check "the actor tokens of the plan are registered" "the actor tokens of the plan are registered" \
    "$(cat "${OUT}/seed.log")"

BASE="http://${HOST}:${PORT}"
API="${BASE}/${REPOSITORY}.mewmew/api/v1"

note ""
note "== 2. the bootstrap registers the first administrator =="
curl -s -D "${OUT}/bootstrap.headers" -o "${OUT}/bootstrap.json" -X POST "${API}/bootstrap/register" \
    -H "Content-Type: application/json" \
    --data '{"bootstrap_user":"boss","bootstrap_password":"boss","user_name":"boss-admin","password":"boss-admin-password","display_name":"Boss Admin"}'
check "status of the bootstrap registration" "200" "$(status "${OUT}/bootstrap.headers")"
BOSS_TOKEN="$(json "${OUT}/bootstrap.json" session_token)"
check "the bootstrap carries a session token" "yes" "$([ -n "${BOSS_TOKEN}" ] && echo yes || echo no)"

# A second owner: the same actor id under two owners is two different actors (design 4.4).
curl -s -o "${OUT}/register-owner.json" -X POST "${API}/users" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-1","password":"delegate-1-password","display_name":"Delegate One","role":"delegate-owner"}'
check "the second owner is registered" "delegate-owner" \
    "$(json "${OUT}/register-owner.json" role)"

curl -s -o "${OUT}/signin-owner.json" -X POST "${BASE}/${REPOSITORY}.mewmew/sign-in" \
    -H "Content-Type: application/json" \
    --data '{"user_name":"delegate-1","password":"delegate-1-password"}'
OWNER_TOKEN="$(json "${OUT}/signin-owner.json" token)"
check "the second owner signs in" "yes" "$([ -n "${OWNER_TOKEN}" ] && echo yes || echo no)"
note ""

note "== 3. the registration of an actor =="
curl -s -D "${OUT}/register.headers" -o "${OUT}/register.json" -X POST "${API}/actors" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"actor_id":"writer","display_name":"Writer","bio":"最初の紹介","kind":"writer"}'
check "status of the registration of an actor" "200" "$(status "${OUT}/register.headers")"
check "the answer carries the status" "ok" "$(json "${OUT}/register.json" status)"
check "the answer carries the identity of the actor" "actor:boss-admin:writer" \
    "$(json "${OUT}/register.json" actor_id)"
check "the answer carries the namespace" "boss-admin" "$(json "${OUT}/register.json" namespace)"
check "the answer carries the display name" "Writer" "$(json "${OUT}/register.json" display_name)"
note ""

note "== 4. the entry of the actor profile is in the ledger =="
curl -s -o "${OUT}/pull.json" -H "Authorization: Bearer token-boss" "${API}/pull?since=0"
check "the number of the entries of the kind actor-profile" "1" \
    "$(count_of_kind "${OUT}/pull.json" 'actor-profile')"

PAYLOAD="$(payload_of_kind "${OUT}/pull.json" 'actor-profile')"
check "the payload carries the namespace" "boss-admin" "$(json_text "${PAYLOAD}" namespace)"
check "the payload carries the actor id" "writer" "$(json_text "${PAYLOAD}" actor_id)"
check "the payload carries the display name" "Writer" "$(json_text "${PAYLOAD}" display_name)"
check "the payload carries the bio" "最初の紹介" "$(json_text "${PAYLOAD}" bio)"
check "the payload carries the kind" "writer" "$(json_text "${PAYLOAD}" kind)"
check "the payload carries the owner" "user:boss-admin" "$(json_text "${PAYLOAD}" owner_user_id)"
check "the payload carries no icon" "" "$(json_text "${PAYLOAD}" icon_id)"

# The entry belongs to no domain: it is a common entry of the repository and it is delivered to
# every scope (domain design 2.3 and TOWER-M2 design 5.5).
check "the entry of the actor profile has no domain attribution" "null" \
    "$(domain_ids_of_kind "${DB}" 'actor-profile')"

# The actor id of the entry is the complete identity of the actor (design 4.1).
check "the actor id of the entry is the complete identity" "actor:boss-admin:writer" \
    "$(actor_id_of_kind "${OUT}/pull.json" 'actor-profile')"
note ""

note "== 5. another owner registers the same actor id =="
curl -s -D "${OUT}/register-other.headers" -o "${OUT}/register-other.json" -X POST "${API}/actors" \
    -H "Authorization: Bearer ${OWNER_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"actor_id":"writer","display_name":"Writer Two","bio":"別の所有者"}'
check "status of the registration by the other owner" "200" \
    "$(status "${OUT}/register-other.headers")"
check "the answer carries the identity of the other actor" "actor:delegate-1:writer" \
    "$(json "${OUT}/register-other.json" actor_id)"
check "the answer carries the namespace of the other actor" "delegate-1" \
    "$(json "${OUT}/register-other.json" namespace)"

curl -s -o "${OUT}/pull2.json" -H "Authorization: Bearer token-boss" "${API}/pull?since=0"
check "the two actors live side by side" "2" "$(count_of_kind "${OUT}/pull2.json" 'actor-profile')"

NAMESPACES="$(python3 - "${OUT}/pull2.json" <<'PYTHON'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as handle:
    document = json.load(handle)
names = []
for entry in document.get("entries", []):
    if entry.get("kind") == "actor-profile":
        names.append(entry["payload"]["namespace"])
print(",".join(names))
PYTHON
)"
check "the namespaces of the two entries differ" "boss-admin,delegate-1" "${NAMESPACES}"

IDENTITIES="$(actor_id_of_kind "${OUT}/pull2.json" 'actor-profile' | tr '\n' ',')"
check "the identities of the two entries differ" "actor:boss-admin:writer,actor:delegate-1:writer," \
    "${IDENTITIES}"
note ""

note "== 6. the refusals of the registration =="
# A request without a credential at all is a 401.
curl -s -D "${OUT}/anonymous.headers" -o "${OUT}/anonymous.json" -X POST "${API}/actors" \
    -H "Content-Type: application/json" \
    --data '{"actor_id":"writer","display_name":"Writer"}'
check "status of the registration without a credential" "401" \
    "$(status "${OUT}/anonymous.headers")"
check "the reason of the registration without a credential" "unauthorized" \
    "$(json "${OUT}/anonymous.json" code)"

# A registration that names the namespace of somebody else is a 403: the namespace comes from
# the owner and the request does not decide it (design 5.7).
curl -s -D "${OUT}/foreign.headers" -o "${OUT}/foreign.json" -X POST "${API}/actors" \
    -H "Authorization: Bearer ${OWNER_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"actor_id":"writer","display_name":"Hijacked","namespace":"boss-admin"}'
check "status of the registration in a foreign namespace" "403" \
    "$(status "${OUT}/foreign.headers")"
check "the reason of the registration in a foreign namespace" "permission_denied" \
    "$(json "${OUT}/foreign.json" code)"
check "the refusal carries the error envelope" "error" "$(json "${OUT}/foreign.json" status)"

# The grammar of the actor id is the one of the design 4.1: lowercase letters, digits, hyphens
# and underscores, 1 to 32 characters.
for CASE in uppercase thirtythree slash; do
    case "${CASE}" in
        uppercase) ACTOR_ID="Writer" ;;
        thirtythree) ACTOR_ID="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" ;;
        slash) ACTOR_ID="a/b" ;;
    esac
    curl -s -D "${OUT}/bad-${CASE}.headers" -o "${OUT}/bad-${CASE}.json" -X POST "${API}/actors" \
        -H "Authorization: Bearer ${BOSS_TOKEN}" \
        -H "Content-Type: application/json" \
        --data "{\"actor_id\":\"${ACTOR_ID}\",\"display_name\":\"Writer\"}"
    check "status of the registration with the actor id ${CASE}" "400" \
        "$(status "${OUT}/bad-${CASE}.headers")"
    check "the reason of the registration with the actor id ${CASE}" "invalid_request" \
        "$(json "${OUT}/bad-${CASE}.json" code)"
done

# A registration without a display name is a 400: the display name is required (design 5.3).
curl -s -D "${OUT}/no-name.headers" -o "${OUT}/no-name.json" -X POST "${API}/actors" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"actor_id":"nameless"}'
check "status of the registration without a display name" "400" \
    "$(status "${OUT}/no-name.headers")"

# A registration of an actor of an owner that owns no namespace of its own is a 403: the actor
# token of the machine plane owns no namespace (design 4.2).
curl -s -D "${OUT}/actor-plane.headers" -o "${OUT}/actor-plane.json" -X POST "${API}/actors" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data '{"actor_id":"writer","display_name":"Writer"}'
check "status of the registration by an actor token of the machine plane" "403" \
    "$(status "${OUT}/actor-plane.headers")"
check "the reason of the registration by an actor token of the machine plane" "permission_denied" \
    "$(json "${OUT}/actor-plane.json" code)"
note ""

note "== 7. the change of an actor =="
curl -s -D "${OUT}/update.headers" -o "${OUT}/update.json" -X PATCH \
    "${API}/actors/boss-admin/writer" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"display_name":"Writer II","bio":"二番目の紹介"}'
check "status of the change of an actor" "200" "$(status "${OUT}/update.headers")"
check "the answer carries the new display name" "Writer II" \
    "$(json "${OUT}/update.json" display_name)"
check "the answer carries the new bio" "二番目の紹介" "$(json "${OUT}/update.json" bio)"
check "the answer keeps the namespace" "boss-admin" "$(json "${OUT}/update.json" namespace)"
check "the answer keeps the kind" "writer" "$(json "${OUT}/update.json" kind)"

curl -s -o "${OUT}/pull3.json" -H "Authorization: Bearer token-boss" "${API}/pull?since=0"
check "the change added a new entry" "3" "$(count_of_kind "${OUT}/pull3.json" 'actor-profile')"

# The old entry stays in the ledger: the ledger is append only.
check "the old entry of the actor is still in the ledger" "1" \
    "$(count_of_bio "${OUT}/pull3.json" '最初の紹介')"
check "the new entry of the actor is in the ledger" "1" \
    "$(count_of_bio "${OUT}/pull3.json" '二番目の紹介')"

# The merged view carries the current profile: every field is taken from the newest entry that
# carries it (design 5.5).
curl -s -D "${OUT}/detail.headers" -o "${OUT}/detail.json" -H "Authorization: Bearer ${BOSS_TOKEN}" \
    "${API}/actors/boss-admin/writer"
check "status of the detail of the actor" "200" "$(status "${OUT}/detail.headers")"
check "the detail carries the new display name" "Writer II" \
    "$(json "${OUT}/detail.json" display_name)"
check "the detail carries the new bio" "二番目の紹介" "$(json "${OUT}/detail.json" bio)"
check "the detail carries the namespace" "boss-admin" "$(json "${OUT}/detail.json" namespace)"
check "the detail carries the owner" "user:boss-admin" "$(json "${OUT}/detail.json" owner_user_id)"

# A change in the namespace of somebody else is a 403.
curl -s -D "${OUT}/foreign-update.headers" -o "${OUT}/foreign-update.json" -X PATCH \
    "${API}/actors/boss-admin/writer" \
    -H "Authorization: Bearer ${OWNER_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"display_name":"Hijacked"}'
check "status of the change in a foreign namespace" "403" \
    "$(status "${OUT}/foreign-update.headers")"
check "the reason of the change in a foreign namespace" "permission_denied" \
    "$(json "${OUT}/foreign-update.json" code)"

# The change of an actor that does not exist is a 404 for the owner of the namespace.
curl -s -D "${OUT}/missing-update.headers" -o "${OUT}/missing-update.json" -X PATCH \
    "${API}/actors/boss-admin/nobody" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"display_name":"Nobody"}'
check "status of the change of an actor that does not exist" "404" \
    "$(status "${OUT}/missing-update.headers")"

# A field the request does not name keeps the value it had: the change is a partial change
# (design 5.7), and the merged view takes the field from the newest entry that carries it.
curl -s -D "${OUT}/partial.headers" -o "${OUT}/partial.json" -X PATCH \
    "${API}/actors/boss-admin/writer" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"display_name":"Writer III"}'
check "status of the partial change" "200" "$(status "${OUT}/partial.headers")"
check "the partial change keeps the bio of the actor" "二番目の紹介" \
    "$(json "${OUT}/partial.json" bio)"
check "the partial change keeps the kind of the actor" "writer" \
    "$(json "${OUT}/partial.json" kind)"
check "the partial change carries the new display name" "Writer III" \
    "$(json "${OUT}/partial.json" display_name)"

# A bio that is emptied is carried by the newest entry, so the merged view shows it empty.
curl -s -D "${OUT}/empty-bio.headers" -o "${OUT}/empty-bio.json" -X PATCH \
    "${API}/actors/boss-admin/writer" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" \
    -H "Content-Type: application/json" \
    --data '{"bio":""}'
check "status of the change that empties the bio" "200" "$(status "${OUT}/empty-bio.headers")"
check "the merged view shows the emptied bio" "" "$(json "${OUT}/empty-bio.json" bio)"
check "the merged view keeps the display name of the actor" "Writer III" \
    "$(json "${OUT}/empty-bio.json" display_name)"
note ""

note "== 8. the list and the detail of the actors =="
curl -s -D "${OUT}/list.headers" -o "${OUT}/list.json" -H "Authorization: Bearer ${BOSS_TOKEN}" \
    "${API}/actors"
check "status of the list of the actors" "200" "$(status "${OUT}/list.headers")"
check "the list carries the number of the actors of the owner" "1" \
    "$(json "${OUT}/list.json" count)"
check "the list carries the actor id of the owner" "writer" \
    "$(json "${OUT}/list.json" actors.0.actor_id)"
check "the list carries the namespace of the owner" "boss-admin" \
    "$(json "${OUT}/list.json" actors.0.namespace)"

# The list of another owner holds the actors of that owner and no other.
curl -s -D "${OUT}/list-other.headers" -o "${OUT}/list-other.json" \
    -H "Authorization: Bearer ${OWNER_TOKEN}" "${API}/actors"
check "status of the list of the actors of the other owner" "200" \
    "$(status "${OUT}/list-other.headers")"
check "the list of the other owner holds its own actor" "delegate-1" \
    "$(json "${OUT}/list-other.json" actors.0.namespace)"
check "the list of the other owner holds one actor" "1" \
    "$(json "${OUT}/list-other.json" count)"

# The list of an administrator holds the actors of every namespace.
curl -s -D "${OUT}/list-admin.headers" -o "${OUT}/list-admin.json" \
    -H "Authorization: Bearer token-boss" "${API}/actors"
check "status of the list of the actors of the administrator" "200" \
    "$(status "${OUT}/list-admin.headers")"
check "the list of the administrator holds the actors of both owners" "2" \
    "$(json "${OUT}/list-admin.json" count)"

# The detail of an actor of somebody else is a 403 for the owner of the other namespace.
curl -s -D "${OUT}/foreign-detail.headers" -o "${OUT}/foreign-detail.json" \
    -H "Authorization: Bearer ${OWNER_TOKEN}" "${API}/actors/boss-admin/writer"
check "status of the detail of an actor of somebody else" "403" \
    "$(status "${OUT}/foreign-detail.headers")"
check "the reason of the detail of an actor of somebody else" "permission_denied" \
    "$(json "${OUT}/foreign-detail.json" code)"

# The detail of an actor that does not exist is a 404.
curl -s -D "${OUT}/missing-detail.headers" -o "${OUT}/missing-detail.json" \
    -H "Authorization: Bearer ${BOSS_TOKEN}" "${API}/actors/boss-admin/nobody"
check "status of the detail of an actor that does not exist" "404" \
    "$(status "${OUT}/missing-detail.headers")"
note ""

note "== 9. the icon entrance of the actor =="
# The entrance of the design 5.7 is wired to the service of the icons of piece B. The bytes are
# validated and saved there, and the answer carries the identification of the icon.
python3 - "${OUT}" <<'PYTHON'
import os
import struct
import sys
import zlib

out = sys.argv[1]


def chunk(kind, payload):
    body = kind + payload
    return struct.pack(">I", len(payload)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)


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
with open(os.path.join(out, "actor-icon.png"), "wb") as handle:
    handle.write(data)
print("the test image is ready")
PYTHON

curl -s -D "${OUT}/icon.headers" -o "${OUT}/icon.json" -X POST \
    "${API}/actors/boss-admin/writer/icon" \
    -H "Authorization: Bearer token-boss" \
    -F "icon=@${OUT}/actor-icon.png"
check "status of the upload of the icon of an actor" "200" "$(status "${OUT}/icon.headers")"
check "the answer carries the status" "ok" "$(json "${OUT}/icon.json" status)"
matches "the icon id is 16 hex digits" '^[0-9a-f]{16}$' "$(json "${OUT}/icon.json" icon_id)"

# The icon of an actor is not a file the ledger carries: the bytes stay in the tower and the
# ledger carries the identification (design 5.4 and 5.5).
absent "the payload of the profile carries no bytes" "PNG" "${OUT}/pull3.json"
absent "the payload of the profile carries no base64 of the bytes" "iVBORw0KGgo" "${OUT}/pull3.json"
note ""

note "== 10. the reason of a request that carries no credential =="
curl -s -D "${OUT}/no-credential.headers" -o "${OUT}/no-credential.json" -X PATCH \
    "${API}/actors/boss-admin/writer" \
    -H "Content-Type: application/json" \
    --data '{"display_name":"Hijacked"}'
check "status of the change without a credential" "401" \
    "$(status "${OUT}/no-credential.headers")"
check "the reason of the change without a credential" "unauthorized" \
    "$(json "${OUT}/no-credential.json" code)"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
