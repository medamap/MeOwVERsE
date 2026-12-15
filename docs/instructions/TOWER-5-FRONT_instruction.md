# TOWER-5-FRONT instruction — hub front pages and the sigil URI grammar (PHP tower)

Ticket: MCT-0028 (TOWER-5-FRONT). Worker: implement exactly this. Do not
commit, push, or merge. PHP tower only (src/TowerPhp). Do not touch the
C# tower, the kk client, the conformance fixtures, or the API endpoints.

## Why

The tower front is the face of the future web MewMew hub. The boss ruled
the current front (MCT-0027) degraded: one flat page that dumps every
milestone and ticket, no overview, no detail pages. The progress viewer
(snapshot-based) carries more information than the tower front does.
This ticket rebuilds the front's information architecture on LIVE tower
ledger data: repository top = totals + milestone index; milestone page =
summary + ticket list; ticket page = current state + entry history.
The boss approved this scope and the URI grammar below on 2026-12-15.

## Ground truth (measured; do not re-derive, do not experiment)

- All 22 front conformance cases request `?format=json`. The JSON
  projection is the contract; HTML is not fixture-locked. Every existing
  JSON response (routes and projection content) must stay structurally
  identical. New routes are additive.
- Existing routing (keep working, incl. for HTML): greedy domain
  resolution; a bare final segment that matches a milestone slug is the
  milestone view (front.routing.milestone_is_the_final_segment);
  `/emulator/m6/anything` is 404 (milestone_is_not_a_parent); reserved
  segments api / sign-in / login / logout behave as today; the root
  `/login` behaviour from MCT-0027 is unchanged.
- The designed renderer from MCT-0027 (PlainHtmlRenderer + FrontStyles,
  paper #faf7f2 / ink #23202b / amber #b7791f, serif headings, dark mode,
  inline CSS only) is the design language. Extend it; do not replace it.
- Status groups and labels (from MCT-0027): 完了 (accepted) / 進行中
  (in_progress, processed, in_review) / これから (new, ready) /
  終わったもの (failed, rejected, interrupted, cancelled). Japanese
  status labels as in MCT-0027.
- Overall progress definition (same as the house progress viewer):
  accepted / (total - cancelled).

## The URI grammar (boss design, 2026-12-15)

After `/{repository}.mewmew`, the path is segments joined by `/`.

- A domain segment is a bare slug `[a-z0-9_-]+` (existing NameRules;
  never contains `@` or `!`). Domains nest with `/`.
- The LAST segment may carry suffixes, in this order:
  `[domain-slug][@milestone-slug][!ticket-number]`.
  Earlier segments are pure domain slugs.
- A path may consist of only `@slug`, only `!number`, or `@slug!number`
  (no domain part at all). Milestones can lead; domains span milestones;
  position never determines type — the sigils do.
- Milestone reference: `@` + the milestone entry's payload slug
  (e.g. `@m6`, `@tenant-open`).
- Ticket reference: `!` + digits. It resolves to the ticket whose
  ticket_id's trailing digits, parsed as an integer, equal the number
  (TEM-0411 -> 411, MCT-0028 -> 28). Exactly one match is required:
  zero matches -> 404; more than one -> 404.
- The bare final-segment milestone form (existing behaviour) keeps
  working alongside the `@` form.
- Combination checks, all -> 404 when violated: the milestone is not
  under the addressed domain chain; the ticket's payload.milestone
  differs from the addressed milestone; the ticket's payload.domain_id
  is outside the addressed domain subtree; the ticket number does not
  resolve.
- Visibility: for the anonymous (public) view, an addressed node that
  is not visible is 404 (never 403 — do not leak existence). The
  authenticated (full) view sees everything as today.

## Pages (HTML)

1. Repository top `/{repository}.mewmew`
   - Header as today (repository name, view badge).
   - TOTAL OVERVIEW: total ticket count; counts by the four groups and
     by individual status; overall progress % with a bar; the story
     strip (generated sentence as today).
   - MILESTONE INDEX: one card per milestone — title, display_name,
     slug, progress bar + %, counts by group, the generated story
     sentence, and a link to the milestone page (the `@slug` form,
     domain-qualified when the milestone lives under a domain).
   - Child domains of the root (when any) listed with links and their
     ticket totals.
   - NO full ticket dump on the top page.
2. Domain page (bare slug chain, e.g. `/mac_port`, `/mac_port/disk`)
   - Breadcrumb (repository / domain chain).
   - The domain's subdomains (links + ticket totals), its milestones
     (summary cards linking to the domain-qualified `@` form), and the
     ticket totals of the whole subtree by group.
3. Milestone page (`@slug`, optionally domain-qualified)
   - Breadcrumb (repository / domains / milestone).
   - Header: title, display_name, slug, state when present.
   - Summary: counts by group and by status, progress %, story.
   - Ticket list grouped as in MCT-0027 (進行中 first, then これから,
     完了, 終わったもの — keep the current ordering inside chapters),
     each row linking to the ticket page in its fully-qualified form
     (domain + `@slug` + `!number`, omitting absent parts).
4. Ticket page (`!number`, optionally qualified)
   - Breadcrumb (repository / domains / milestone / ticket).
   - Header: full ticket_id, title, status chip; meta: kind, labels,
     milestone (link), domain.
   - HISTORY: every ticket-kind entry for this ticket_id in the ledger,
     newest first — status, actor_id, created_at per entry. Ticket
     entries only; do not surface report/claims/verdict payloads here.

## JSON

- Existing routes: unchanged.
- New routes honour `?format=json` with the scoped projection (same
  shape, filtered to the addressed node; a ticket page's JSON contains
  that ticket plus its milestone and domain context).

## Verification (all required)

- Conformance 102/102 against a FRESH database; `--self-test` 290/290;
  the three existing C# suites stay green (Domain 721 / Contract 502 /
  E2E 411) — run them; PHP files pass `php -l`.
- New smoke `tools/test_front_pages.sh` (seed a tower the way
  tools/test_front_login.sh does; curl assertions):
  top page shows totals and milestone links and does NOT contain a
  deep ticket id that belongs to a milestone; `@m6`-style page lists
  its tickets; a ticket with two entries shows both in history;
  `@slug!num`, `domain@slug!num`, `domain!num`, nested-domain forms
  resolve; milestone/ticket mismatch -> 404; unknown `@slug` -> 404;
  unknown `!num` -> 404; a private ticket is 404 anonymous and 200
  authenticated.
- Extend `tools/render_front_sample.php` to also render a milestone
  page and a ticket page sample into tools/out/.

## Rules

- Every bash command starts with `cd <repo absolute path> && `.
- Verification code lives inside the repo (tools/ or tests). Never
  create or inspect anything outside the repository.
- If a library fact is needed and cannot be checked inside the repo,
  write it in the report as an open question instead of investigating
  outside.
- Fixtures are read-only for this ticket. If an existing front case
  seems to conflict with this instruction, report the conflict as a
  finding; do not edit the fixture.

## Report

Write docs/instructions/TOWER-5-FRONT_worker-report.md (Japanese) with:
what was built (route table incl. grammar parsing), the verification
results with numbers, sample render paths, findings and open questions.
