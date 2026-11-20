# Fake CLI

`fake-cli.sh <spawn|resume|probe> --scenario <name> [options]` runs with macOS's
system `/bin/sh`, `awk`, `date`, and `sleep`. It performs no network calls and
does not launch an agent CLI. Keep its executable bit when checking out.

Options: `--ticket-id`, `--instruction`, `--sandbox`, `--model`, `--prompt`,
`--session-id`. Each takes one argument. The working directory is the process cwd.
`request.received` echoes the arguments as JSON for contract tests.

Scenarios: `success`, `no-session-id`, `garbled-session-id`, `auth-error`,
`quota-exceeded`, `context-exceeded`, `model-unavailable`, `network-error`,
`sandbox-error`, `unknown-crash`, `interruptible`.
Errors are emitted on stderr with exit status 1. Missing/garbled IDs exit normally
but violate the spawn protocol. `interruptible` emits an ID and runs until killed.
Probe returns a `probe.completed` event; failure scenarios also apply to probe.

The fixture's sole existing session is `11111111-2222-4333-8444-555555555555`.
Resume must explicitly pass that ID; other IDs fail without issuing a new ID.
Both spawn and resume emit `thread.started.thread_id`. Only `fake-model` and
`fake-model-secondary` are available; any other model fails without fallback.
This deterministic fixture does not simulate persistence or unique parallel sessions.

`FakeWorkerAdapter` accepts a default `FakeCliInvocation` and per-call overrides
for script path and scenario. Successful spawn/resume returns at ID capture;
await `SpawnResult.Completion` for exit status, output, and post-start errors.
`InterruptAsync` kills the process tree and waits for termination; it is a forced
stop, not a claim of graceful agent shutdown. Dispose the adapter asynchronously
to terminate outstanding fixture processes. Cancellation terminates the process
and propagates `OperationCanceledException`.

`CodexSessionIdCapture` is reusable by the future Codex adapter. It accepts only
UUID-form IDs from `thread.started`; arbitrary output, malformed IDs, and
conflicting IDs cannot establish a valid continuation. A conflict after a valid
start is a completion failure. An ID already running on this adapter is rejected.

`Infrastructure/error-patterns.json` is copied to build and publish output by the
AgentDispatch project. Format: version 1, ordered rules containing `kind` and
literal case-insensitive `patterns`. First matching rule wins; failed executions
without a match use `unknown`. Evidence retains the last 8192 characters.
