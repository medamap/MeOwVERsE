# TOWER-8-UNASSIGNED — milestone-less tickets get pages (PHP tower)

Ticket: (registered with this instruction)
Worker model: MiniMax-M3 via the OpenCode driver. One ticket, one session.
Do not commit, push, or merge. The auditor verifies, commits, and merges.

ABSOLUTE RULES for every bash call you make:
- Every bash command starts with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- Never use tools on paths outside that repository. No exceptions.
- Verification code, if any, lives inside the repository (tools/ or tests).
  Never create or peek at files outside the repository.
- Do not end your turn until the worker report file exists (see "Deliverables").

## Background (measured facts, do not re-investigate)

The production CSCP ledger contains 36 tickets whose payload has NO
`milestone` key at all (their CSCP-local `tickets.milestone_id` is NULL;
the publish was faithful). Examples: TEM-0407, TEM-0410, TEM-0414,
TEM-0001. Today such a ticket is counted in the totals and appears in the
repository item list, but it has NO page: the only ticket address form is
`/{repository}.mewmew/@{milestone}!{number}`, and a milestone-less ticket
cannot be addressed, so the front returns 404 and the ticket appears in no
milestone list. The ledger is correct; the front's addressing is the defect.

## What to build (PHP tower only; the C# tower is out of scope)

1. **Root ticket address.** `/{repository}.mewmew/!{number}` (no `@milestone`
   segment) resolves the ticket with that number in the repository's root
   domain whose current milestone binding is null, and renders its ticket
   page exactly like the milestone address does (same projection, same
   visibility ladder, same instruction gate: authenticated + full_open only).
   If the ticket's current binding is NOT null, the root address is 404
   (the canonical address is the milestone one). If no such ticket exists,
   404. Anonymous viewers get the same level capping as elsewhere, and a
   ticket below summary_open stays 404 for everyone but its authenticated
   viewers per the existing ladder rules — do not change the ladder.

2. **Unassigned section.** The repository root page and the root domain page
   gain a section for milestone-less tickets (heading text: マイルストーン未割当),
   listing them with the same row shape as milestone ticket lists (title,
   state chip, labels), each row linking to the root ticket address. The
   section appears only when at least one visible milestone-less ticket
   exists. JSON: the root/domain projection gains an `unassigned` array of
   the same item objects (their `milestone` field is null), present at the
   same levels where ticket lists are present (summary_open and above);
   below that, the section follows the existing level rules for lists.

3. **Canonical links.** Wherever the front generates a ticket link (item
   lists, milestone pages, domain pages, the unassigned section), a ticket
   whose current milestone binding is null links to the root address form;
   others keep the milestone form. No dead links to `@!{number}` or similar.

4. **Binding semantics under re-publish.** The current binding is read
   through the existing identity aggregation (MCT-0035): the milestone of a
   ticket is the value from the latest entry that CARRIES a milestone; an
   entry without the key does not clear an earlier binding. A ticket that
   gains a milestone in a later entry leaves the unassigned section and its
   root address becomes 404. (State this rule in conformance.md with the
   change.)

## Fixtures and tests (contract discipline)

- Conformance fixtures must use the REAL production shape: a ticket entry
  whose payload has no `milestone` key at all (keys: domain_id, instruction,
  kind, labels, status, title) — not a substitute shape. Add golden cases:
  (a) milestone-less ticket resolves at the root address with its page
  projection; (b) it appears in the root `unassigned` array and NOT in any
  milestone's items; (c) anonymous vs authenticated level behaviour matches
  the ladder (instruction hidden for anonymous); (d) after a second entry
  WITH a milestone, the ticket leaves `unassigned` and the root address
  404s while the milestone address works. Bump the fixture version and keep
  every existing case passing.
- Extend the front smokes: add an unassigned-ticket scenario to
  tools/test_front_levels.sh (or a sibling section in test_front_pages.sh)
  using the production payload shape, asserting page 200 at the root
  address, presence in the unassigned section, and the 404 after binding.
  Remember: levels/pages smokes run under bash, not zsh.
- The harness StubTower must mirror the new behaviour for the self-test.

## Out of scope

- No ledger/API change; no publish-path change; no schema change.
- No change to the visibility ladder, levels, themes, or header.
- Assigning milestones in any local DB is NOT this ticket (that is the
  CSCP ledger's own governance, decided separately).

## Deliverables

- The implementation in src/TowerPhp, fixtures + harness updates, smoke
  updates, conformance.md note.
- Worker report at docs/instructions/TOWER-8-UNASSIGNED_worker-report.md
  stating: the address rule you implemented, how the unassigned section is
  gated by level, the fixture cases added with their ids, and the exact
  commands you ran with their results (php -l, smokes, conformance,
  self-test). Write the report BEFORE ending your turn.
