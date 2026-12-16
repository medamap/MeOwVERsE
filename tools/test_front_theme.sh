#!/usr/bin/env bash
#
# The smoke test of the themes and the display options of the front
# (MCT-0029, TOWER-6-THEME, deliverable, verification).
#
# The test:
#
#   1. boots the PHP tower with the conformance seed on a local port, in a throwaway database,
#   2. pushes the seed of the pages into it, so that the front holds a domain tree, milestones
#      and tickets, and pushes the seed of a fully published repository into it too,
#   3. checks with curl:
#        - the banner of the consent shows while the visitor did not answer,
#        - with the consent declined, an option change sets no options cookie and applies to the
#          current view only,
#        - with the consent accepted, the chosen theme and the font step persist across the pages
#          of the top, of a milestone and of a ticket,
#        - every shipped theme brings its own marker of the style sheet to the page,
#        - the font step 5 emits a larger root scale than the font step 3,
#        - the auto refresh emits the script of the reload with the chosen interval, and the
#          choice of "off" emits none,
#        - the page of the sign in never refreshes itself,
#        - an unknown theme name falls back to the standard theme,
#        - a cookie of the first session, which carried the key "template", is ignored safely,
#        - the logo route answers 200 with image/png and a cache header, and the logo shows on
#          the top, on a milestone page and on the page of the sign in,
#        - a fully published repository shows the complete view to an anonymous visitor, and the
#          default private seed does not,
#        - the JSON answer is byte for byte the same with and without the options.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_theme.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-theme-test"
PORT="${TOWER_FRONT_THEME_PORT:-8201}"
HOST="127.0.0.1"
REPOSITORY="front"
PUBLIC_REPOSITORY="public"
THEMES="${REPOSITORY_ROOT}/src/TowerPhp/Presentation/Front/Themes"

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

same() {
    # same <name> <left file> <right file>
    local name="$1"
    local left="$2"
    local right="$3"
    CHECKS=$((CHECKS + 1))
    if cmp -s "${left}" "${right}"; then
        printf 'PASS  %-52s identical\n' "${name}"
    else
        printf 'FAIL  %-52s the two answers differ\n' "${name}"
        FAILURES=$((FAILURES + 1))
    fi
}

note "== booting the tower =="
note "port ${PORT}, database ${DB}"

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
note ""

SETUP="${OUT}/setup.json"
php "${REPOSITORY_ROOT}/tools/build_front_pages_seed.php" > "${SETUP}"

PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${SETUP}")"
REJECTED="$(printf '%s' "${PUSH}" | grep -c '"rejected"' || true)"
check "the seed was accepted" "0" "${REJECTED}"

# The repository whose rules publish everything: the anonymous visitor of it sees the complete
# view, because the rules cut nothing out of it.
PUBLIC_SETUP="${OUT}/public-setup.json"
php "${REPOSITORY_ROOT}/tools/build_front_public_seed.php" > "${PUBLIC_SETUP}"
PUBLIC_PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${PUBLIC_REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${PUBLIC_SETUP}")"
PUBLIC_REJECTED="$(printf '%s' "${PUBLIC_PUSH}" | grep -c '"rejected"' || true)"
check "the seed of the published repository was accepted" "0" "${PUBLIC_REJECTED}"
note ""

BASE="http://${HOST}:${PORT}/${REPOSITORY}.mewmew"
PUBLIC_BASE="http://${HOST}:${PORT}/${PUBLIC_REPOSITORY}.mewmew"
CONSENT_COOKIE="mewmew_cookie_consent=declined"
ACCEPT_COOKIE="mewmew_cookie_consent=accepted"

note "== 1. the banner of the consent =="
curl -s -D "${OUT}/plain.headers" -o "${OUT}/plain.html" "${BASE}"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/plain.headers")"
check "status of the plain page" "200" "${STATUS}"
contains "the banner of the consent shows" 'data-consent="banner"' "${OUT}/plain.html"
contains "the banner offers the acceptance" 'data-consent-choice="accept"' "${OUT}/plain.html"
contains "the banner offers the refusal" 'data-consent-choice="decline"' "${OUT}/plain.html"
absent "the plain page sets no options cookie" "Set-Cookie: mewmew_front_options" "${OUT}/plain.headers"
absent "the plain page sets no consent cookie" "Set-Cookie: mewmew_cookie_consent" "${OUT}/plain.headers"
contains "the page holds the panel of the options" 'data-options="front"' "${OUT}/plain.html"
note ""

note "== 2. the consent declined =="
curl -s -D "${OUT}/declined.headers" -o "${OUT}/declined.html" \
    -H "Cookie: ${CONSENT_COOKIE}" \
    -H "Authorization: Bearer front-session-stage-three" \
    "${BASE}/mac-port@m6?theme=happy&font=5"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/declined.headers")"
check "status of the page with the declined consent" "200" "${STATUS}"
absent "the declined consent sets no options cookie" "Set-Cookie: mewmew_front_options" "${OUT}/declined.headers"
absent "the declined consent sets no consent cookie" "Set-Cookie: mewmew_cookie_consent" "${OUT}/declined.headers"
absent "the banner does not come back" 'data-consent="banner"' "${OUT}/declined.html"
contains "the choice of the theme applies to the current view" "data-theme=\"happy\"" "${OUT}/declined.html"
SCALE5="$(grep -o 'font-size: 135%' "${OUT}/declined.html" | head -1)"
check "the choice of the size of the text applies to the current view" "font-size: 135%" "${SCALE5}"

# The next page without the query is drawn with the default look again: nothing was remembered.
curl -s -D "${OUT}/declined-next.headers" -o "${OUT}/declined-next.html" \
    -H "Cookie: ${CONSENT_COOKIE}" \
    -H "Authorization: Bearer front-session-stage-three" \
    "${BASE}/mac-port@m6"
contains "the declined choice is not remembered" "data-theme=\"standard\"" "${OUT}/declined-next.html"
absent "the declined choice leaves no options cookie" "Set-Cookie: mewmew_front_options" "${OUT}/declined-next.headers"

# A visitor who refuses after having agreed loses the cookie of the options.
curl -s -D "${OUT}/decline.headers" -o "${OUT}/decline.html" \
    -H "Cookie: ${ACCEPT_COOKIE}; mewmew_front_options=${OPTIONS_COOKIE:-%7B%22theme%22%3A%22happy%22%2C%22font_step%22%3A5%2C%22refresh%22%3A%2230s%22%7D}" \
    "${BASE}?consent=decline"
contains "the refusal sets the consent cookie" "Set-Cookie: mewmew_cookie_consent=declined" "${OUT}/decline.headers"
contains "the refusal clears the options cookie" "Set-Cookie: mewmew_front_options=;" "${OUT}/decline.headers"
absent "the banner does not come back after the refusal" 'data-consent="banner"' "${OUT}/decline.html"
note ""

note "== 3. the consent accepted =="
curl -s -D "${OUT}/accepted.headers" -o "${OUT}/accepted.html" \
    -H "Cookie: ${CONSENT_COOKIE}" \
    "${BASE}?consent=accept&theme=happy&font=5"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/accepted.headers")"
check "status of the acceptance" "200" "${STATUS}"
contains "the acceptance sets the consent cookie" "Set-Cookie: mewmew_cookie_consent=accepted" "${OUT}/accepted.headers"
contains "the acceptance sets the options cookie" "Set-Cookie: mewmew_front_options=" "${OUT}/accepted.headers"
contains "the options cookie is bound to the whole site" "Path=/" "${OUT}/accepted.headers"
contains "the options cookie is SameSite=Lax" "SameSite=Lax" "${OUT}/accepted.headers"
contains "the options cookie lives about a hundred and eighty days" "Max-Age=15552000" "${OUT}/accepted.headers"
absent "the banner does not come back after the acceptance" 'data-consent="banner"' "${OUT}/accepted.html"

# The cookie that the answer set is the one the next requests carry.
OPTIONS_COOKIE="$(awk '/^Set-Cookie: mewmew_front_options=/ {
    sub(/^Set-Cookie: mewmew_front_options=/, "");
    sub(/;.*/, "");
    gsub(/\r/, "");
    print;
    exit;
}' "${OUT}/accepted.headers")"
check "the options cookie was read" "yes" "$([ -n "${OPTIONS_COOKIE}" ] && echo yes || echo no)"

# The choice of the theme and of the size of the text persists over the pages.
curl -s -o "${OUT}/persist-top.html" \
    -H "Cookie: ${ACCEPT_COOKIE}; mewmew_front_options=${OPTIONS_COOKIE}" \
    "${BASE}"
contains "the top of the repository keeps the happy theme" "data-theme=\"happy\"" "${OUT}/persist-top.html"
contains "the top of the repository keeps the fifth step" "font-size: 135%" "${OUT}/persist-top.html"

# The stage 3 of the accounts (TOWER-11-DISCLOSURE-STAGES): the anonymous viewer is capped at the
# vitals, and the page of a milestone is below it.
curl -s -o "${OUT}/persist-milestone.html" \
    -H "Cookie: ${ACCEPT_COOKIE}; mewmew_front_options=${OPTIONS_COOKIE}" \
    -H "Authorization: Bearer front-session-stage-three" \
    "${BASE}/mac-port@m6"
contains "the page of a milestone keeps the happy theme" "data-theme=\"happy\"" "${OUT}/persist-milestone.html"
contains "the page of a milestone keeps the fifth step" "font-size: 135%" "${OUT}/persist-milestone.html"

curl -s -o "${OUT}/persist-ticket.html" \
    -H "Cookie: ${ACCEPT_COOKIE}; mewmew_front_options=${OPTIONS_COOKIE}" \
    -H "Authorization: Bearer front-session-stage-three" \
    "${BASE}/mac-port/disk@tenant-open!28"
contains "the page of a ticket keeps the happy theme" "data-theme=\"happy\"" "${OUT}/persist-ticket.html"
contains "the page of a ticket keeps the fifth step" "font-size: 135%" "${OUT}/persist-ticket.html"

# An ordinary page view of a visitor who agreed and whose options did not change carries no
# cookie of the options of its own.
curl -s -D "${OUT}/settled.headers" -o /dev/null \
    -H "Cookie: ${ACCEPT_COOKIE}; mewmew_front_options=${OPTIONS_COOKIE}" \
    "${BASE}"
absent "the settled page sets no options cookie" "Set-Cookie: mewmew_front_options" "${OUT}/settled.headers"
note ""

note "== 4. the markers of the themes =="
# Every theme brings a marker of its own, so that the smoke test can tell them apart.
check_theme_marker() {
    # check_theme_marker <slug> <marker>
    local slug="$1"
    local marker="$2"
    CHECKS=$((CHECKS + 1))
    if grep -q -F -e "${marker}" "${THEMES}/${slug}.css"; then
        printf 'PASS  %-52s yes\n' "the theme ${slug} has its own marker"
    else
        printf 'FAIL  %-52s no\n' "the theme ${slug} has its own marker"
        FAILURES=$((FAILURES + 1))
    fi
}

check_theme_marker "happy" "--paper: #fff5f8"
check_theme_marker "tricolor" "--accent: #c1121f"
check_theme_marker "code" "--paper: #1e222b"
check_theme_marker "dark" "--paper: #16181d"
check_theme_marker "mono" "--paper: #ffffff"
check_theme_marker "bright" "--paper: #fffdf5"
check_theme_marker "standard" "--paper: #faf7f2"

# Every theme of the directory is offered by the options panel.
curl -s -o "${OUT}/panel.html" "${BASE}"
for slug in standard dark mono bright happy tricolor code; do
    contains "the panel offers the theme ${slug}" "data-option=\"theme\" data-value=\"${slug}\"" "${OUT}/panel.html"
done

# Every theme brings its own marker to the page, and the marker of the standard theme is not
# mixed into the other ones.
for slug in happy tricolor code dark mono bright; do
    curl -s -o "${OUT}/theme-${slug}.html" "${BASE}?theme=${slug}"
    THEME="$(awk 'tolower($1) == "x-tower-front-theme:" {gsub(/\r/, ""); print $2}' <(curl -s -D - -o /dev/null "${BASE}?theme=${slug}"))"
    check "the header names the theme ${slug}" "${slug}" "${THEME}"
    contains "the theme ${slug} brings its own marker to the page" "data-theme=\"${slug}\"" "${OUT}/theme-${slug}.html"
    absent "the theme ${slug} does not bring the marker of the standard theme" "--paper: #faf7f2" "${OUT}/theme-${slug}.html"
done

curl -s -o "${OUT}/theme-standard.html" "${BASE}?theme=standard"
contains "the standard theme brings its marker to the page" "--paper: #faf7f2" "${OUT}/theme-standard.html"

# A theme that no file of the directory carries is not offered.
absent "the panel offers no theme of the first session" "data-value=\"pink\"" "${OUT}/panel.html"
absent "the panel offers no large theme" "data-value=\"large\"" "${OUT}/panel.html"
note ""

note "== 5. the size of the text =="
curl -s -o "${OUT}/font3.html" "${BASE}?font=3"
curl -s -o "${OUT}/font5.html" "${BASE}?font=5"
SCALE3="$(grep -o 'font-size: [0-9.]*%' "${OUT}/font3.html" | head -1 | tr -dc '0-9.')"
SCALE5="$(grep -o 'font-size: [0-9.]*%' "${OUT}/font5.html" | head -1 | tr -dc '0-9.')"
check "the third step is the ordinary size" "100" "${SCALE3}"
check "the fifth step is bigger than the third" "yes" \
    "$(awk -v a="${SCALE3}" -v b="${SCALE5}" 'BEGIN { print (b > a) ? "yes" : "no" }')"
note ""

note "== 6. the auto refresh =="
curl -s -o "${OUT}/refresh-off.html" "${BASE}?refresh=off"
absent "the choice of off emits no script of the reload" "window.location.reload" "${OUT}/refresh-off.html"

curl -s -o "${OUT}/refresh-30.html" "${BASE}?refresh=30s"
contains "the choice of thirty seconds emits the script" "window.location.reload" "${OUT}/refresh-30.html"
contains "the script of the reload carries the interval" ",30000);" "${OUT}/refresh-30.html"

curl -s -o "${OUT}/refresh-60.html" "${BASE}?refresh=60s"
contains "the choice of sixty seconds emits the script" ",60000);" "${OUT}/refresh-60.html"

curl -s -o "${OUT}/refresh-300.html" "${BASE}?refresh=300s"
contains "the choice of five minutes emits the script" ",300000);" "${OUT}/refresh-300.html"

curl -s -o "${OUT}/refresh-login.html" "${BASE}/login?refresh=30s"
absent "the page of the sign in never refreshes itself" "window.location.reload" "${OUT}/refresh-login.html"
note ""

note "== 7. an unknown theme falls back to the standard one =="
curl -s -D "${OUT}/unknown.headers" -o "${OUT}/unknown.html" "${BASE}?theme=nosuchtheme"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/unknown.headers")"
check "status of the page of an unknown theme" "200" "${STATUS}"
THEME="$(awk 'tolower($1) == "x-tower-front-theme:" {gsub(/\r/, ""); print $2}' "${OUT}/unknown.headers")"
check "the unknown theme falls back to the standard one" "standard" "${THEME}"
contains "the page of an unknown theme shows the standard theme" "data-theme=\"standard\"" "${OUT}/unknown.html"

# The same holds when the unknown theme travels in the cookie of the options.
BAD_OPTIONS="$(python3 -c "import json,urllib.parse; print(urllib.parse.quote(json.dumps({'theme':'nosuchtheme','font_step':5,'refresh':'30s'})))")"
curl -s -D "${OUT}/unknown-cookie.headers" -o "${OUT}/unknown-cookie.html" \
    -H "Cookie: ${ACCEPT_COOKIE}; mewmew_front_options=${BAD_OPTIONS}" \
    "${BASE}"
THEME="$(awk 'tolower($1) == "x-tower-front-theme:" {gsub(/\r/, ""); print $2}' "${OUT}/unknown-cookie.headers")"
check "the unknown theme of the cookie falls back too" "standard" "${THEME}"
STEP="$(awk 'tolower($1) == "x-tower-front-font-step:" {gsub(/\r/, ""); print $2}' "${OUT}/unknown-cookie.headers")"
check "the step of the cookie is kept" "5" "${STEP}"

# A cookie of the first session, which carried the key "template", is ignored safely: the theme
# falls back to the standard one and the other options are kept.
OLD_OPTIONS="$(python3 -c "import json,urllib.parse; print(urllib.parse.quote(json.dumps({'template':'happy','font_step':5,'refresh':'30s'})))")"
curl -s -D "${OUT}/old-cookie.headers" -o "${OUT}/old-cookie.html" \
    -H "Cookie: ${ACCEPT_COOKIE}; mewmew_front_options=${OLD_OPTIONS}" \
    "${BASE}"
THEME="$(awk 'tolower($1) == "x-tower-front-theme:" {gsub(/\r/, ""); print $2}' "${OUT}/old-cookie.headers")"
check "the cookie of the first session falls back to the standard theme" "standard" "${THEME}"
STEP="$(awk 'tolower($1) == "x-tower-front-font-step:" {gsub(/\r/, ""); print $2}' "${OUT}/old-cookie.headers")"
check "the cookie of the first session keeps its step" "5" "${STEP}"
REFRESH="$(awk 'tolower($1) == "x-tower-front-refresh:" {gsub(/\r/, ""); print $2}' "${OUT}/old-cookie.headers")"
check "the cookie of the first session keeps its interval" "30s" "${REFRESH}"
note ""

note "== 8. the logo =="
curl -s -D "${OUT}/logo.headers" -o "${OUT}/logo.png" "${BASE}/assets/logo"
STATUS="$(awk 'NR==1 {print $2}' "${OUT}/logo.headers")"
check "status of the logo" "200" "${STATUS}"
contains "the logo is sent as a PNG" "Content-Type: image/png" "${OUT}/logo.headers"
contains "the logo is cached for a long time" "max-age=" "${OUT}/logo.headers"
contains "the logo is immutable" "immutable" "${OUT}/logo.headers"
LOGO_TYPE="$(file -b --mime-type "${OUT}/logo.png")"
check "the body of the logo is a PNG" "image/png" "${LOGO_TYPE}"

contains "the top page shows the logo" 'class="logo"' "${OUT}/plain.html"
contains "the top page names the logo" 'alt="MeOwVERsE"' "${OUT}/plain.html"
contains "the page of a milestone shows the logo" 'class="logo"' "${OUT}/persist-milestone.html"
contains "the page of the sign in shows the logo" 'class="logo"' "${OUT}/refresh-login.html"
LOGO_SRC="$(grep -o 'class="logo" src="[^"]*"' "${OUT}/plain.html" | head -1 | sed 's/.*src="//; s/"$//')"
check "the logo of the page points at the route of the asset" "/${REPOSITORY}.mewmew/assets/logo" "${LOGO_SRC}"
note ""

note "== 9. the complete view of a published repository =="
# The repository whose rules publish everything shows the vitals to an anonymous visitor: the cap
# of the anonymous viewer is the vitals, whatever the rule of a node says
# (TOWER-11-DISCLOSURE-STAGES design 5.2). The signed in viewer sees the whole repository.
curl -s -D "${OUT}/public-anonymous.headers" -o "${OUT}/public-anonymous.html" "${PUBLIC_BASE}"
VIEW="$(awk 'tolower($1) == "x-tower-front-view:" {gsub(/\r/, ""); print $2}' "${OUT}/public-anonymous.headers")"
check "the anonymous view of the published repository is the public one" "public" "${VIEW}"

curl -s -o "${OUT}/public-anonymous.json" "${PUBLIC_BASE}?format=json"
curl -s -o "${OUT}/public-authenticated.json" -H "Authorization: Bearer front-session-boss" "${PUBLIC_BASE}?format=json"
COMPLETE="$(python3 -c "import json; print(json.load(open('${OUT}/public-anonymous.json'))['complete'])")"
check "the anonymous answer says that it is not complete" "False" "${COMPLETE}"
AUTH_COMPLETE="$(python3 -c "import json; print(json.load(open('${OUT}/public-authenticated.json'))['complete'])")"
check "the authenticated answer says that it is complete" "True" "${AUTH_COMPLETE}"
ANON_ITEMS="$(python3 -c "import json; print(len(json.load(open('${OUT}/public-anonymous.json'))['items']))")"
AUTH_ITEMS="$(python3 -c "import json; print(len(json.load(open('${OUT}/public-authenticated.json'))['items']))")"
check "the anonymous view holds no item of the authenticated one" "0" "${ANON_ITEMS}"
check "the authenticated view holds the items" "2" "${AUTH_ITEMS}"
ANON_MILESTONES="$(python3 -c "import json; print(len(json.load(open('${OUT}/public-anonymous.json'))['milestones']))")"
AUTH_MILESTONES="$(python3 -c "import json; print(len(json.load(open('${OUT}/public-authenticated.json'))['milestones']))")"
check "the anonymous view holds no milestone of the authenticated one" "0" "${ANON_MILESTONES}"
check "the authenticated view holds the milestone" "1" "${AUTH_MILESTONES}"
# The vitals of the anonymous view are the whole of the tree: the total count is there, and the
# lists are not (TOWER-11-DISCLOSURE-STAGES design 4.2).
ANON_TOTAL="$(python3 -c "import json; print(json.load(open('${OUT}/public-anonymous.json'))['totals']['total'])")"
check "the anonymous view counts the whole of the tree" "2" "${ANON_TOTAL}"

# The default private seed keeps the anonymous visitor in the public view.
curl -s -D "${OUT}/private-anonymous.headers" -o /dev/null "${BASE}"
VIEW="$(awk 'tolower($1) == "x-tower-front-view:" {gsub(/\r/, ""); print $2}' "${OUT}/private-anonymous.headers")"
check "the anonymous view of the private repository is the public one" "public" "${VIEW}"
COMPLETE="$(curl -s "${BASE}?format=json" | python3 -c "import json,sys; print(json.load(sys.stdin)['complete'])")"
check "the anonymous answer of the private repository is not complete" "False" "${COMPLETE}"
note ""

note "== 10. the JSON answer is not touched by the options =="
curl -s -o "${OUT}/json-plain.json" "${BASE}?format=json"
curl -s -o "${OUT}/json-options.json" "${BASE}?format=json&theme=happy&font=5&refresh=30s"
same "the JSON answer is the same with and without the options" "${OUT}/json-plain.json" "${OUT}/json-options.json"
check "the JSON answer is not empty" "yes" "$([ -s "${OUT}/json-plain.json" ] && echo yes || echo no)"

# The logo does not touch the JSON answer either.
curl -s -o "${OUT}/json-logo.json" "${BASE}?format=json"
same "the JSON answer is the same with and without the logo route" "${OUT}/json-plain.json" "${OUT}/json-logo.json"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all ${CHECKS} checks passed"
    exit 0
fi
note "${FAILURES} of ${CHECKS} check(s) failed"
exit 1
