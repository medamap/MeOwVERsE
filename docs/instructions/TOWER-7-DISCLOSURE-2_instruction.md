# TOWER-7-DISCLOSURE-2 instruction — same-subject rules: newest wins (PHP tower first)

Ticket: MCT-0031 (TOWER-7-DISCLOSURE-2). Worker: implement exactly this.
Do not commit, push, or merge. PHP tower only (src/TowerPhp) plus the
spec texts, the conformance fixtures and the harness reference stub.
The C# tower (src/Tower) is NOT touched; it follows in its own ticket.

Prerequisite: MCT-0030 (TOWER-7-DISCLOSURE) is accepted and merged.

## The problem (measured on production, 2026-12-16)

The root domain of the production repository cscp holds two
visibility rules for the same subject: `public` (watermark 3) and
`full_open` (watermark 441, registered to raise the level). The
evaluator resolves several rules for the SAME subject by "the more
closed side wins" (spec 9.3, a rule from the binary public/private
era), so the level can be lowered by adding a rule but never raised.
A level that can never be raised makes the boss's per-occasion
setting ("this time FullOpen") impossible.

## The change (boss ruling, 2026-12-16)

- Rules that match the same subject (same subject type AND same
  subject value) at the winning step of the ladder are a SETTING
  CHANGE, not a conflict: **the newest rule wins** — the one with the
  highest watermark (latest in ledger order).
- Everything else is unchanged: the ladder (ticket > label >
  milestone > domain > closest ancestor), inheritance, the anonymous
  cap at summary_open, `private` as a visibility cut (a newest rule
  may set or lift it like any other value), unknown values failing
  closed to private.
- Implementation notes: VisibilityRule must know its rule's ledger
  order (watermark). If it does not carry it today, extend it
  minimally where the rules are loaded (ProjectionService) so
  VisibilityEvaluator::decide() can pick the newest match. Keep the
  evaluator pure (no I/O).

## Spec texts (part of the deliverable)

- docs/tower/TOWER_spec.md section 9.3: amend the conflict sentence —
  conflicts BETWEEN subjects follow the ladder and the more closed
  side; several rules for the SAME subject are a setting change and
  the newest entry wins.
- docs/tower/TOWER_domain_design.md (the chapter restating 9.3): the
  same amendment, worded consistently.
- docs/tower/conformance.md: record the change and the new fixture
  version.

## Conformance fixtures

- Bump the fixture version (the 1.4.0 -> 1.5.0 practice: any golden
  change gets a new version; use 1.6.0).
- Find the existing case(s) that pin "same subject, more closed wins"
  and rewrite them to pin the new semantics. Add cases: a later rule
  RAISES a subject's level (public then full_open) and a later rule
  LOWERS it (full_open then full_closed), for both the JSON
  projection and the rules evaluation cases if both exist.
- The harness reference stub (StubTower) implements the same
  newest-wins rule so the self-test stays meaningful.
- The PHP tower passes the updated suite on a fresh DB; the harness
  self-test stays green.

## Smoke

Extend tools/test_front_levels.sh with a re-setting scenario on the
seeded tower: set a domain to summary_open, then push a NEWER
full_open rule for the same domain and show the authenticated viewer
now sees the instruction while the anonymous viewer stays capped;
then push a newer full_closed rule and show the node drops to
vitals only. All existing sections stay green.

## Production consequence (do not touch production in this ticket)

After this ticket is accepted and deployed, the already-registered
full_open rule for the cscp root domain (watermark 441, the newest
for that subject) takes effect by itself. The auditor verifies it on
production.

## Verification (all required)

- The updated conformance suite green on a fresh DB, self-test green.
- tools/test_front_levels.sh (extended) green; pages/login/theme
  smokes green; C# suites green (untouched code, regression proof).
- php -l clean.

## Rules

- Every bash command starts with `cd <repo absolute path> && `.
- Verification code lives inside the repository only, never create or
  inspect anything outside it.
- If a library fact is needed and cannot be checked inside the repo,
  write it in the report as an open question instead of investigating
  outside.

## Report

Write docs/instructions/TOWER-7-DISCLOSURE-2_worker-report.md
(Japanese) with: the evaluator change and where rule order comes
from, the fixture cases changed/added and the new counts, the spec
text amendments, verification results with numbers, findings and
open questions.
