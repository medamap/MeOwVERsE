# TOWER-2-CS instruction (MCT-0021)

Two parts. Part 1 mirrors the TOWER-2-PHP deepening in the C# tower. Part 2 adds the kk client verbs (C#-only, per ドメイン設計 9.2). References: the PHP implementation, its worker report (`docs/instructions/TOWER-2-PHP_worker-report.md`), `docs/tower/TOWER_spec.md`, `docs/tower/TOWER_domain_design.md`. The conformance fixtures are already extended (v1.2.0, 69 cases) — do not modify them, `docs/tower/conformance.md`, or the PHP code.

## Part 1 — C# tower Push mirror (`src/Tower/`)

Current state (auditor-verified): against fixtures 1.2.0 the C# tower passes 65/69. The 4 failing cases:

- `push.reject.expected_version_stale` — expected rejected, observed accepted
- `push.accept.expected_version_current` — expected accepted, observed rejected
- `push.reject.expected_version_missing` — expected rejected, observed accepted
- `push.idempotent.resend_after_acceptance` — expected duplicate, observed rejected

Root causes (PHP report §7; verify yourself): the ticket version never advances (`SqliteLedgerRepository.RecordTicket`'s ON CONFLICT updates only domain_id), so expected-version optimistic concurrency is vacuous; the version check in `src/Tower/Application/Push/PushService.cs` (around lines 124-134) has no advancement and does not require expected_version on state transitions.

Implement, mirroring the PHP semantics exactly:

1. **Ticket version advancement**: an accepted state-transition entry advances the ticket's version by 1, inside the same transaction as the ledger append. Version only moves forward; re-pushing a ticket definition entry must NOT reset it. (PHP reference: `TicketVersion`, `advanceTicketVersion()`, `recordStateTransition()`.)
2. **Missing expected_version**: a state-transition entry without `expected_version` is rejected per-entry with reason `missing_expected_version`; a non-integer expected_version gets the same reason. Version checks apply ONLY to state-transition kinds. A transition naming an unknown ticket is `invalid_entry`. (Decided items `tower-ticket-version-v1`, `tower-expected-version-required-v1` in conformance.md §7.2.)
3. **Malformed entries**: id empty, kind empty/unknown, sha256 missing, or payload not a JSON object → per-entry rejection `invalid_entry`, never a whole-batch failure (except a body whose entry is not a JSON object at all). The malformation check runs BEFORE idempotency (decided item `tower-invalid-entry-v1`). Align the C# side where it differs.

## Part 2 — kk client verbs (C#-only)

Add node-side client verbs to the kk CLI (follow the existing command conventions in `src/Cli` / `src/KittenKitten`) so a node can work against a tower — the SAME protocol against the C# tower and the PHP tower alike:

- **push verb**: send the node's held (unsent) entries to the tower's push endpoint. Mark an entry sent only when the tower accepts it (or collapses it as duplicate). Rejected entries stay held, with the tower's rejection reason recorded client-side where the operator can see it.
- **pull verb**: fetch entries since the client's stored watermark for that repository, apply them into the local replica in order, and advance the stored watermark only after successful application. A failed application must leave the watermark untouched so the next pull retries the same range.
- **Unsent holding**: entries created locally are held for sending and resent idempotently (the tower collapses resends by entry id). **The kk schema (v27) must NOT change.** Keep client state (per-repository watermark, unsent marks, rejection notes) in a sidecar store outside the ticket schema (for example a separate small store under the project's MewMew folder) and justify the choice in the report. If you conclude a schema change is genuinely required, STOP part 2 at that point, write the analysis into the report as an escalation, and finish part 1.
- **Tokens**: read the actor token from an environment variable (name it in the report). Never write token values to disk, logs, or the report.
- Verb names and options are yours to choose, consistent with kk's existing style; document the exact commands in the report — the auditor will run them.

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- For dotnet, set `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`.
- Conformance runs always use a **fresh database** (both towers and local replicas).
- Do not commit, push, or merge.

## Completion conditions (all required)

1. Part 1: start the C# tower (seeded, fresh DB) and run the full conformance harness from the repo root; iterate until **69/69**.
2. Run `--self-test` (207/207 expected) and the full existing test suites (Domain, Contract, and every other suite in the solution — the kk changes in part 2 touch shared code); all must stay green. Record totals.
3. Part 2 round-trip demonstration, against BOTH towers (C# and PHP), recorded in the report with the exact commands and observed outputs: create entries on a local node → push → pull them into a second fresh replica → the replica's state matches; then create an entry while "offline" (tower down), bring the tower up, resend → accepted once; resend again → collapsed as duplicate, no double application.
4. Write the worker report to `docs/instructions/TOWER-2-CS_worker-report.md` containing: part 1 changes per item (files and approach), the harness result, the suite totals, the part 2 design (verb names/options, where client state lives and why, how unsent/rejected handling works), the round-trip evidence for both towers, any divergence from the PHP semantics (or an explicit statement that there are none), and anything left unresolved or escalated. If you stop early for any reason, write progress and what remains into the same file before stopping.
