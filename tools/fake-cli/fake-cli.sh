#!/bin/sh
# Deterministic CLI fixture. No real CLI, credentials, network, or persisted sessions.
set -eu
operation=${1:-}
shift
scenario=success
session_id=
model=fake-model
ticket=
instruction=
sandbox=
prompt=
while [ "$#" -gt 0 ]; do
    [ "$#" -ge 2 ] || exit 64
    case "$1" in
        --scenario) scenario=$2 ;;
        --session-id) session_id=$2 ;;
        --model) model=$2 ;;
        --ticket-id) ticket=$2 ;;
        --instruction) instruction=$2 ;;
        --sandbox) sandbox=$2 ;;
        --prompt) prompt=$2 ;;
        *) exit 64 ;;
    esac
    shift 2
done
# Escape request values independently; shell arguments never become shell code.
quote() {
    # A sentinel preserves trailing newlines, which awk otherwise consumes.
    printf '%s_' "$1" | /usr/bin/awk '
        { if (NR > 1) value = value "\n"; value = value $0 }
        END {
            value = substr(value, 1, length(value) - 1)
            printf "\""
            for (i = 1; i <= length(value); i++) {
                c = substr(value, i, 1)
                if (c == "\\") printf "\\\\"
                else if (c == "\"") printf "\\\""
                else if (c == "\n") printf "\\n"
                else if (c == "\t") printf "\\t"
                else if (c == "\r") printf "\\r"
                else printf "%s", c
            }
            printf "\""
        }'
}
printf '{"type":"request.received","operation":%s,"session_id":%s,"model":%s,"ticket":%s,"instruction":%s,"sandbox":%s,"prompt":%s,"cwd":%s}\n' \
    "$(quote "$operation")" "$(quote "$session_id")" "$(quote "$model")" "$(quote "$ticket")" \
    "$(quote "$instruction")" "$(quote "$sandbox")" "$(quote "$prompt")" "$(quote "$PWD")"
fail() { printf '{"type":"error","message":"%s"}\n' "$1" >&2; exit 1; }
case "$scenario" in
    auth-error) fail 'authentication failed' ;;
    quota-exceeded) fail 'quota exceeded' ;;
    context-exceeded) fail 'context window exceeded' ;;
    model-unavailable) fail 'model unavailable' ;;
    network-error) fail 'network error' ;;
    sandbox-error) fail 'sandbox denied' ;;
    unknown-crash) fail 'unexpected fixture crash' ;;
    success|no-session-id|garbled-session-id|interruptible|quota-after-start|auth-after-start) ;;
    *) fail 'unknown scenario' ;;
esac
if [ "$operation" = probe ]; then
    printf '{"type":"probe.completed","result":{"cliKind":"fake","version":"1.0.0","authStatus":"valid","models":["fake-model","fake-model-secondary"],"probedAt":"%s","rawSummary":"deterministic fake CLI"}}\n' "$(/bin/date -u '+%Y-%m-%dT%H:%M:%SZ')"
    exit 0
fi
case "$model" in fake-model|fake-model-secondary|opencode/*|anthropic/*|any-provider/*) ;; *) fail 'model unavailable' ;; esac
# A known fixture session, not a latest-session alias or a persistent session store.
known_id=11111111-2222-4333-8444-555555555555
case "$operation" in
    spawn) ;;
    resume) [ "$session_id" = "$known_id" ] || fail 'session not found' ;;
    *) fail 'unknown operation' ;;
esac
case "$scenario" in
    no-session-id) ;;
    garbled-session-id) printf '{"type":"thread.started","thread_id":"broken-session-id"}\n' ;;
    *) printf '{"type":"thread.started","thread_id":"%s"}\n' "$known_id" ;;
esac
case "$scenario" in
    quota-after-start) fail 'quota exceeded' ;;
    auth-after-start) fail 'authentication failed' ;;
esac
printf '{"type":"item.completed","item":{"type":"agent_message","text":"fake work output"}}\n'
if [ "$scenario" = interruptible ]; then
    # Adapter interruption forcibly terminates this process tree, including sleep.
    while :; do /bin/sleep 1; done
fi
printf '{"type":"turn.completed"}\n'
