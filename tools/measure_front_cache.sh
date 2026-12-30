#!/usr/bin/env bash
#
# The measurement of the answer times of the front, with the cache and without it
# (TOWER-10-FRONT-CACHE).
#
# The production front was slow (the measurements of 2026-12-16: the top page about 5.3 seconds,
# the page of a milestone about 4.7 seconds, the JSON answer about 5.4 to 6.0 seconds, on a ledger
# of 912 entries). The script measures the same three answers on a local ledger of the same size,
# with the cache of the front turned on and turned off, so that the effect of the cache is a
# measured number and not an estimate.
#
# The script:
#
#   1. builds a ledger of 912 entries (the size of the production one) and pushes it into a
#      throwaway tower,
#   2. boots two towers over the same database: one with the cache and one without,
#   3. measures the three answers the production measurement names, several times each, and
#      reports the median and the best,
#   4. prints the table.
#
#     bash tools/measure_front_cache.sh
#
set -eu

REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${REPOSITORY_ROOT}/tools/out/front-cache-benchmark"
ENTRIES="${TOWER_BENCH_ENTRIES:-912}"
ROUNDS="${TOWER_BENCH_ROUNDS:-5}"

CACHED_PORT="${TOWER_BENCH_CACHED_PORT:-8330}"
PLAIN_PORT="${TOWER_BENCH_PLAIN_PORT:-8331}"
HOST="127.0.0.1"
REPOSITORY="bench"

rm -rf "${OUT}"
mkdir -p "${OUT}"

DB="${OUT}/tower.sqlite"
CACHE="${OUT}/cache"

SERVER_PIDS=""

cleanup() {
    for PID in ${SERVER_PIDS}; do
        kill "${PID}" 2>/dev/null || true
        wait "${PID}" 2>/dev/null || true
    done
}
trap cleanup EXIT

note() {
    printf '%s\n' "$*"
}

boot() {
    # boot <port> <cache-path> <log>
    local port="$1"
    local cache="$2"
    local log="$3"
    TOWER_DATABASE_PATH="${DB}" TOWER_SEED=1 TOWER_CACHE_PATH="${cache}" \
        php -S "${HOST}:${port}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php" \
        > "${log}" 2>&1 &
    local pid=$!
    SERVER_PIDS="${SERVER_PIDS} ${pid}"
    local attempt=0
    until curl -s -o /dev/null "http://${HOST}:${port}/${REPOSITORY}.mewmew"; do
        attempt=$((attempt + 1))
        if [ "${attempt}" -ge 100 ]; then
            note "the tower on ${port} did not come up:"
            cat "${log}"
            exit 2
        fi
        sleep 0.2
    done
}
note "== building the ledger of ${ENTRIES} entries =="
php "${REPOSITORY_ROOT}/tools/build_benchmark_ledger.php" "${ENTRIES}" > "${OUT}/push.json"

note "== booting the towers =="
boot "${CACHED_PORT}" "${CACHE}" "${OUT}/cached.log"
note "the tower with the cache is up on ${CACHED_PORT}"

PUSH="$(curl -s -X POST \
    "http://${HOST}:${CACHED_PORT}/${REPOSITORY}.mewmew/api/v1/push" \
    -H "Authorization: Bearer token-boss" \
    -H "Content-Type: application/json" \
    --data-binary "@${OUT}/push.json")"
REJECTED="$(printf '%s' "${PUSH}" | grep -c '"rejected"' || true)"
note "the ledger was pushed (${REJECTED} rejected entries)"

# The tower without the cache holds the same database, and its cache is turned off, so that it
# really builds the projection on every request.
boot "${PLAIN_PORT}" "off" "${OUT}/plain.log"
note "the tower without the cache is up on ${PLAIN_PORT}"
note ""

# The paths the production measurement names. The top page of the repository, the page of a
# milestone, and the JSON answer of the top page. The page of a ticket and the JSON answer of
# the milestone are measured as well, so that every shape of the answer is covered.
PATHS=(
    "top-html:"
    "milestone-html:domain-1@m6"
    "top-json:?format=json"
    "milestone-json:domain-1@m6?format=json"
    "ticket-json:domain-1@m6!2?format=json"
)

measure() {
    # measure <base-url> <path> <rounds> -> the times, one per line
    local base="$1"
    local path="$2"
    local rounds="$3"
    # The first request is a warm up: it pays for the connection and, on the tower with the
    # cache, for the build of the projection. It is not part of the measurement.
    curl -s -o /dev/null "${base}/${REPOSITORY}.mewmew/${path}"
    local i=0
    while [ "${i}" -lt "${rounds}" ]; do
        curl -s -o /dev/null -w "%{time_total}\n" "${base}/${REPOSITORY}.mewmew/${path}"
        i=$((i + 1))
    done
}

median() {
    # median <file> -> the median of the times, in seconds
    sort -n "$1" | awk '{a[NR]=$1} END {if (NR%2==1) print a[(NR+1)/2]; else print (a[NR/2]+a[NR/2+1])/2}'
}

best() {
    # best <file> -> the fastest of the times, in seconds
    sort -n "$1" | head -1
}

note "== the measurement =="
note ""
printf '%-18s %-12s %-12s %-12s %-12s %-12s\n' \
    "path" "plain" "cached" "speedup" "plain-best" "cached-best"

for entry in "${PATHS[@]}"; do
    NAME="${entry%%:*}"
    PATH_PART="${entry#*:}"

    measure "http://${HOST}:${PLAIN_PORT}" "${PATH_PART}" "${ROUNDS}" > "${OUT}/plain-${NAME}.txt"
    measure "http://${HOST}:${CACHED_PORT}" "${PATH_PART}" "${ROUNDS}" > "${OUT}/cached-${NAME}.txt"

    PLAIN_MEDIAN="$(median "${OUT}/plain-${NAME}.txt")"
    CACHED_MEDIAN="$(median "${OUT}/cached-${NAME}.txt")"
    PLAIN_BEST="$(best "${OUT}/plain-${NAME}.txt")"
    CACHED_BEST="$(best "${OUT}/cached-${NAME}.txt")"
    SPEEDUP="$(awk -v a="${PLAIN_MEDIAN}" -v b="${CACHED_MEDIAN}" 'BEGIN {if (b > 0) printf "%.1fx", a/b; else print "n/a"}')"

    printf '%-18s %-12s %-12s %-12s %-12s %-12s\n' \
        "${NAME}" "${PLAIN_MEDIAN}" "${CACHED_MEDIAN}" "${SPEEDUP}" "${PLAIN_BEST}" "${CACHED_BEST}"
done

note ""
note "== the size of the cache =="
du -sh "${CACHE}" 2>/dev/null || true
ls -1 "${CACHE}" 2>/dev/null | wc -l | xargs printf 'files: %s\n'

note ""
note "== the raw times =="
for entry in "${PATHS[@]}"; do
    NAME="${entry%%:*}"
    note "${NAME} without the cache: $(tr '\n' ' ' < "${OUT}/plain-${NAME}.txt")"
    note "${NAME} with the cache:    $(tr '\n' ' ' < "${OUT}/cached-${NAME}.txt")"
done
