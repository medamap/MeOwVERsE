# TOWER-7-DISCLOSURE-3 — the ticket page reads the instruction from the oldest entry: fix it

Ticket: (assigned at registration). Milestone: TOWER-M1. Production defect, found by the
auditor's production measurement on 2026-12-16 after the CSCP payload extension landed.

## The defect (measured, with the ground truth — do not re-diagnose)

- The CSCP node re-published every ticket with its full instruction text in the payload
  (production entry for TEM-0407 at watermark 866 carries `instruction`, 4,516 chars) and
  every milestone with its `note`. Milestone notes render on the production front.
  Ticket instructions do not — neither in the JSON projection nor in the HTML.
- The cause is in the front projection, not in the data:
  `ProjectionService::ticketProjection()` builds the ticket page from
  `ILedgerRepository::ticketEntryOf()`, which returns the OLDEST ticket entry (the entry
  that registered the ticket — its documented identity semantics), and
  `instructionOf()` reads `payload['instruction']` from that entry alone. A published
  instruction arrives in a LATER entry, so it never reaches the page.
- The codebase's own convention for carried fields is `stateOfTicket()`: scan the
  ticket's entries in watermark order and let the NEWEST entry that carries the field
  win. The milestone note renders because its path follows that shape. The instruction
  is the one field that does not.

## The fix

1. Resolve the ticket's instruction with the `stateOfTicket` semantics: the newest
   ticket entry that carries a non-empty `instruction` in its payload wins. Put the
   resolution where it mirrors `stateOfTicket` (a repository accessor on
   `ILedgerRepository` / `SqliteLedgerRepository` is the house shape), and have
   `ticketProjection()` use it.
2. Keep the disclosure gating exactly as it is: the instruction is carried only for an
   authenticated viewer, only at `full_open`, and only on the ticket's own page (lists
   still carry none). `instructionOf()`'s level/auth checks stay the single gate.
3. Do not change `ticketEntryOf()` or the identity fields the page takes from it
   (id, created_at, title, watermark). This ticket is the instruction only.
4. The C# tower is out of scope (its disclosure copy ticket inherits this note).

## Fixtures and smokes (the gap that let this through)

- The conformance fixtures only ever published a ticket in ONE entry, instruction
  included from birth — the production shape (instruction arriving in a second entry)
  was never exercised. Add a conformance case: a ticket published in two entries, the
  instruction only in the second; at `full_open` an authenticated viewer sees it on the
  ticket page, an anonymous viewer and lower levels do not. Fixture version 1.6.1;
  record the case in `tests/conformance/fixtures/conformance.md`. The harness's
  StubTower must agree with the case, as always.
- Extend `tools/test_front_levels.sh` with the same two-entry scenario (a second push
  that adds the instruction to an existing ticket, then the authenticated ticket page
  shows it), following the file's existing style. Remember the file's pushes must use
  the seeded boss token and its acceptance checks must count `"status":"accepted"`.

## Verification (all of it, on a fresh database where the suite requires one)

- `php -l` on the touched files.
- `bash tools/test_front_levels.sh` (the extended smoke, all sections green).
- `tools/test_front_pages.sh`, `tools/test_front_login.sh`, `tools/test_front_theme.sh`
  (and `tools/test_front_header.sh` if it exists by then).
- The conformance suite against the PHP tower on a fresh database (131 cases at 1.6.0,
  plus the new case) and the harness `--self-test`.

## Working rules

- Every bash command begins with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- No verification code outside the repository; if a library fact is needed, write it in
  the report as an open item instead of probing outside.
- Do not commit, push or merge.
- Write the worker report to `docs/instructions/TOWER-7-DISCLOSURE-3_worker-report.md`:
  the change, the new fixture case, and the measured results of every verification.
