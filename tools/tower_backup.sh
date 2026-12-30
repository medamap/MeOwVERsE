#!/bin/sh
#
# The backup tooling of the tower (MCT-0026, TOWER-5, deliverable 3).
#
# The script operates on the SQLite database of a tower. It has three subcommands:
#
#   full    <db> <outdir>              a consistent copy of the whole database, plus a .sha256
#   diff    <db> <since-watermark> <outfile>   the entries after the watermark, as JSON lines
#   restore <full-backup> [diff-file] <target-db>   the copy, and then the replay of the patch
#
# ---------------------------------------------------------------------------
# The watermark semantics the script relies on
# ---------------------------------------------------------------------------
#
# The ledger of a repository is APPEND ONLY (spec 3.3, domain design 4.1): an accepted entry is
# never changed and never removed. The tower assigns the watermark of an entry when it accepts it,
# and the counter is a single monotone integer per repository:
#
#   - the counter of a repository starts at 0 and moves forward by exactly 1 for every accepted
#     entry, inside the same transaction as the acceptance,
#   - two writers of the same repository therefore never receive the same watermark,
#   - the watermark of an entry therefore tells its position in the ledger of its repository,
#   - the watermarks are DENSE: the accepted entries of a repository carry 1, 2, 3, ... without a
#     gap, because the counter moves only when an entry is accepted.
#
# The watermark is PER REPOSITORY, not global: two repositories of the same tower both start at 1.
# The "since" watermark of the diff subcommand is therefore read per repository: the diff exports
# the entries of every repository whose watermark is greater than the given one.
#
# The head watermark of a repository (the counter itself) is the value the diff uses as the base
# of the patch: it is the state the repositories are rolled back to before the patch is replayed,
# so that the replay of the entries in watermark order reproduces the original watermarks.
#
# The differential patch is a JSON LINES file: one JSON document per line, no enclosing array and
# no document separator. The first line is the header, which names the format and the base of the
# replay; the lines after it are the entries. The order of the lines is the order of the
# watermarks, per repository.
#
# The patch carries the RAW rows of the entries table, so that a restore reproduces the ledger
# exactly: the id, the kind, the ticket, the actor, the instant, the payload, the sha256 and the
# attribution of the domain. The derived tables of the ledger (the names, the nodes of the
# domains, the domains of the tickets, the visibility rules and the versions of the tickets) are
# NOT part of the patch: the restore rebuilds them with the operation of the tower itself
# (SqliteLedgerRepository::append()), so the rules of the tower are not copied into this script.
#
# ---------------------------------------------------------------------------
# The tools the script needs
# ---------------------------------------------------------------------------
#
#   sqlite3   the SQLite command line client. The script uses its ".backup" command for the full
#             copy, because ".backup" takes a read lock on the source and writes a consistent
#             image of it, even while another process writes to the tower.
#   php       the PHP command line interpreter, for the replay of the patch (the helper
#             tools/tower_backup_replay.php).
#   sha256sum or shasum -a 256   the digest of the full copy.
#
# The script is POSIX shell: it runs under /bin/sh.
#
set -eu

PROGRAM_NAME="tower_backup"
FORMAT_ID="tower-ledger-diff-v1"

# The exit code of a refused run.
EXIT_REFUSED=1

# The exit code of a misuse of the command line.
EXIT_USAGE=2

usage() {
    cat <<'USAGE'
Usage:
  tower_backup.sh full    <db> <outdir>
  tower_backup.sh diff    <db> <since-watermark> <outfile>
  tower_backup.sh restore <full-backup> [diff-file] <target-db>
USAGE
}

fail() {
    printf '%s: %s\n' "${PROGRAM_NAME}" "$1" >&2
    exit "${EXIT_REFUSED}"
}

# The root of the repository the script runs from.
SCRIPT_DIRECTORY=$(cd "$(dirname "$0")" && pwd)
REPOSITORY_ROOT=$(cd "${SCRIPT_DIRECTORY}/.." && pwd)
REPLAY_HELPER="${SCRIPT_DIRECTORY}/tower_backup_replay.php"

# Whether the sqlite3 command line client is there.
require_sqlite3() {
    if ! command -v sqlite3 > /dev/null 2>&1; then
        fail "the sqlite3 command line client is not installed"
    fi
}

# Whether php is there.
require_php() {
    if ! command -v php > /dev/null 2>&1; then
        fail "the php command line interpreter is not installed"
    fi
}

# The digest of a file, as a lowercase hexadecimal sha256.
sha256_of() {
    if command -v sha256sum > /dev/null 2>&1; then
        sha256sum "$1" | cut -d ' ' -f 1
        return 0
    fi
    if command -v shasum > /dev/null 2>&1; then
        shasum -a 256 "$1" | cut -d ' ' -f 1
        return 0
    fi
    fail "neither sha256sum nor shasum is installed"
}

# The instant, as an ISO 8601 UTC stamp.
now_stamp() {
    date -u '+%Y-%m-%dT%H:%M:%SZ'
}

# ---------------------------------------------------------------------------
# full <db> <outdir>
#
# A consistent copy of the whole database, plus a .sha256 sidecar next to it.
#
# The copy is made with the ".backup" command of the sqlite3 client, which reads the source under
# a lock and writes a consistent image of it, even while the tower writes to the database. When
# the client has no ".backup" (an old build), the script falls back to a checkpoint of the
# write ahead log followed by a plain copy of the file.
# ---------------------------------------------------------------------------
command_full() {
    if [ "$#" -ne 2 ]; then
        usage >&2
        exit "${EXIT_USAGE}"
    fi
    database=$1
    outdir=$2

    require_sqlite3

    if [ ! -f "${database}" ]; then
        fail "the database does not exist: ${database}"
    fi
    if [ ! -d "${outdir}" ]; then
        fail "the output directory does not exist: ${outdir}"
    fi

    stamp=$(date -u '+%Y%m%dT%H%M%SZ')
    name=$(basename "${database}")
    target="${outdir}/${name}.${stamp}.full.sqlite"
    sidecar="${target}.sha256"

    if sqlite3 "${database}" ".backup '${target}'" > /dev/null 2>&1 \
        && [ -s "${target}" ]; then
        method="sqlite3 .backup"
    else
        # The fallback: a checkpoint folds the write ahead log into the database file, so that the
        # plain copy of the file is the whole database.
        rm -f "${target}"
        sqlite3 "${database}" "PRAGMA wal_checkpoint(TRUNCATE);" > /dev/null 2>&1 || true
        cp "${database}" "${target}"
        method="checkpoint and copy"
    fi

    digest=$(sha256_of "${target}")
    printf '%s  %s\n' "${digest}" "$(basename "${target}")" > "${sidecar}"
    chmod 0600 "${target}" "${sidecar}"

    printf 'backup:   %s\n' "${target}"
    printf 'sha256:   %s\n' "${sidecar}"
    printf 'digest:   %s\n' "${digest}"
    printf 'method:   %s\n' "${method}"
    printf 'taken_at: %s\n' "$(now_stamp)"
}

# ---------------------------------------------------------------------------
# diff <db> <since-watermark> <outfile>
#
# The entries whose watermark is greater than the given one, as JSON lines.
#
# The header of the patch names the base of the replay: the head watermark of every repository at
# the moment the patch was taken. The lines after the header are the entries, in the order of
# their watermarks.
# ---------------------------------------------------------------------------
command_diff() {
    if [ "$#" -ne 3 ]; then
        usage >&2
        exit "${EXIT_USAGE}"
    fi
    database=$1
    since=$2
    outfile=$3

    require_sqlite3

    if [ ! -f "${database}" ]; then
        fail "the database does not exist: ${database}"
    fi
    case "${since}" in
        ''|*[!0-9]*) fail "the since watermark must be a non negative integer: ${since}" ;;
    esac

    outdir=$(dirname "${outfile}")
    if [ ! -d "${outdir}" ]; then
        fail "the directory of the output file does not exist: ${outdir}"
    fi

    # The base of the replay: the head watermark of every repository. The head watermark of a
    # repository whose entries are all older than the since watermark is its own head watermark
    # and not the since watermark, because the counter of the repository is what the replay rolls
    # back to.
    base_json=$(sqlite3 "${database}" \
        "SELECT json_group_object(name, json_object('base_head_watermark', head_watermark)) FROM repositories;")

    # The header line.
    {
        printf '{"type":"diff-header","format":"%s","since_watermark":%s,"repositories":%s}\n' \
            "${FORMAT_ID}" "${since}" "${base_json}"
    } > "${outfile}"

    # The entries. The payload is stored as the JSON value it is, so that the patch stays JSON
    # lines and the restore can hand the payload to the tower as it was.
    sqlite3 "${database}" \
        "SELECT json_object(
                    'type', 'entry',
                    'repository', repository,
                    'id', id,
                    'watermark', watermark,
                    'kind', kind,
                    'ticket_id', ticket_id,
                    'actor_id', actor_id,
                    'created_at', created_at,
                    'payload', json(payload),
                    'sha256', sha256,
                    'domain_id', domain_id)
           FROM entries
          WHERE watermark > ${since}
          ORDER BY repository, watermark;" >> "${outfile}"

    chmod 0600 "${outfile}"

    entries=$(grep -c '"type":"entry"' "${outfile}" || true)
    printf 'diff:     %s\n' "${outfile}"
    printf 'since:    %s\n' "${since}"
    printf 'entries:  %s\n' "${entries}"
    printf 'taken_at: %s\n' "$(now_stamp)"
}

# ---------------------------------------------------------------------------
# restore <full-backup> [diff-file] <target-db>
#
# The copy of the full backup into the target database, and then the replay of the patch when one
# is given.
#
# The target database is replaced by the copy, so that a restore is a restore and not a merge into
# whatever the target held. The replay goes through the tower's own append operation, so the
# watermarks of the replayed entries are the ones of the original run and the derived tables of
# the ledger are rebuilt by the tower.
# ---------------------------------------------------------------------------
command_restore() {
    if [ "$#" -lt 2 ] || [ "$#" -gt 3 ]; then
        usage >&2
        exit "${EXIT_USAGE}"
    fi

    if [ "$#" -eq 2 ]; then
        backup=$1
        target=$2
        diff_file=""
    else
        backup=$1
        diff_file=$2
        target=$3
    fi

    require_sqlite3

    if [ ! -f "${backup}" ]; then
        fail "the full backup does not exist: ${backup}"
    fi
    if [ -n "${diff_file}" ] && [ ! -f "${diff_file}" ]; then
        fail "the differential patch does not exist: ${diff_file}"
    fi

    target_directory=$(dirname "${target}")
    if [ ! -d "${target_directory}" ]; then
        fail "the directory of the target database does not exist: ${target_directory}"
    fi

    # The digest of the backup is checked against its sidecar, when the sidecar is there.
    sidecar="${backup}.sha256"
    if [ -f "${sidecar}" ]; then
        expected=$(cut -d ' ' -f 1 < "${sidecar}")
        actual=$(sha256_of "${backup}")
        if [ "${expected}" != "${actual}" ]; then
            fail "the digest of the backup does not match its sidecar: ${backup}"
        fi
        printf 'digest:   %s (checked against the sidecar)\n' "${actual}"
    fi

    # The copy replaces the target. The write ahead log of the old target is removed with it, or
    # the restored database would be read together with the log of the old one.
    rm -f "${target}" "${target}-wal" "${target}-shm" "${target}-journal"
    cp "${backup}" "${target}"
    chmod 0600 "${target}"
    printf 'restored: %s\n' "${target}"

    if [ -n "${diff_file}" ]; then
        require_php
        if [ ! -f "${REPLAY_HELPER}" ]; then
            fail "the replay helper is missing: ${REPLAY_HELPER}"
        fi
        php "${REPLAY_HELPER}" "${target}" "${diff_file}"
        printf 'patch:    %s\n' "${diff_file}"
    fi

    # The state of the restored database.
    sqlite3 "${target}" \
        "SELECT 'watermark: ' || COALESCE(MAX(head_watermark), 0) FROM repositories;
         SELECT 'entries:   ' || COUNT(*) FROM entries;"
    printf 'restored_at: %s\n' "$(now_stamp)"
}

# ---------------------------------------------------------------------------
# The entry point
# ---------------------------------------------------------------------------
if [ "$#" -lt 1 ]; then
    usage >&2
    exit "${EXIT_USAGE}"
fi

subcommand=$1
shift

case "${subcommand}" in
    full) command_full "$@" ;;
    diff) command_diff "$@" ;;
    restore) command_restore "$@" ;;
    -h|--help|help) usage ;;
    *) usage >&2; exit "${EXIT_USAGE}" ;;
esac

exit 0
