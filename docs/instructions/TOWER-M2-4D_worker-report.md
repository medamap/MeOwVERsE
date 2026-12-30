# TOWER-M2-4D worker report (MCT-0063): the actor profiles on the front screens (/me, /users/{name}, /admin)

## What was built

The actors of piece C are now visible on the three front screens, without a screen-only state
change path: every screen reads the actors through the one entrance `ActorProfileService`, exactly
as the instruction says (item 1).

- **`/me` (the caller's own session)** carries a section 「アクター」 that lists the actors the
  caller owns. The list comes from `FrontController::actorsOf()`, which calls
  `ActorProfileService::profilesOf()` for the namespace of the caller.
- **`/users/{user_name}` (the boss session)** carries the same section for the actors of that
  account (`FrontController::renderUserPage()`).
- **`/admin` (the boss session)** carries a section 「アクター一覧」 that lists the actors of every
  user, in the shape of the admin page of M2-3B (`section` / `section-head` / `section-title` /
  `meta-list` / `meta-item` / `meta-label` / `meta-value`), per the auditor's ruling U-7
  (2026-12-20). `FrontController::userIdsOf()` walks the users and `actorsOf()` collects one by one.
- **The display form (design 4.3)**: the actor id (`writer`) is the main display, the namespace is
  the secondary one in the form `writer（delegate-1）`, and the complete identity
  `actor:delegate-1:writer` sits in the `title` attribute of the item. The JSON projection is
  untouched and keeps the complete identity.
- **The icon (design 5.5/5.6)**: when the icon file of the actor exists on the tower
  (`IconStore::pathOf()`), the item draws the image of the icon
  (`FrontIconAsset::markup()`, the same shape as the header avatar of piece B); when it does not,
  the item draws the initial of the name in the circle (`FrontViewer::initial()`, lines 75-83 of
  the existing rule, unchanged). The image and the circle are never drawn side by side.
- **The real actor count**: `UserRegistrationService::summaryOf()` no longer fixes `actorCount` at
  0. `actorCountOf()` (new, `src/TowerPhp/Application/Front/UserRegistrationService.php:452`) counts
  the distinct identities of the actors of the namespace of the user across every repository of the
  registry, so `GET /api/v1/users/{name}` carries the real count (the source of `has_actors`).
- **The count of the page**: the `actorCount` of the user summary (the source of `has_actors`) is
  now the real count; the fixed `0` of the old `summaryOf()` is gone, and the screen draws the
  section for the account even when it owns no actor, so the shape of the actors is always there.

The one new CSS class is `.meta-namespace` (the secondary display of the namespace, shrunk by
font size and coloured `var(--ink-soft)`). The same rule sits in **all seven themes**
(`standard`, `dark`, `bright`, `mono`, `tricolor`, `happy`, `code`), as the instruction requires.

### The double `.mewmew` suffix, fixed on the way (pre-existing)

The screens showed `front.mewmew.mewmew` in the title, the header title, the footer repository and
the icon link. The cause is pre-existing (MCT-0054 `e302da7` / MCT-0055 `1268efd`): the renderers
append the suffix themselves (`$fullName = $repository . '.mewmew'`, and they pass the bare
repository to `FrontHeader::logo/account`, `FrontIconAsset::markup` and the footer), but
`FrontController` handed them `FrontRoute::repositoryFullName()`, which already carries the suffix.
The fix passes `$route->repository` (the bare name) to the two renderers at the two call sites
(`src/TowerPhp/Presentation/Front/FrontController.php:722` and `:773`). The other uses of
`repositoryFullName()` in the controller (the bootstrap JSON, the redirects, the admin link) are
correct and were not touched. No smoke and no fixture asserts the doubled suffix.

## Changed files

Changed:

- `src/TowerPhp/Application/Front/UserRegistrationService.php` — `summaryOf()` takes the real count
  through the new `actorCountOf()`; the constructor takes `?ActorProfileService $actors` and
  `?TowerRepositoryRegistry $repositories` as the last two dependencies, so the existing callers are
  unaffected.
- `src/TowerPhp/Bootstrap/TowerBootstrap.php` — the bootstrap builds the actors before the users,
  hands them to the `UserRegistrationService`, and gives the `IconStore` to both page renderers
  (`new UserPageRenderer(null, null, $iconStore)`, `new AdminPageRenderer(null, null, $iconStore)`).
- `src/TowerPhp/Presentation/Front/FrontController.php` — the new helpers `actorsOf()` and
  `userIdsOf()`; the actor lists are collected at the four call sites of the renderers
  (`/me`, `/users/{user_name}`, `/admin`, and the own-account path of the admin page); the two
  renderers are given the bare repository name (the double-suffix fix).
- `src/TowerPhp/Presentation/Front/UserPageRenderer.php` — the dependency `?IconStore`, the third
  constructor argument, `actorSection()` / `actorItem()` / `holdsIcon()`, and the actor section at
  the place of the summary block.
- `src/TowerPhp/Presentation/Front/AdminPageRenderer.php` — the dependency `?IconStore`, the third
  constructor argument, `actorSection()` / `actorItem()` / `holdsIcon()`, and the actor section of
  the admin page in the shape of M2-3B.
- `src/TowerPhp/Presentation/Front/Themes/*.css` (7 files) — the one new class `.meta-namespace`,
  the same rule in all seven themes.

New:

- `tools/test_front_actor_profiles.sh` — the smoke test (see below).

Not changed, by design: `src/Tower/` (C#) is untouched. The conformance fixture is untouched:
`tests/conformance/v1/manifest.json` stays **1.8.2**, `front.golden` keeps 26 cases and
`front.levels.golden` keeps 76. `FrontRoute`, `FrontViewer`, `FrontHeader`, `FrontIconAsset` and
`IconStore` keep their rules. The badges (M2-5), the icon upload (B), the push (C) and
`actor_aliases` are not here.

## Verification

`php -l` on every changed PHP file: no syntax errors.

`bash tools/test_front_actor_profiles.sh` (new) — **all 44 checks passed**, in ten sections:

1. `/me` (the owner's session) lists the own actor `writer` with the namespace `delegate-1` and the
   title attribute `actor:delegate-1:writer`,
2. `/users/{user_name}` (the boss session) lists the actors of that account,
3. `/admin` (the boss session) carries the actor section with the actors of every user,
4. the own page of an owner carries **no** actor of another owner,
5. the icon: the actor with the icon on the tower draws the image
   (`src="/front.mewmew/assets/icon/<icon_id>"`), the actor without one draws the initial circle
   and **no** `<img>`; the two never sit side by side,
6. `GET /api/v1/users/{name}` carries the real `actorCount` (1 for the owner of an actor, 0 for a
   user that owns none),
7. the boss `/me` draws the actor section shape with no actor item,
8. the pages of the accounts without actors still draw the section,
9. the admin page carries the section for every user,
10. all seven themes carry the rule of the secondary display (`.meta-namespace`).

The test uses the **same icon bytes** as `tools/test_tower_icon_upload.sh` (the id
`97a3a410c9bca540`), so the tower keeps exactly one file under `data/icons/` and that test stays
green; the leftover file of an earlier byte-generation bug (`315da732a5c86c47.png`) was removed.

The existing smokes, all `bash tools/<name>.sh`, all passed (logs under `tools/out/`):
`test_front_user_pages`, `test_front_admin_page`, `test_front_header`, `test_front_pages`,
`test_front_login`, `test_front_levels`, `test_front_theme`, `test_front_stages`,
`test_front_cache`, `test_front_deleted_milestone`, `test_tower_user_registration`,
`test_tower_bootstrap`, `test_tower_user_profile`, `test_tower_actor_profiles`,
`test_tower_icon_upload`, `test_push_content_idempotency`.

Conformance, current line counts:

- `dotnet run --project tests/conformance/ConformanceHarness -- --self-test`:
  `conformance: 515/515 passed, 0 failed`.
- `dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness`: the suite
  accepts the reference tower and detects every injected defect.
- PHP tower (fresh database at `tools/out/conformance-run/tower.sqlite`, `TOWER_SEED=1`, port
  8399) with the seven scope tokens: `conformance: 192/192 passed, 0 failed` (report under
  `tools/out/conformance-run/report.json`). The stale server on the port was stopped before the
  run and the run server was stopped afterwards.
- `dotnet build MeOwVERsE.sln`: 0 errors (the 4 warnings are pre-existing).

**The fixture counts are unchanged: `front.golden` 26 and `front.levels.golden` 76, fixture version
1.8.2.** The piece touches no case and no assertion.

## The acceptance items, one by one

1. `GET /me` (the owner's session) carries the own actor `writer` and the namespace `delegate-1`,
   and the title attribute carries `actor:delegate-1:writer`. **Met.**
2. `GET /users/{user_name}` (the boss session) carries the actors of that account. **Met.**
3. `GET /admin` (the boss session) carries the actor section. **Met** (ruling U-7).
4. The actors of another owner do not appear on `/me`. **Met.**
5. An actor without a registered icon appears as the initial circle, and no `<img>` appears.
   **Met.**
6. `GET /api/v1/users/{name}` carries the real `actorCount` (the source of `has_actors`). **Met.**
7. The new smoke `tools/test_front_actor_profiles.sh` passes every item, and the existing smokes
   (the front set, `test_tower_user_profile`, `test_tower_actor_profiles`,
   `test_tower_icon_upload`, `test_push_content_idempotency`) all pass. **Met.**
8. The conformance passes every case at the current line counts (self-test 515/515, conformance
   192/192), and every changed PHP file is `php -l` clean. **Met.**
9. This report. **Met.**

## Open items

- **The double `.mewmew` suffix is a pre-existing bug, not part of the ticket.** It came from
  MCT-0054 / MCT-0055 (the renderers append the suffix and the controller handed them the suffixed
  name). The fix is two lines in `FrontController` (722, 773) and is recorded here because it was
  found while wiring the actor sections; the smoke checks the icon link without the doubled suffix.
- **The new smoke shares the icon bytes with `test_tower_icon_upload.sh`.** The icon store is the
  shared directory `{repoRoot}/data/icons` with no environment override, and the id is the first 16
  hex digits of the sha256 of the bytes, so the same bytes give the same file. The smoke therefore
  generates the exact bytes of the icon-upload smoke (the id `97a3a410c9bca540`) so that both tests
  keep one file under `data/icons/` and the "exactly one file" check of the icon-upload smoke stays
  green.
- **The count in the admin page is per user, not one total.** The ruling U-7 asks the admin page to
  list the actors of every user; the count of each user is the same real count as on the user pages
  (`actorCountOf()`). A single grand total column across all users is **not** drawn here, because
  the instruction does not name it and the M2-3B admin shape has no such column.
- **The icon image is drawn only when the file exists on the tower.** An actor whose payload carries
  an `icon_id` whose file is absent on this tower draws the initial circle, so a tower that has the
  entry but not the bytes degrades to the circle instead of a broken image.
- **The fixture was not bumped.** The piece adds no case and changes no projection; the fixture
  stays at 1.8.2 and the conformance stays at 192 cases, as the instruction says.
- **The CSS class is the one new rule of the piece.** `.meta-namespace` is added to all seven themes
  with the same rule; nothing else in the themes was touched, and the sections reuse the existing
  classes (`section`, `section-head`, `section-title`, `meta-list`, `meta-item`, `meta-label`,
  `meta-value`, `header-avatar`, `header-avatar-letter`).