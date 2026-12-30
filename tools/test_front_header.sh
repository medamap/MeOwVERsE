#!/usr/bin/env bash
#
# The smoke test of the header of the front (TOWER-8-HEADER).
#
# The test:
#
#   1. boots the PHP tower with the conformance seed on a local port, in a throwaway database,
#   2. pushes the seed of the levels into it, so that the front holds one domain per level
#      (`full_closed`, `progress_open`, `summary_open` and `full_open`) and its tickets,
#   3. checks with curl:
#        - the logo is wrapped in a link whose href is the top of the repository, on the top page
#          and on the page of a ticket,
#        - an anonymous page holds the sign in, and holds no sign out and no avatar,
#        - an authenticated page holds the sign out, the avatar, and the letter of the viewer,
#        - the account of the visitor is the same on every page of the front (the top, a domain,
#          a milestone, a ticket and the page of the sign in),
#        - the sign out points at the route the controller implements, and that route answers a
#          redirect to the top of the repository and expires the cookie of the session,
#        - the JSON of the same pages is the same shape as before the header: the fields of the
#          target of the levels are the same as the levels smoke asserts.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_header.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-header-test"
PORT="${TOWER_FRONT_HEADER_PORT:-8202}"
HOST="127.0.0.1"
REPOSITORY="front"

# The credential of the front seed that the levels smoke uses: the session of the boss. The boss
# is shown by the name "Boss", so the letter of the avatar is "B".
AUTH=(-H "Authorization: Bearer front-session-boss")
INITIAL="B"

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
CHECKS=0

note() {
    printf '%s\n' "$*"
}

check() {
    # check <name> <expected> <observed>
    local name="$1"
    local expected="$2"
    local observed="$3"
    CHECKS=$((CHECKS + 1))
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
    CHECKS=$((CHECKS + 1))
    if grep -q -F -e "${needle}" "${file}"; then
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
    CHECKS=$((CHECKS + 1))
    if grep -q -F -e "${needle}" "${file}"; then
        printf 'FAIL  %-52s %s was found\n' "${name}" "${needle}"
        FAILURES=$((FAILURES + 1))
    else
        printf 'PASS  %-52s absent\n' "${name}"
    fi
}

note "== booting the tower =="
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

# The seed of the levels, so that the front holds a domain per level and its tickets.
SETUP="${OUT}/setup.json"
php "${REPOSITORY_ROOT}/tools/build_front_levels_seed.php" > "${SETUP}"

PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${SETUP}")"
REJECTED="$(printf '%s' "${PUSH}" | grep -c '"rejected"' || true)"
check "the seed was accepted" "0" "${REJECTED}"
note ""

BASE="http://${HOST}:${PORT}/${REPOSITORY}.mewmew"
TOP="/${REPOSITORY}.mewmew"
TICKET="/full@fm1!4"

note "== 1. the logo comes home =="
curl -s -o "${OUT}/top.html" "${BASE}"
curl -s -o "${OUT}/ticket.html" "${AUTH[@]}" "${BASE}${TICKET}"

for page in top ticket; do
    contains "the logo of the ${page} page is in a link" 'class="header-logo-link"' "${OUT}/${page}.html"
    # The href of the link of the logo is the top of the repository.
    HREF="$(grep -o 'class="header-logo-link" data-logo="home" href="[^"]*"' "${OUT}/${page}.html" \
        | head -1 | sed 's/.*href="//; s/"$//')"
    check "the link of the logo of the ${page} page points at the top" "${TOP}" "${HREF}"
    # The image of the logo is inside that link.
    contains "the logo of the ${page} page is wrapped in the link" \
        '<a class="header-logo-link" data-logo="home" href="/front.mewmew"><img class="logo"' \
        "${OUT}/${page}.html"
done
note ""

note "== 2. the anonymous viewer =="
contains "the anonymous page holds the sign in" 'Sign in' "${OUT}/top.html"
contains "the anonymous page holds the link of the sign in" 'data-account="sign-in"' "${OUT}/top.html"
contains "the anonymous page holds the Japanese label of the sign in" "サインイン" "${OUT}/top.html"
absent "the anonymous page holds no sign out" 'Sign out' "${OUT}/top.html"
absent "the anonymous page holds no link of the sign out" 'data-account="sign-out"' "${OUT}/top.html"
absent "the anonymous page holds no avatar" 'class="header-avatar"' "${OUT}/top.html"
absent "the anonymous page holds no letter of the avatar" 'class="header-avatar-letter"' "${OUT}/top.html"
note ""

note "== 3. the authenticated viewer =="
curl -s -o "${OUT}/top-auth.html" "${AUTH[@]}" "${BASE}"
contains "the authenticated page holds the sign out" 'Sign out' "${OUT}/top-auth.html"
contains "the authenticated page holds the link of the sign out" 'data-account="sign-out"' "${OUT}/top-auth.html"
contains "the authenticated page holds the Japanese label of the sign out" "サインアウト" "${OUT}/top-auth.html"
absent "the authenticated page holds no sign in" 'Sign in' "${OUT}/top-auth.html"
absent "the authenticated page holds no link of the sign in" 'data-account="sign-in"' "${OUT}/top-auth.html"
contains "the authenticated page holds the avatar" 'class="header-avatar"' "${OUT}/top-auth.html"
contains "the authenticated page holds the letter of the avatar" 'class="header-avatar-letter"' "${OUT}/top-auth.html"
contains "the authenticated page holds the expected initial" ">${INITIAL}</span>" "${OUT}/top-auth.html"
absent "the authenticated page holds no sign in label" 'サインイン' "${OUT}/top-auth.html"
note ""

note "== 4. the header is the same on every page =="
# The top of the repository, a domain, a milestone, a ticket and the page of the sign in.
#
# The anonymous viewer is capped at the vitals (TOWER-11-DISCLOSURE-STAGES design 5.2), so the
# pages of the milestone and of the ticket answer a 404: the page of the sign in and the page of
# the domain are the ones the anonymous viewer reaches.
for path in "" "full" "login"; do
    FILE="${OUT}/page-$(printf '%s' "${path}" | tr '/@!' '___').html"
    curl -s -o "${FILE}" "${BASE}/${path}"
    contains "the page ${path} holds the link of the logo" 'data-logo="home"' "${FILE}"
    contains "the page ${path} holds the sign in" 'data-account="sign-in"' "${FILE}"
    absent "the page ${path} holds no avatar" 'class="header-avatar"' "${FILE}"
done

# The milestone and the ticket answer a 404 for the anonymous viewer.
for path in "full@fm1" "full@fm1!4"; do
    curl -s -o /dev/null -w "%{http_code}" "${BASE}/${path}" > "${OUT}/page.status"
    check "the page ${path} answers a 404 for the anonymous viewer" "404" \
        "$(cat "${OUT}/page.status")"
done

# The same pages, for the authenticated viewer.
for path in "" "full" "full@fm1" "full@fm1!4" "login"; do
    FILE="${OUT}/auth-$(printf '%s' "${path}" | tr '/@!' '___').html"
    curl -s -o "${FILE}" "${AUTH[@]}" "${BASE}/${path}"
    contains "the page ${path} holds the link of the logo" 'data-logo="home"' "${FILE}"
    contains "the page ${path} holds the sign out" 'data-account="sign-out"' "${FILE}"
    contains "the page ${path} holds the avatar" 'class="header-avatar"' "${FILE}"
    contains "the page ${path} holds the expected initial" ">${INITIAL}</span>" "${FILE}"
    absent "the page ${path} holds no sign in" 'data-account="sign-in"' "${FILE}"
done
note ""

note "== 5. the route of the sign out =="
# The sign out of the header points at the route the controller implements.
OUT_HREF="$(grep -o 'data-account="sign-out"[^>]*href="[^"]*"' "${OUT}/top-auth.html" \
    | head -1 | sed 's/.*href="//; s/"$//')"
check "the sign out points at the route of the controller" "${TOP}/logout" "${OUT_HREF}"

# And that route answers a redirect to the top of the repository, and expires the cookie.
curl -s -D "${OUT}/logout.headers" -o /dev/null "${BASE}/logout"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/logout.headers")"
check "status of the sign out" "302" "${STATUS}"
contains "the sign out redirects to the top of the repository" "Location: ${TOP}" "${OUT}/logout.headers"
contains "the sign out expires the cookie of the session" "Set-Cookie: mewmew_front_session=;" \
    "${OUT}/logout.headers"
contains "the sign out expires the cookie at once" "Max-Age=0" "${OUT}/logout.headers"

# The sign in of the header points at the route of the page of the sign in.
IN_HREF="$(grep -o 'data-account="sign-in"[^>]*href="[^"]*"' "${OUT}/top.html" \
    | head -1 | sed 's/.*href="//; s/"$//')"
check "the sign in points at the page of the sign in" "${TOP}/login" "${IN_HREF}"
note ""

note "== 6. the header is drawn from the credential of the request =="
# The header is never cached in a cookie: a request that carries the credential of the session
# shows the sign out, and the next request without it shows the sign in again.
curl -s -o "${OUT}/with-cookie.html" -H "Cookie: mewmew_front_session=front-session-boss" "${BASE}"
contains "the page with the cookie of the session holds the sign out" 'data-account="sign-out"' \
    "${OUT}/with-cookie.html"
curl -s -o "${OUT}/without-cookie.html" "${BASE}"
contains "the page without the cookie holds the sign in" 'data-account="sign-in"' \
    "${OUT}/without-cookie.html"
absent "the page without the cookie holds no sign out" 'data-account="sign-out"' \
    "${OUT}/without-cookie.html"
note ""

note "== 7. the JSON is not touched by the header =="
# The JSON of the same pages holds the fields of the target, and the header adds none of them.
curl -s -o "${OUT}/top.json" "${BASE}?format=json"
curl -s -o "${OUT}/full.json" "${BASE}/full?format=json"
curl -s -o "${OUT}/full-auth.json" "${AUTH[@]}" "${BASE}/full?format=json"
curl -s -o "${OUT}/ticket.json" "${AUTH[@]}" "${BASE}${TICKET}?format=json"
curl -s -o "${OUT}/top-auth.json" "${AUTH[@]}" "${BASE}?format=json"

check "the JSON of the top holds the kind of the target" "repository" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/top.json'))['target']['kind'])")"
check "the JSON of the domain holds the kind of the target" "domain" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/full.json'))['target']['kind'])")"
# The anonymous viewer is capped at the vitals, whatever the rule says
# (TOWER-11-DISCLOSURE-STAGES design 5.2).
check "the JSON of the domain holds the level of the target" "full_closed" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/full.json'))['target']['level'])")"
check "the JSON of the domain holds the level of the authenticated viewer" "full_open" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/full-auth.json'))['target']['level'])")"
check "the JSON of the ticket holds the kind of the target" "ticket" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/ticket.json'))['target']['kind'])")"
check "the JSON of the ticket holds the milestone of the target" "fm1" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/ticket.json'))['target']['milestone'])")"

# The keys of the JSON are the ones of the tower before the header: the header adds none. The
# `unassigned` key is the section of the tickets that carry no milestone (TOWER-8-UNASSIGNED): it
# is present at the top of the repository for the viewer that sees the lists, because the seed
# holds milestone-less tickets.
KEYS="$(python3 -c "
import json
print(','.join(sorted(json.load(open('${OUT}/top.json')).keys())))
")"
# The anonymous viewer is capped at the vitals: the section of the unassigned tickets is a list,
# and it is gone (TOWER-11-DISCLOSURE-STAGES design 4.2).
check "the JSON of the top holds the same keys" \
    "complete,domains,items,milestones,repository,target,totals" "${KEYS}"

# The authenticated viewer sees the lists, and the section of the unassigned tickets with them.
AUTH_KEYS="$(python3 -c "
import json
print(','.join(sorted(json.load(open('${OUT}/top-auth.json')).keys())))
")"
check "the JSON of the top of the authenticated viewer holds the unassigned key" \
    "complete,domains,items,milestones,repository,target,totals,unassigned" "${AUTH_KEYS}"

# The JSON answer carries no trace of the header at all.
absent "the JSON of the top holds no sign in" "Sign in" "${OUT}/top.json"
absent "the JSON of the top holds no sign out" "Sign out" "${OUT}/top.json"
absent "the JSON of the top holds no avatar" "header-avatar" "${OUT}/top.json"
absent "the JSON of the top holds no link of the logo" "header-logo-link" "${OUT}/top.json"

# The JSON of a page is the same with and without the header of the same page: the answer does
# not depend on the credential of the request in its shape.
# The lists are cut by the level of the viewer: the anonymous viewer holds none of them, and the
# authenticated viewer holds all of them (TOWER-11-DISCLOSURE-STAGES design 4.2).
check "the JSON of the top of the anonymous viewer holds no item" "0" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/top.json'))['items']))")"
check "the JSON of the top of the authenticated viewer holds the items" "5" \
    "$(python3 -c "import json; print(len(json.load(open('${OUT}/top-auth.json'))['items']))")"
note ""

note "== 8. the themes carry the header =="
# Every theme of the directory styles the account of the visitor, and the geometry of the circle
# of the avatar is the shared one.
for slug in standard dark mono bright happy tricolor code; do
    THEME="${REPOSITORY_ROOT}/src/TowerPhp/Presentation/Front/Themes/${slug}.css"
    contains "the theme ${slug} styles the avatar" ".header-avatar {" "${THEME}"
    contains "the theme ${slug} styles the account of the visitor" ".header-account {" "${THEME}"
    contains "the theme ${slug} styles the sign in" ".header-signin," "${THEME}"
    contains "the theme ${slug} styles the sign out" ".header-signout {" "${THEME}"
    contains "the theme ${slug} decides the colour of the avatar" "--avatar-bg:" "${THEME}"
    contains "the theme ${slug} decides the colour of the letter" "--avatar-ink:" "${THEME}"
done

# Every theme brings the account of the visitor to the page.
for slug in standard dark mono bright happy tricolor code; do
    curl -s -o "${OUT}/theme-${slug}.html" "${AUTH[@]}" "${BASE}?theme=${slug}"
    contains "the theme ${slug} brings the avatar to the page" 'class="header-avatar"' \
        "${OUT}/theme-${slug}.html"
    contains "the theme ${slug} brings the sign out to the page" 'data-account="sign-out"' \
        "${OUT}/theme-${slug}.html"
done
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all ${CHECKS} checks passed"
    exit 0
fi
note "${FAILURES} of ${CHECKS} check(s) failed"
exit 1
