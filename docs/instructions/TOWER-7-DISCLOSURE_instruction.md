# TOWER-7-DISCLOSURE instruction — disclosure levels for the front (PHP tower first)

Ticket: MCT-0030 (TOWER-7-DISCLOSURE). Worker: implement exactly this.
Do not commit, push, or merge. PHP tower only (src/TowerPhp) in this
ticket; the C# twin follows in its own ticket. Do not touch the kk
client. Conformance fixtures MAY be extended by this ticket (see
Verification) — that is the one exception to the usual fixture freeze.

Prerequisite: MCT-0029 (TOWER-6-THEME) is accepted and merged.

## The design (boss ruling, 2026-12-15)

Publication is not binary. Every node (domain / milestone / ticket)
has a disclosure level, set by the visibility rules, and the front
shows each viewer only what the level and the viewer's authentication
allow:

| Level | What a viewer sees |
|---|---|
| `full_closed` | Aggregates only: total ticket count, completed count, cancelled count (the "vitals"). No rates, no lists, no text. |
| `progress_open` | The above + milestone progress rates (percent and bar). No ticket lists. |
| `summary_open` | The above + ticket lists with current state (title, status, labels, milestone) and milestone/domain pages as today. No instructions, no progress notes. |
| `full_open` | The above + the ticket's instruction text and the milestone's progress note (所感). |

Rules of the model:

- The existing rule ladder is unchanged (ticket > label > milestone >
  domain, inheritance from ancestors, repository default private).
  A rule's value is now a level. On a conflict at the winning level,
  the MORE CLOSED side wins (private > full_closed > progress_open >
  summary_open > full_open).
- Backward compatibility: the existing values keep working —
  `public` means `summary_open`, `private` means the node does not
  appear at all (not even in aggregates). Production's two rules and
  the conformance seeds rely on this.
- Authentication cap: an ANONYMOUS viewer never sees more than
  `summary_open`, whatever the level says. `full_open` content
  (instructions, progress notes) is shown only to authenticated
  viewers, and only on nodes whose level is `full_open`. An
  authenticated viewer sees each node at its level.
- Aggregates (counts) are computed over the node's whole subtree
  regardless of the levels below it, except that `private` nodes are
  excluded from aggregates for viewers who may not see them (as
  today).

## Payload additions (publish contract)

- A ticket entry's payload MAY carry `instruction` (the full text).
- A milestone entry's payload MAY carry `note` (the progress note,
  所感).
- The tower stores them as ordinary payload. The projection includes
  them only where the model above allows (full_open + authenticated).
  They never appear in any other projection, JSON or HTML — including
  counts of their length or any other trace.

## Pages under the levels

- Milestone page: full_closed → header + vitals only; progress_open
  → + progress rate/bar and the story strip without ticket rows;
  summary_open → today's page; full_open (auth) → + the note text and,
  on each ticket page, the instruction text in a clearly marked
  section.
- Domain page and repository top aggregate the same way: a subtree
  whose level is full_closed contributes vitals only.
- A ticket addressed directly by URL follows its own level: below
  summary_open it answers 404 to viewers who may not see it (as
  private does today); at summary_open it shows the summary page; the
  instruction section appears only at full_open + authenticated.
- The `complete` flag keeps the MCT-0029 semantics (nothing cut ⇒
  complete), where "cut" now includes level-based field filtering for
  that viewer.

## Production setting (after this ticket is accepted and deployed)

The auditor will set the cscp root-domain rule to `full_open`
(anonymous visitors stay capped at summary_open automatically) and
ask the CSCP node to re-publish with `instruction` / `note` fields.
Do not change production data in this ticket.

## Verification (all required)

- Conformance: extend the front fixtures with level cases (a
  repository seeded with rules at each level; anonymous vs
  authenticated projections at each level; conflict resolution toward
  the more closed side; `public` still meaning summary_open). Fixture
  version bumps to 1.5.0; the harness self-test grows accordingly and
  stays green; the PHP tower passes the extended suite on a fresh DB.
- New smoke `tools/test_front_levels.sh`: on a seeded tower, verify
  per level and per viewer: vitals-only at full_closed, rates at
  progress_open, lists at summary_open, instruction + note visible
  only to the authenticated viewer at full_open, and no trace of the
  instruction text anywhere else (grep the anonymous HTML and JSON
  for a marker string inside the seeded instruction).
- Existing smokes (pages, login, theme) stay green; C# suites stay
  green (the C# tower is untouched; its conformance run against the
  extended fixtures is the follow-up ticket's job — note it in the
  report as an open item).

## Rules

- Every bash command starts with `cd <repo absolute path> && `.
- Verification code lives inside the repo (tools/ or tests). Never
  create or inspect anything outside the repository.
- If a library fact is needed and cannot be checked inside the repo,
  write it in the report as an open question instead of investigating
  outside.

## Report

Write docs/instructions/TOWER-7-DISCLOSURE_worker-report.md (Japanese)
with: the level model as implemented, the field-filtering table per
page, the fixture additions and new counts, verification results with
numbers, findings and open questions.
