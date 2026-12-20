# TOWER-M2-4A worker report (MCT-0040 piece A): the profile columns of the front accounts

## What was built

The `front_accounts` table carries the four profile columns of 設計 5.2 (`bio`, `icon_id`,
`locale`, `created_at`), and `bio` is carried end to end: registration, detail, change, and the
own page (`/me`). `icon_id` and `locale` are columns only (piece B and the auditor ruling), and
`created_at` is write-once.

## Changed files

- `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php`:
  - the CREATE of `front_accounts` gains `bio TEXT NOT NULL DEFAULT ''`, `icon_id TEXT`,
    `locale TEXT NOT NULL DEFAULT 'ja'`, `created_at TEXT`, placed after `stage`, so the CREATE
    shape and the migrated shape are identical;
  - `migrate()` calls the new `addProfileColumnsToTheFrontAccounts()` after
    `addStageColumnToTheFrontAccounts()`, one `ALTER TABLE ... ADD COLUMN` per missing column,
    guarded by `PRAGMA table_info` and returning early when all four are present. Existing rows
    are never UPDATEd: they read `bio = ''`, `icon_id = NULL`, `locale = 'ja'`, `created_at = NULL`.
- `src/TowerPhp/Infrastructure/Front/LocalAccount.php`: the constructor gains `$bio = ''`,
  `$iconId = null`, `$locale = 'ja'`, `$createdAt = null`, appended after `$stage` and all
  defaulted, so the existing call sites (`BootstrapService.php:178`, `LocalAccountProvider.php:83`)
  keep working unchanged.
- `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php`:
  - `all()` reads the four columns through the new private readers (`bioOf`, `iconIdOf`, `localeOf`,
    `createdAtOf`), following the `stageOf()` "read a missing column as the default" pattern;
  - `save()` writes the four columns in the INSERT and updates `bio` / `icon_id` / `locale` in the
    `ON CONFLICT (user_name) DO UPDATE SET`; `created_at` is deliberately excluded from the
    DO UPDATE (write-once);
  - an empty `locale` falls back to `'ja'` on read; `bio` is not trimmed.
- `src/TowerPhp/Domain/Front/UserSummary.php`: `public readonly string $bio = ''` and `toWire()`
  emits `'bio'`.
- `src/TowerPhp/Application/Front/UserRegistrationService.php`:
  - `BIO_MAXIMUM = 500`; `register()` and `update()` refuse a longer bio with the existing reason
    code `invalid_request` ("The bio holds at most 500 characters.") — no new reason code, per the
    auditor ruling;
  - `bio` is self-service: the non-admin block in `update()` refuses only `role`, `domain_ids` and
    `stage`, so a user can change its own bio with a PATCH;
  - `summaryOf()` passes `$account->bio` into the `UserSummary`.
- `src/TowerPhp/Presentation/Front/UserPageRenderer.php`: a bio row after the role row, always
  rendered, label 「自己紹介」, `data-meta="bio"`, value escaped with `self::escape()`.
- `src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php`: the boss and viewer `LocalAccount` constructions
  pass the five trailing defaults (`null, '', null, 'ja', null`).
- `tools/test_tower_user_profile.sh` (new): the smoke test (see below).

Not changed, by design: `LocalAccountProvider` and `FrontUser` do not carry `bio` (instruction
item 5 says this is optional); `TowerController::handleUserRegister()` keeps its hand-crafted
response without `bio` — the acceptance item requires only that the detail GET carries it;
`src/Tower/` (C#) and the conformance fixtures are untouched.

## Verification

`php -l` on all seven changed PHP files: no syntax errors.

`bash tools/test_tower_user_profile.sh` — all 16 checks passed:

1. the fresh database carries `bio,icon_id,locale,created_at` (PRAGMA),
2. a database of the old shape (no profile columns, one pre-existing row) is migrated in place,
   the four columns appear, and the row keeps its values (`legacy-user,Legacy User,boss,public`,
   `bio=''`, `icon_id=NULL`, `locale='ja'`, `created_at=NULL`),
3. the boss registers `profile-user` with a bio on `POST /api/v1/users` → 200, and
   `GET /api/v1/users/profile-user` carries the bio,
4. the user signs in on the front → 302 with a `mewmew_front_session` cookie,
5. `GET /front.mewmew/me` (the session as a cookie) carries the `data-meta="bio"` row and the
   value,
6. a PATCH of the own bio → 200; the detail and the own page show the new bio, the old bio is
   absent,
7. a 501-character bio is refused on both the registration and the change with 400 and reason
   `invalid_request`, and the bio is left alone after the refusal.

The twelve existing smokes, all `bash tools/<name>.sh`, all passed (logs under `tools/out/`):
`test_tower_user_registration`, `test_tower_bootstrap`, `test_front_user_pages`,
`test_front_admin_page`, `test_front_login`, `test_front_pages`, `test_front_levels`,
`test_front_header`, `test_front_theme`, `test_front_stages`, `test_front_cache`,
`test_front_deleted_milestone`.

Conformance, current line counts:

- `dotnet run --project tests/conformance/ConformanceHarness -- --self-test`:
  `conformance: 515/515 passed, 0 failed`.
- PHP tower (fresh database, `TOWER_SEED=1`, port 8399) with the seven scope tokens:
  `conformance: 192/192 passed, 0 failed` (report under `tools/out/conformance-run/`).

## Open items

- `bio` is not carried into `LocalAccountProvider` / `FrontUser` (optional per instruction item
  5); the front session authenticates through the store, so this does not affect any acceptance
  item.
- `icon_id` values are never written (piece B: upload and serving), and `locale` has no display
  effect (column only, per the auditor ruling).
- The boss account made by `BootstrapService` keeps `created_at = NULL`; only accounts registered
  through `UserRegistrationService` get a timestamp (`gmdate('Y-m-d\TH:i:s\Z')`).