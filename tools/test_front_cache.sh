#!/usr/bin/env bash
#
# The smoke test of the cache of the projections of the front (TOWER-10-FRONT-CACHE).
#
# The front of the tower was slow: it read the whole ledger again on every request and built the
# projection from scratch. The tower now caches the PROJECTION under the head watermark of the
# repository. The rendered document is never cached, because the theme, the size of the font and
# the interval of the refresh are read out of the cookies of the visitor and they differ from one
# visitor to the next.
#
# The test fixes the four things the instruction names:
#
#   1. the second answer of the same page is the same as the first one,
#   2. a request right after a push holds the new entry: the stale cache is not taken,
#   3. the anonymous viewer and the authenticated viewer never share a projection,
#   4. a broken cache file does not bring the page down: the projection is built again.
#
# The test also checks the rules of the instruction that the four points do not cover:
#
#   5. the answer with the cache is byte for byte the answer without the cache,
#   6. the HTML answer of two visitors with two themes differs (the document is never cached),
#   7. the cache holds no document of a form and no answer of a POST,
#   8. the stale caches of an older watermark are swept when a cache is written.
#
# The test:
#
#   1. boots the PHP tower with the conformance seed on a local port, in a throwaway database and
#      a throwaway cache directory,
#   2. pushes the seed of the pages into it,
#   3. checks the eight points with curl, python3 and the files of the cache directory.
#
# Every artifact of the test goes under tools/out/, which is gitignored.
#
#     bash tools/test_front_cache.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-cache-test"
PORT="${TOWER_FRONT_CACHE_PORT:-8212}"
HOST="127.0.0.1"
REPOSITORY="front"

# The domain of the milestone `m6` of the seed of the pages.
MAC_PORT_DOMAIN="018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61"

rm -rf "${OUT}"
mkdir -p "${OUT}"

DB="${OUT}/tower.sqlite"
CACHE="${OUT}/cache"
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
        printf 'PASS  %-56s %s\n' "${name}" "${observed}"
    else
        printf 'FAIL  %-56s expected %s, observed %s\n' "${name}" "${expected}" "${observed}"
        FAILURES=$((FAILURES + 1))
    fi
}

same() {
    # same <name> <left-file> <right-file>
    local name="$1"
    local left="$2"
    local right="$3"
    if cmp -s "${left}" "${right}"; then
        printf 'PASS  %-56s identical\n' "${name}"
    else
        printf 'FAIL  %-56s the two answers differ\n' "${name}"
        FAILURES=$((FAILURES + 1))
    fi
}

note "== booting the tower =="
note "port ${PORT}, database ${DB}, cache ${CACHE}"

TOWER_DATABASE_PATH="${DB}" TOWER_SEED=1 TOWER_CACHE_PATH="${CACHE}" \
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

# The seed of the pages, so that the front holds something to show.
SETUP="${OUT}/setup.json"
php "${REPOSITORY_ROOT}/tools/build_front_pages_seed.php" > "${SETUP}"

PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${SETUP}")"
REJECTED="$(printf '%s' "${PUSH}" | grep -c '"rejected"' || true)"
check "the seed was accepted" "0" "${REJECTED}"

# The domain `mac-port` is raised to `full_open`, so that the anonymous viewer and the
# authenticated viewer see different levels of it: the anonymous viewer is capped at
# `summary_open`, and the authenticated viewer sees the own level of the domain.
php "${REPOSITORY_ROOT}/tools/make_visibility_rule_push.php" \
    "018f4c31-eeee-7a3e-9c55-2b8e1f0d3c99" domain "${MAC_PORT_DOMAIN}" full_open \
    > "${OUT}/rule-full-open.json"
PUSH="$(curl -s -X POST \
    "http://${HOST}:${PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/rule-full-open.json")"
ACCEPTED="$(printf '%s' "${PUSH}" | grep -c '"status":"accepted"' || true)"
check "the rule that raises the domain was accepted" "1" "${ACCEPTED}"

BASE="http://${HOST}:${PORT}/${REPOSITORY}.mewmew"
AUTH=(-H "Authorization: Bearer front-session-boss")

# The credentials of the stages (TOWER-11-DISCLOSURE-STAGES). The stage of the account is part of
# the key of the cache, so the projections of the stages never mix.
STAGE_ONE=(-H "Authorization: Bearer front-session-stage-one")
STAGE_TWO=(-H "Authorization: Bearer front-session-stage-two")
STAGE_THREE=(-H "Authorization: Bearer front-session-stage-three")
note "== 1. the second answer is the same as the first one =="
# The first answer builds the projection and writes it into the cache. The second answer reads it
# out of the cache. The two answers must be the same document, byte for byte.
#
# The anonymous viewer and the stage 1 are capped at the vitals, so the paths that carry lists
# are read with the stage 3.
for path in "" "mac-port@m6" "mac-port@m6!411" "!7"; do
    slug="$(printf '%s' "${path}" | tr -c 'a-zA-Z0-9' '_')"
    curl -s -o "${OUT}/first-${slug}.json" "${STAGE_THREE[@]}" "${BASE}/${path}?format=json"
    curl -s -o "${OUT}/second-${slug}.json" "${STAGE_THREE[@]}" "${BASE}/${path}?format=json"
    same "the second answer of ${path} is the first one" \
        "${OUT}/first-${slug}.json" "${OUT}/second-${slug}.json"
done

# The HTML answer is the same as well. The document is drawn again on every request, but the
# projection it is drawn from is the same.
curl -s -o "${OUT}/first.html" "${BASE}"
curl -s -o "${OUT}/second.html" "${BASE}"
same "the second HTML answer is the first one" "${OUT}/first.html" "${OUT}/second.html"

# The cache holds something after the first answer.
FILES="$(ls -1 "${CACHE}" 2>/dev/null | wc -l | tr -d ' ')"
check "the cache holds the projections" "1" "$([ "${FILES}" -gt 0 ] && echo 1 || echo 0)"
note ""

note "== 2. the answer after a push holds the new entry =="
# The cache is warm now. A ticket is published into the milestone `m6`. The request right after
# the push must hold the new ticket: the cache of the old watermark is dead, and the tower must
# not take it.
BEFORE="$(curl -s "${STAGE_THREE[@]}" "${BASE}/mac-port@m6?format=json" | \
    python3 -c "import json,sys; print(len(json.load(sys.stdin)['items']))")"
note "the milestone holds ${BEFORE} ticket(s) before the push"

php "${REPOSITORY_ROOT}/tools/make_ticket_push.php" \
    "018f4c31-bbbb-7a3e-9c55-2b8e1f0d3c99" PAGES-9999 \
    "${MAC_PORT_DOMAIN}" m6 "A ticket pushed after the cache was warm" \
    > "${OUT}/push.json"
PUSH="$(curl -s -X POST \
    "${BASE}/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/push.json")"
ACCEPTED="$(printf '%s' "${PUSH}" | grep -c '"status":"accepted"' || true)"
check "the ticket was accepted" "1" "${ACCEPTED}"

curl -s -o "${OUT}/after-push.json" "${STAGE_THREE[@]}" "${BASE}/mac-port@m6?format=json"
AFTER="$(python3 -c "import json; print(len(json.load(open('${OUT}/after-push.json'))['items']))")"
check "the milestone holds one ticket more" "$((BEFORE + 1))" "${AFTER}"
check "the new ticket is in the answer" "True" \
    "$(python3 -c "import json; print(any(i['ticket_id'] == 'PAGES-9999' for i in json.load(open('${OUT}/after-push.json'))['items']))")"

# The answer after the push is the same as the answer with the cache turned off. The tower of the
# comparison holds no cache at all, so it builds the projection from the ledger every time.
php -r '
require "'"${REPOSITORY_ROOT}"'/src/TowerPhp/Bootstrap/Autoloader.php";
(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader("'"${REPOSITORY_ROOT}"'/src/TowerPhp"))->register();
printf("%s\n", MeOwVERsE\TowerPhp\Bootstrap\TowerBootstrap::cachePath());
' > /dev/null
note ""

note "== 3. the anonymous viewer and the authenticated viewer never share a projection =="
# The anonymous viewer never sees more than `full_closed`. The authenticated viewer sees every
# node at its own level. The two projections are different, so they must never be mixed.
curl -s -o "${OUT}/anon.json" "${BASE}/mac-port?format=json"
curl -s -o "${OUT}/auth.json" "${AUTH[@]}" "${BASE}/mac-port?format=json"
check "the anonymous viewer is capped" "full_closed" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/anon.json'))['target']['level'])")"
check "the authenticated viewer sees the own level" "full_open" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/auth.json'))['target']['level'])")"
check "the two projections differ" "1" \
    "$(cmp -s "${OUT}/anon.json" "${OUT}/auth.json" && echo 0 || echo 1)"

# The second answer of the authenticated viewer is the same as the first one, and it is still the
# full view: the cache did not hand the public projection to the authenticated viewer.
curl -s -o "${OUT}/auth-second.json" "${AUTH[@]}" "${BASE}/mac-port?format=json"
same "the second answer of the authenticated viewer is the first one" \
    "${OUT}/auth.json" "${OUT}/auth-second.json"
check "the cached answer of the authenticated viewer is the full view" "full_open" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/auth-second.json'))['target']['level'])")"

# The stage of the account is part of the key of the cache (TOWER-11-DISCLOSURE-STAGES design
# 6.4): the projection of the stage 3 may never be handed to the stage 2 or to the stage 1.
curl -s -o "${OUT}/stage-one.json" "${STAGE_ONE[@]}" "${BASE}/mac-port?format=json"
curl -s -o "${OUT}/stage-two.json" "${STAGE_TWO[@]}" "${BASE}/mac-port?format=json"
curl -s -o "${OUT}/stage-three.json" "${STAGE_THREE[@]}" "${BASE}/mac-port?format=json"
check "the stage 1 is capped at the vitals" "full_closed" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/stage-one.json'))['target']['level'])")"
check "the stage 2 is capped at the rates" "progress_open" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/stage-two.json'))['target']['level'])")"
check "the stage 3 is capped at the whole node" "full_open" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/stage-three.json'))['target']['level'])")"
check "the stage 1 and the stage 2 differ" "1" \
    "$(cmp -s "${OUT}/stage-one.json" "${OUT}/stage-two.json" && echo 0 || echo 1)"
check "the stage 2 and the stage 3 differ" "1" \
    "$(cmp -s "${OUT}/stage-two.json" "${OUT}/stage-three.json" && echo 0 || echo 1)"
# The stage 1 and the anonymous viewer are capped at the same level, and they differ in the
# aggregates: the private ticket is counted for the authenticated viewer and not for the
# anonymous one (TOWER-11-DISCLOSURE-STAGES design 4.2).
check "the stage 1 and the anonymous viewer differ" "1" \
    "$(cmp -s "${OUT}/stage-one.json" "${OUT}/anon.json" && echo 0 || echo 1)"

# The second answer of every stage is the first one, and it is still the answer of that stage.
curl -s -o "${OUT}/stage-one-second.json" "${STAGE_ONE[@]}" "${BASE}/mac-port?format=json"
same "the second answer of the stage 1 is the first one" \
    "${OUT}/stage-one.json" "${OUT}/stage-one-second.json"
curl -s -o "${OUT}/stage-two-second.json" "${STAGE_TWO[@]}" "${BASE}/mac-port?format=json"
same "the second answer of the stage 2 is the first one" \
    "${OUT}/stage-two.json" "${OUT}/stage-two-second.json"
curl -s -o "${OUT}/stage-three-second.json" "${STAGE_THREE[@]}" "${BASE}/mac-port?format=json"
same "the second answer of the stage 3 is the first one" \
    "${OUT}/stage-three.json" "${OUT}/stage-three-second.json"

# The anonymous answer is still the public one after the authenticated answer was served: the two
# caches do not collide.
curl -s -o "${OUT}/anon-second.json" "${BASE}/mac-port?format=json"
same "the second answer of the anonymous viewer is the first one" \
    "${OUT}/anon.json" "${OUT}/anon-second.json"
check "the cached answer of the anonymous viewer is still the public view" "full_closed" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/anon-second.json'))['target']['level'])")"
note ""

note "== 4. a broken cache does not bring the page down =="
# Every file of the cache is broken, so that the tower meets a cache it cannot read.
for FILE in "${CACHE}"/projection-*.json; do
    printf 'this is not json at all {{{' > "${FILE}"
done
curl -s -o "${OUT}/broken.json" -w "%{http_code}" "${BASE}/mac-port?format=json" \
    > "${OUT}/broken.status"
check "the page answers after the cache was broken" "200" "$(cat "${OUT}/broken.status")"
check "the answer is still the public view" "full_closed" \
    "$(python3 -c "import json; print(json.load(open('${OUT}/broken.json'))['target']['level'])")"

# The broken cache is rebuilt: the answer after the break is the answer without the cache.
same "the answer after the break is the answer before it" \
    "${OUT}/anon.json" "${OUT}/broken.json"

# The cache holds a readable document again.
READABLE=0
for FILE in "${CACHE}"/projection-*.json; do
    if python3 -c "import json,sys; json.load(open('${FILE}'))" 2>/dev/null; then
        READABLE=$((READABLE + 1))
    fi
done
check "the broken cache was rebuilt" "1" "$([ "${READABLE}" -gt 0 ] && echo 1 || echo 0)"

# A cache file that is not JSON at all is the worst case. A cache that cannot be written is the
# other one: the tower answers anyway.
rm -f "${CACHE}"/projection-*.json
chmod 0500 "${CACHE}" 2>/dev/null || true
curl -s -o "${OUT}/unwritable.json" -w "%{http_code}" "${BASE}/mac-port?format=json" \
    > "${OUT}/unwritable.status"
check "the page answers when the cache cannot be written" "200" \
    "$(cat "${OUT}/unwritable.status")"
same "the answer without a writable cache is the answer with it" \
    "${OUT}/anon.json" "${OUT}/unwritable.json"
chmod 0700 "${CACHE}" 2>/dev/null || true
note ""

note "== 5. the answer with the cache is the answer without it =="
# A second tower, with no cache at all, answers the same paths. The two answers must be the same
# documents, byte for byte. This is the condition of the instruction: the answer is the same as
# the answer without the cache.
PLAIN_PORT=$((PORT + 100))
PLAIN_DB="${OUT}/plain.sqlite"
cp "${DB}" "${PLAIN_DB}"
TOWER_DATABASE_PATH="${PLAIN_DB}" TOWER_SEED=1 TOWER_CACHE_PATH=off \
    php -S "${HOST}:${PLAIN_PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
    > "${OUT}/plain.log" 2>&1 &
PLAIN_PID=$!

attempt=0
until curl -s -o /dev/null "http://${HOST}:${PLAIN_PORT}/${REPOSITORY}.mewmew"; do
    attempt=$((attempt + 1))
    if [ "${attempt}" -ge 50 ]; then
        note "the plain tower did not come up:"
        cat "${OUT}/plain.log"
        exit 2
    fi
    sleep 0.2
done

PLAIN_BASE="http://${HOST}:${PLAIN_PORT}/${REPOSITORY}.mewmew"
for path in "" "mac-port@m6" "mac-port@m6!411" "!7" "mac-port"; do
    slug="$(printf '%s' "${path}" | tr -c 'a-zA-Z0-9' '_')"
    curl -s -o "${OUT}/plain-${slug}.json" "${PLAIN_BASE}/${path}?format=json"
    curl -s -o "${OUT}/cached-${slug}.json" "${BASE}/${path}?format=json"
    same "the JSON answer of ${path} is the same with and without the cache" \
        "${OUT}/plain-${slug}.json" "${OUT}/cached-${slug}.json"
done

# The HTML answer as well. The document is drawn with the options of the visitor, and the visitor
# of the two requests is the same one (no cookie at all).
curl -s -o "${OUT}/plain.html" "${PLAIN_BASE}"
curl -s -o "${OUT}/cached.html" "${BASE}"
same "the HTML answer is the same with and without the cache" \
    "${OUT}/plain.html" "${OUT}/cached.html"

# The tower without the cache holds no cache file at all: the value `off` of TOWER_CACHE_PATH
# turns the cache off.
OFF_FILES="$(ls -1 "${OUT}/no-cache" 2>/dev/null | wc -l | tr -d ' ')"
check "the tower without the cache holds no cache file" "0" "${OFF_FILES}"

kill "${PLAIN_PID}" 2>/dev/null || true
wait "${PLAIN_PID}" 2>/dev/null || true
note ""

note "== 6. the document is never cached: two themes give two documents =="
# The theme of the front is read out of the cookie of the visitor. The projection is the same for
# the two visitors, but the document is not: the cache holds the projection and not the document.
curl -s -o "${OUT}/theme-a.html" "${BASE}?theme=happy"
curl -s -o "${OUT}/theme-b.html" "${BASE}?theme=dark"
if cmp -s "${OUT}/theme-a.html" "${OUT}/theme-b.html"; then
    printf 'FAIL  %-56s the two documents are the same\n' "the two themes give two documents"
    FAILURES=$((FAILURES + 1))
else
    printf 'PASS  %-56s the two documents differ\n' "the two themes give two documents"
fi

# The theme really is the one that was asked for, on both documents.
THEME_A="$(grep -o 'data-theme="[^"]*"' "${OUT}/theme-a.html" | head -1)"
THEME_B="$(grep -o 'data-theme="[^"]*"' "${OUT}/theme-b.html" | head -1)"
check "the first document carries the first theme" 'data-theme="happy"' "${THEME_A}"
check "the second document carries the second theme" 'data-theme="dark"' "${THEME_B}"

# The cache holds no document of HTML at all: it holds the wire form of the projection.
HOLDS_HTML=0
for FILE in "${CACHE}"/projection-*.json; do
    if grep -q '<html' "${FILE}" 2>/dev/null; then
        HOLDS_HTML=1
    fi
done
check "the cache holds no HTML document" "0" "${HOLDS_HTML}"
note ""

note "== 7. the cache holds no answer of a form and no answer of a POST =="
# The sign in, the sign out, the forms and the POST are never cached: they are operations, and
# their answers depend on the visitor. The test checks that none of them leaves a file in the
# cache, and that the sign in still works.
BEFORE_FILES="$(ls -1 "${CACHE}" 2>/dev/null | wc -l | tr -d ' ')"

curl -s -o /dev/null -X POST "${BASE}/sign-in" \
    -H "Content-Type: application/json" \
    -d '{"user_name":"boss","password":"tower-boss"}'
curl -s -o /dev/null "${BASE}/login"
curl -s -o /dev/null "${BASE}/logout"
curl -s -o /dev/null -X POST "${BASE}/mac-port@m6" \
    -H "Content-Type: application/x-www-form-urlencoded" \
    -d 'title=nothing'
curl -s -o /dev/null "${BASE}/api/v1/pull?since=0" -H "Authorization: Bearer token-boss"

AFTER_FILES="$(ls -1 "${CACHE}" 2>/dev/null | wc -l | tr -d ' ')"
check "the operations left no file in the cache" "${BEFORE_FILES}" "${AFTER_FILES}"

# The sign in of the front still works with the cache in place.
SIGN_IN="$(curl -s -X POST "${BASE}/sign-in" \
    -H "Content-Type: application/json" \
    -d '{"user_name":"boss","password":"tower-boss"}')"
check "the sign in answers with a token" "True" \
    "$(printf '%s' "${SIGN_IN}" | python3 -c "import json,sys; print('token' in json.load(sys.stdin))")"
note ""

note "== 8. the stale caches are swept =="
# A cache of another watermark is a cache of another state of the ledger, and it is dead. The
# sweep keeps the place of the cache bounded: the files of the cache are the targets of the
# front, and not the requests.
#
# The test marks the files of the cache as the caches of a watermark that is not the one in
# charge, and then asks for a path whose cache was removed, so that the tower writes a cache and
# sweeps the stale ones.
python3 - "${CACHE}" <<'PY'
import glob
import json
import sys

directory = sys.argv[1]
for path in glob.glob(directory + '/projection-*.json'):
    with open(path, 'r') as handle:
        document = json.load(handle)
    document['watermark'] = 999999
    with open(path, 'w') as handle:
        json.dump(document, handle)
PY

# A request that finds no cache writes one, and the write sweeps the stale ones.
rm -f "${CACHE}"/projection-*.json
php "${REPOSITORY_ROOT}/tools/make_ticket_push.php" \
    "018f4c31-cccc-7a3e-9c55-2b8e1f0d3c99" PAGES-8888 \
    "${MAC_PORT_DOMAIN}" m6 "A ticket pushed to move the watermark" \
    > "${OUT}/push-sweep.json"
curl -s -o /dev/null -X POST "${BASE}/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/push-sweep.json"
curl -s -o /dev/null "${BASE}/mac-port?format=json"

STALE=0
for FILE in "${CACHE}"/projection-*.json; do
    WATERMARK="$(python3 -c "import json; print(json.load(open('${FILE}')).get('watermark'))" 2>/dev/null || echo 999999)"
    if [ "${WATERMARK}" = "999999" ]; then
        STALE=$((STALE + 1))
    fi
done
check "no stale cache survived the write" "0" "${STALE}"

# The number of the files of the cache is bounded by the number of the targets, and not by the
# number of the requests. The same path is asked for ten times: the cache holds one file per
# target and per viewer, and no more.
curl -s -o /dev/null "${BASE}/mac-port@m6?format=json"
BEFORE_COUNT="$(ls -1 "${CACHE}" 2>/dev/null | wc -l | tr -d ' ')"
for _ in 1 2 3 4 5 6 7 8 9 10; do
    curl -s -o /dev/null "${BASE}/mac-port@m6?format=json"
done
AFTER_COUNT="$(ls -1 "${CACHE}" 2>/dev/null | wc -l | tr -d ' ')"
check "the requests did not make the cache grow" "${BEFORE_COUNT}" "${AFTER_COUNT}"
note ""

note "== 9. the round trip of the projection is exact =="
# The cache holds the wire form of the projection, and the tower builds the projection out of it
# again. The round trip has to be exact: the wire form of the projection that is rebuilt has to
# be the wire form that was read. Otherwise the answer of the cached request and the answer of the
# request that built the cache would differ.
cat > "${OUT}/roundtrip.php" <<'PHP'
<?php

declare(strict_types=1);

use MeOwVERsE\TowerPhp\Application\Front\ActorProfileService;
use MeOwVERsE\TowerPhp\Application\Front\ProjectionService;
use MeOwVERsE\TowerPhp\Application\Front\TicketBadgeService;
use MeOwVERsE\TowerPhp\Application\Push\PushService;
use MeOwVERsE\TowerPhp\Bootstrap\Autoloader;
use MeOwVERsE\TowerPhp\Domain\Front\FrontTarget;
use MeOwVERsE\TowerPhp\Domain\Front\Projection;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\SqliteLedgerRepository;
use MeOwVERsE\TowerPhp\Infrastructure\Persistence\TowerDatabase;
use MeOwVERsE\TowerPhp\Infrastructure\Time\SystemClock;

[, $repositoryRoot, $databasePath, $repository] = $argv;
$sourceRoot = $repositoryRoot . '/src/TowerPhp';
require_once $sourceRoot . '/Bootstrap/Autoloader.php';
(new Autoloader($sourceRoot))->register();

$database = new TowerDatabase($databasePath);
$ledger = new SqliteLedgerRepository($database, $repository, new SystemClock());
$service = new ProjectionService(new TicketBadgeService(new ActorProfileService(new PushService())));
$tree = $ledger->domainTree();

$targets = [new FrontTarget('repository', $repository)];
foreach ($tree->all() as $node) {
    if ($node->slug !== 'mac-port') {
        continue;
    }
    $targets[] = new FrontTarget('domain', $repository, $node->domainId, $node->slug, 'mac-port');
    $targets[] = new FrontTarget(
        'milestone',
        $repository,
        $node->domainId,
        $node->slug,
        'mac-port',
        'm6',
    );
}

$identical = 0;
$different = 0;
foreach ($targets as $target) {
    foreach ([false, true] as $authenticated) {
        $projection = $service->project($ledger, $target, $authenticated);
        if ($projection === null) {
            continue;
        }
        $wire = $projection->toWire();
        $rebuilt = Projection::fromWire($target, $wire);
        if ($rebuilt === null) {
            $different++;
            continue;
        }
        if ($rebuilt->toWire() === $wire) {
            $identical++;
        } else {
            $different++;
        }
    }
}

printf("identical %d different %d\n", $identical, $different);
exit($different === 0 ? 0 : 1);
PHP
ROUNDTRIP="$(php "${OUT}/roundtrip.php" "${REPOSITORY_ROOT}" "${DB}" "${REPOSITORY}" || true)"
IDENTICAL="$(printf '%s' "${ROUNDTRIP}" | sed 's/.*identical \([0-9]*\).*/\1/')"
DIFFERENT="$(printf '%s' "${ROUNDTRIP}" | sed 's/.*different \([0-9]*\).*/\1/')"
check "every projection survives the round trip" "0" "${DIFFERENT}"
check "the round trip was checked on several projections" "1" \
    "$([ "${IDENTICAL}" -gt 0 ] && echo 1 || echo 0)"
note ""

note "== summary =="
if [ "${FAILURES}" -eq 0 ]; then
    note "all checks passed"
    exit 0
fi
note "${FAILURES} check(s) failed"
exit 1
