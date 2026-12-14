# TOWER-3-CS instruction (MCT-0023)

Mirror the TOWER-3-PHP deepening (accepted in MCT-0022) in the C# tower under `src/Tower/`. The PHP implementation and its worker report (`docs/instructions/TOWER-3-PHP_worker-report.md`) are your primary references. The conformance fixtures are already extended (v1.3.0, 80 cases) — do not modify them, `docs/tower/conformance.md`, the PHP code, or the kk client (`src/KittenKitten/`).

## What the PHP round found and fixed (mirror all of it)

1. **lease-extend did not exist.** Add the dedicated operation in the decided form (conformance.md §7.3): `POST /{name}.mewmew/api/v1/lease-extend` with `queue_item_id` + `claim_epoch`; extension moves the expiry forward and does NOT move the claim_epoch; refusal codes `lease_epoch_required` / `lease_not_found` / `lease_not_held` / `stale_claim_epoch` with HTTP 409 and the standard error envelope. The new expiry is max(current expiry, now) + one lease duration (an extension never shortens a lease).
2. **select-and-lease was not atomic.** The claim must be ONE repository operation in ONE transaction that takes the write lock BEFORE reading candidates (the PHP side needed `BEGIN IMMEDIATE`; find the equivalent for the C# SQLite stack — a deferred transaction that reads first has the same race). Inside the transaction: read candidates → assign the claim epoch → append the claim entry → grant the lease → record the ticket's epoch.
3. **The active-lease shortcut bypassed destination and scope filters.** The shortcut (returning an already-held lease) may only fire for a lease that matches the request's destination (role/actor pool) AND is inside the caller's scope. An actor may hold several leases: scan all of them, not just the newest.
4. **Fencing covered only one operation.** Every operation carrying a claim_epoch is fenced: an epoch below the ticket's current epoch is rejected with `stale_claim_epoch` (this includes lease-extend and push-carried reports alike).
5. **Expiry hook semantics (as implemented in PHP):** the test hook expires ALL currently held leases (this is the recorded clarification of decided item `tower-lease-expiry-hook-v1`; match it exactly so both towers behave identically).

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- For dotnet, set `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`.
- Conformance runs always use a **fresh database**.
- Do not commit, push, or merge.

## Completion conditions (all required)

1. Start the C# tower (seeded, fresh DB) and run the full conformance harness from the repo root; iterate until **80/80**. Record the final counts.
2. Demonstrate dequeue atomicity on the C# tower with a parallel probe equivalent to the PHP one (16 parallel claims over 16 items must yield 16 distinct items and 16 distinct epochs); a small script in `tools/` is fine. Record the output in the report.
3. Run `--self-test` (240/240 expected) and the full existing suites (Domain, Contract, E2E); all green, totals recorded.
4. Write the worker report to `docs/instructions/TOWER-3-CS_worker-report.md` containing: what you changed per item above (files and approach, incl. how you took the write lock before reading), the harness result, the atomicity probe output, the suite totals, any divergence from the PHP semantics (or an explicit statement that there are none), and anything left unresolved. If you stop early for any reason, write progress and what remains into the same file before stopping.
