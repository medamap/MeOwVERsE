# TOWER-6-THEME instruction — front templates and display options (PHP tower)

Ticket: MCT-0029 (TOWER-6-THEME). Worker: implement exactly this. Do not
commit, push, or merge. PHP tower only (src/TowerPhp). Do not touch the
C# tower, the kk client, the conformance fixtures, or the API endpoints.

Prerequisite: MCT-0028 (TOWER-5-FRONT) is accepted and merged. This
ticket builds on its page renderers (top / domain / milestone / ticket /
login). If those pages are not in the tree, stop and report.

## Why

The boss ruled (2026-12-15) that the front must be template-based:
swapping CSS/HTML must be able to turn the same pages into a different
look (e.g. a pink, happy design, or a huge-text design for presbyopia),
with display options the visitor chooses and the site remembers.

## Deliverables

### 1. Template system

- Rendering resolves through a named template. A template is a
  directory under src/TowerPhp/Presentation/Front/Templates/<name>/
  holding at least style.css; a template may also carry layout
  overrides (header/footer fragments) — design the smallest mechanism
  that lets a template change colours, fonts, spacing and ornament
  without touching page logic. Page logic and information content are
  identical across templates.
- Ship three templates:
  - `standard` — the MCT-0027/0028 design (paper/ink/amber) as today.
  - `pink` — a pink, cheerful variant (rose background accents, rounded
    shapes, same structure and content).
  - `large` — for presbyopia: substantially larger base text, stronger
    contrast, wider line spacing, larger tap targets.
- Templates are discovered from the directory (dropping in a new
  template directory makes it selectable; an unknown template name in
  a request or cookie falls back to `standard`).
- CSS delivery stays self-contained: the chosen template's CSS is
  inlined into the page exactly as the current design inlines its
  styles. No external resources.

### 2. Display options

Options (independent of each other):
- template: one of the discovered templates (default `standard`).
- font size: RELATIVE five steps, default step 3. Steps scale all text
  via a root scale (rem-based): step factors 0.8 / 0.9 / 1.0 / 1.15 /
  1.35 unless measurement suggests better; the step applies on top of
  the template (pink + step 5 is a valid combination).
- auto-refresh: off (default) / 30 seconds / 60 seconds / 5 minutes.
  When on, the page reloads itself at the interval with a small inline
  script (no external JS). Login and form pages never auto-refresh.

An options UI (template choice, five-step font-size selector,
auto-refresh choice) is present on every front page (header or footer
area, in the page's own design language).

### 3. Cookie handling and consent (boss requirement)

- NO option cookie is set before consent. When a visitor has not
  consented, an acceptance banner is shown (in the current template's
  design language) explaining that display options are remembered with
  a cookie, with accept / decline choices.
- The consent choice itself is stored in one minimal cookie
  (`mewmew_cookie_consent`: accepted or declined) so the banner does
  not reappear on every page. If declined, that minimal cookie is the
  ONLY cookie the front sets for options purposes; option choices then
  apply to the current view only and are not persisted.
- If accepted, options persist in `mewmew_front_options`
  (Path=/, SameSite=Lax, Secure on HTTPS, ~180 days), and the options
  UI reflects the stored state on every page.
- The front session cookie from MCT-0027 is a functional login cookie
  and is not part of this consent flow.

### 4. Compatibility

- Conformance 102/102 on a fresh DB; `--self-test` 290/290; existing
  JSON responses unchanged (options affect HTML only; `?format=json`
  ignores template/font/refresh options).
- The MCT-0028 smoke (tools/test_front_pages.sh) and the login smoke
  stay green.

## Verification (all required)

- New smoke `tools/test_front_theme.sh`: with consent declined, an
  option change sets no options cookie; with consent accepted, the
  chosen template and font step persist across pages (top, a milestone
  page, a ticket page); the pink template's CSS marker and the large
  template's CSS marker each appear on their selection; font step 5
  emits a larger root scale than step 3; auto-refresh on emits the
  reload script with the chosen interval, off emits none; an unknown
  template name falls back to standard; JSON output is byte-identical
  with and without options.
- Sample renders: tools/out/ samples of the top page in pink and in
  large (extend tools/render_front_sample.php).

## Rules

- Every bash command starts with `cd <repo absolute path> && `.
- Verification code lives inside the repo (tools/ or tests). Never
  create or inspect anything outside the repository.
- If a library fact is needed and cannot be checked inside the repo,
  write it in the report as an open question instead of investigating
  outside.

## Report

Write docs/instructions/TOWER-6-THEME_worker-report.md (Japanese) with:
the template mechanism, the shipped templates, the option/cookie/
consent behaviour as implemented, verification results with numbers,
sample render paths, findings and open questions.
