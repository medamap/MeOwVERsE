# TOWER-6-THEME delta instruction — themes as CSS only, logo, complete view (MCT-0029)

Ticket: MCT-0029 (TOWER-6-THEME), continuation. Worker: implement exactly
this delta on top of the current working tree. Do not commit, push, or
merge. PHP tower only (src/TowerPhp). Do not touch the C# tower, the kk
client, the conformance fixtures, or the API endpoints.

## Why this delta exists

The first session implemented the original instruction (template
directories with layout fragments, three templates). After that
instruction was written, the boss ruled:

1. These are THEMES, and theme (CSS) and template (structure) are
   separate axes. A theme is CSS only.
2. The shipped themes are: standard / dark / mono / bright / happy /
   tricolor / code.
3. There is no "large" theme: presbyopia is served by the font-size
   steps combined with a high-legibility theme.
4. The front header carries the official logo (deliverable 0 of the
   updated instruction, which the first session did not receive).
5. A fully public repository shows the complete view without login
   (deliverable 0.5, likewise not received).

The first session's options / cookie / consent / font-step /
auto-refresh work is correct and stays. This delta changes the theme
mechanism and adds the two missing deliverables.

## Delta 1 — themes are CSS files

- Replace the Templates/<name>/ directory mechanism with a Themes
  directory: `src/TowerPhp/Presentation/Front/Themes/<slug>.css`, one
  file per theme, discovered from the directory (a new .css file
  becomes selectable without code changes; an unknown slug in a
  request or cookie falls back to `standard`).
- Display names live in a registry next to the themes:
  `Themes/themes.json` mapping slug → display name (a CSS file without
  an entry shows its slug).
- Remove the header/footer fragment override from the theme mechanism
  entirely (structure is a separate axis and stays in the renderers;
  the pink banner fragment goes away). Keep the code that other
  features use; remove only the fragment selection/application.
- Migrate the existing CSS: the standard template's style.css becomes
  `standard.css`; the pink template's style.css becomes `happy.css`
  (slug renamed pink → happy, display name 「ハッピー」). Delete the
  `large` template (its base-size trick is superseded by the font
  steps; do not carry its 1.25rem base into any theme).
- Author the remaining themes as CSS in the same design discipline
  (every selector the standard sheet styles must be covered):
  - `dark` — 「ダーク」: dark background, soft light text.
  - `mono` — 「モノクロ」: greys only, maximum legibility, no colour.
  - `bright` — 「ブライト」: light, vivid, saturated accents.
  - `tricolor` — 「トリコロール」: red / white / blue. Never name any
    robot-anime trademark anywhere (slug, display name, comments).
  - `code` — 「コード」: an editor-like dark blue-grey palette. Do not
    name the editor product anywhere.
- The option key becomes `theme` everywhere (query `?theme=`, the
  options cookie JSON key, the response header). A stored cookie from
  the first session (key `template`) is ignored safely (falls back to
  standard for the theme, keeps any valid font_step / refresh).

## Delta 2 — the logo (deliverable 0)

- The official logo is already in the tree at
  `src/TowerPhp/assets/meowverse-logo.png` (transparent PNG). Serve it
  from the tower as a static asset: a dedicated route in the front,
  `/{repository}.mewmew/assets/logo`, with the correct content type
  (image/png) and a long cache lifetime (Cache-Control with max-age
  and immutable). Show it in the header of every front page (top /
  domain / milestone / ticket / login), responsively sized
  (height-capped, never wider than the content column), alt text
  "MeOwVERsE".
- Themes may vary the logo's presentation via CSS only (e.g. a white
  plate in dark themes) but never redraw or recolour the artwork.
- `?format=json` responses are unaffected (no logo field is added).

## Delta 3 — complete view without login (deliverable 0.5)

- FrontController currently derives completeness from the login state.
  Change it: a projection is complete when the visibility rules cut
  nothing out of it (every item, milestone and node of the target
  passes, as the authenticated projection would show). Anonymous
  visitors of a fully published repository then get complete=true,
  the full-view badge and the full X-Tower-Front-View header value.
  When anything is cut, anonymous stays complete=false. Authenticated
  projections remain always complete. JSON and HTML agree.

## Verification (all required)

- Update `tools/test_front_theme.sh` to the new mechanism and extend
  it: each shipped theme's CSS marker appears on its selection (check
  at least happy, tricolor, code, dark, mono, bright); the logo route
  answers 200 with image/png and a cache header, and the logo img is
  present on the top, a milestone page and the login page; on a seeded
  repository whose rules publish everything, an anonymous GET returns
  complete=true and item-for-item equality with the authenticated GET,
  while the default-private seed keeps anonymous complete=false; the
  consent / font-step / auto-refresh checks of the first session stay
  green (adapted to `?theme=` and the `theme` cookie key); JSON output
  stays byte-identical with and without options.
- `tools/test_front_pages.sh` and `tools/test_front_login.sh` stay
  green; conformance 102/102 on a fresh DB; `--self-test` 290/290;
  C# suites all green; php -l clean.
- Samples: extend `tools/render_front_sample.php` to render the top
  page in happy and in tricolor into tools/out/.

## Rules

- Every bash command starts with `cd <repo absolute path> && `.
- Verification code lives inside the repo (tools/ or tests). Never
  create or inspect anything outside the repository.
- If a library fact is needed and cannot be checked inside the repo,
  write it in the report as an open question instead of investigating
  outside.

## Report

Append a delta chapter to
docs/instructions/TOWER-6-THEME_worker-report.md (Japanese): the theme
mechanism as it now stands, the seven themes, the logo route, the
complete-view behaviour, verification results with numbers, sample
render paths, findings and open questions.
