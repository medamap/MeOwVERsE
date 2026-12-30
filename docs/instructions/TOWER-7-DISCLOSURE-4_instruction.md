# TOWER-7-DISCLOSURE-4 — one ticket, one milestone: make re-publishing overwrite in the front

Ticket: (assigned at registration). Milestone: TOWER-M1. Production defect, found by the
boss on 2026-12-16 and measured by the auditor the same night.

## The defect (measured ground truth — do not re-diagnose)

After the CSCP node's payload-extension re-publish, the production ledger holds 872
entries: **836 ticket entries for 413 distinct tickets** and **33 milestone entries for
16 distinct (domain, slug) pairs**. The front shows the entry counts: the domain page
reads "836 tickets" and lists 33 milestone cards, m6 among them twice.

- `ILedgerRepository::tickets()` returns EVERY ticket entry, and the projection walks
  them per entry (the aggregates and the list paths in `ProjectionService`). Some
  accessors merge a ticket's entries (`stateOfTicket`, `labelsOfTicket`,
  `milestoneOfTicket` — newest entry carrying the field wins), so a ticket's state looks
  right while it is still counted and listed once per entry.
- The milestone cards on the domain page are built per milestone entry, not per
  distinct (domain_id, slug).
- The publish contract has always been "the newest entry is the current state;
  re-publishing updates in place" — the front never implemented that identity collapse
  for counts, lists and milestone cards. The conformance fixtures never published the
  same ticket or milestone twice, so nothing caught it. (The original backfill itself
  already contained strays — milestone m1 twice, TEM-0407 once under tenant-open —
  harmless once the front collapses identities, which is the point of this fix.)
- Sibling ticket MCT-0034 (instruction read from the newest entry) lands first; this
  ticket generalises the same principle to identity. Build on its result.

## The fix

1. **Distinct identities everywhere.** In every front path — the aggregates/vitals, the
   domain page, the milestone page, the ticket lists, JSON and HTML alike — a ticket
   appears exactly once (by ticket_id within its subtree) and a milestone appears
   exactly once (by domain_id + slug). Walk the projection and the repository
   accessors it uses, and fix every per-entry leak you find; list them in the report.
2. **Merged fields, newest-carrying wins.** A collapsed ticket/milestone takes each of
   its fields (state, labels, milestone assignment, title, display name, note,
   instruction) from the newest entry that carries that field — the `stateOfTicket`
   semantics, applied uniformly. An entry that omits a field does not erase it.
   This includes the milestone page's own progress note and the milestone shown on a
   ticket page: on production today, `@m6` carries its note in the ledger (343 chars,
   visible in the JSON projection) yet the milestone page renders no note section,
   because that path reads the note from the milestone's oldest entry — the same
   disease MCT-0034 fixes for the ticket instruction. After this ticket, the
   milestone page shows the note of the newest entry that carries one, under the
   existing disclosure gating.
3. **Counts follow identities.** The vitals and per-milestone counts count distinct
   tickets in their merged current state. The milestone count in the page headers
   counts distinct milestones.
4. Nothing changes in the ledger, the API, or the publish path: entries stay
   append-only; the collapse is a read-side rule of the front.

## Fixtures and smokes (the gap that let this through)

- Add conformance cases: (a) the same ticket published twice — the second entry changes
  the state and adds the instruction — the front shows ONE ticket with the newest
  state, the domain vitals count it once, and the ticket page shows the instruction
  under the MCT-0034 rules; (b) the same milestone published twice — the second adds
  the note — the domain page shows ONE card for it, with the note under the existing
  disclosure rules. Fixture version 1.6.2; record the cases in
  `tests/conformance/fixtures/conformance.md`. The harness's StubTower must agree.
- Extend `tools/test_front_levels.sh` (or the pages smoke, where it fits better — say
  which and why in the report) with the double-publish shape: publish one ticket
  twice, then assert the domain vitals count it once.

## Verification (all of it, fresh database where the suite requires one)

- `php -l` on the touched files.
- `bash tools/test_front_levels.sh`, `tools/test_front_pages.sh`,
  `tools/test_front_login.sh`, `tools/test_front_theme.sh`,
  `tools/test_front_header.sh` — all green.
- The conformance suite against the PHP tower on a fresh database (132 cases at
  1.6.1 plus the new cases) and the harness `--self-test`.

## Working rules

- Every bash command begins with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- No verification code outside the repository; if a library fact is needed, write it in
  the report as an open item instead of probing outside.
- Do not commit, push or merge.
- Write the worker report to `docs/instructions/TOWER-7-DISCLOSURE-4_worker-report.md`:
  every per-entry leak found and fixed, the new fixture cases, and the measured results
  of every verification.
