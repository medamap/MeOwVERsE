# TOWER-M2-4B worker report (MCT-0040 piece B): the upload and the delivery of the icons

## What was built

The icons of the accounts of the front are uploaded, kept and delivered.

- **Two entrances**, both calling **one** application entrance (`IconUploadService::upload()`):
  the API plane `POST /{repository}.mewmew/api/v1/users/{user_name}/icon` and the front plane
  `POST /{repository}.mewmew/me/icon` (session authentication). The actor plane
  `POST /{repository}.mewmew/api/v1/actors/{namespace}/{actor_id}/icon` is wired to the same
  entrance as well (`IconUploadService::uploadActor()`); the actor profile Push is piece C.
- **Validation** (設計 5.4): PNG and JPEG only, at most 512 KiB, at most 512 by 512 pixels. The
  bytes are looked at, never the name of the file the sender sent: the magic number
  (`89 50 4E 47 0D 0A 1A 0A` / `FF D8 FF`) **and** the readability of the image
  (`getimagesizefromstring`) both have to pass. Everything else is `400 invalid_icon`.
- **Storage**: `icon_id` = the first 16 hex digits of the SHA-256 of the bytes; the file is
  `data/icons/{icon_id}.{ext}` (`png` or `jpg`, decided by the bytes). The path is a pure function
  of `icon_id`; the database holds `icon_id` and no path. The same bytes uploaded twice give the
  same `icon_id` and the same file.
- **Delivery**: `GET /{repository}.mewmew/assets/icon/{icon_id}`. The shape of the `icon_id` is
  checked **before** a file is opened; a wrong shape and an unknown id are both a 404. The answer
  is the bytes themselves, `Content-Type: image/png` or `image/jpeg`,
  `Cache-Control: public, max-age=86400`, and an `ETag` that is the SHA-256 of the bytes. No
  authentication is needed.
- **The header**: `FrontViewer` gained `iconId`; `FrontHeader::avatar()` draws
  `<img class="header-avatar-image">` when the viewer has an icon and the letter element when it
  has none. The two are never drawn at the same time, so the letter is never overlapped. The
  fallback (`FrontViewer::initial()`) is unchanged. All seven themes carry the rule of
  `.header-avatar-image`.

## Changed files

New:

- `src/TowerPhp/Domain/Front/FrontIcon.php` — the rules of the icon: the two formats, the magic
  numbers, the two limits, the derivation of `icon_id` (`idOf()`), the media type, the extension,
  and the grammar of an id (`^[0-9a-f]{16}$`).
- `src/TowerPhp/Infrastructure/Front/IconStore.php` — the files of the icons. The path of the
  file is derived from the id alone (`pathOf()`), `write()` puts the bytes there, `read()` gives
  the bytes and the media type back.
- `src/TowerPhp/Application/Front/IconUploadService.php` — **the one entrance** of the upload.
  `upload()` decides: the caller may change the icon of that user (itself or an administrator),
  the account is in the tower, the bytes are an icon the tower accepts; then it writes the file
  and puts the id into the row of the account. `uploadActor()` is the actor plane of the same
  entrance: it validates, it writes and it answers with the id.
- `src/TowerPhp/Application/Front/IconUploadOutcome.php` — the outcome of the upload, with the
  reason codes `invalid_icon` (400), `permission_denied` (403), `unauthorized` (401) and
  `not_found` (404).
- `src/TowerPhp/Infrastructure/Http/HttpUploadedFile.php` — one file of a multipart request: the
  name, the media type and the size the sender announced, the temporary path, the error code, and
  the bytes.
- `src/TowerPhp/Presentation/Front/FrontIconAsset.php` — the address of the icon
  (`/{repository}.mewmew/assets/icon/{icon_id}`), the predicate of the three-segment path, and the
  markup of the image of the header.
- `tools/test_tower_icon_upload.sh` — the smoke test (see below).

Changed:

- `src/TowerPhp/Infrastructure/Http/HttpRequest.php` — `files()` reads the multipart files out of
  `$_FILES` (the raw body of a multipart request is empty for the parser of PHP, so the
  superglobal is the only place the bytes are). The name of the field is the name the sender
  used. No framework is used.
- `src/TowerPhp/Domain/Front/FrontUser.php` — the constructor gains `$iconId = null`.
- `src/TowerPhp/Infrastructure/Front/LocalAccountProvider.php` — the authenticated `FrontUser`
  carries the `icon_id` of the account.
- `src/TowerPhp/Presentation/Front/FrontViewer.php` — the constructor gains `$iconId = null`, and
  `of()` takes it out of the identity of the user.
- `src/TowerPhp/Presentation/Front/FrontHeader.php` — `avatar()` takes the repository and draws the
  image or the letter, never the two at the same time.
- `src/TowerPhp/Presentation/Front/FrontController.php`:
  - the new `ICON_SEGMENT` constant and the `IconUploadService` / `IconStore` dependencies;
  - `handleIcon()` answers the delivery (the shape of the id is checked before the file is
    opened);
  - `handleOwnIconUpload()` answers the front plane of the upload;
  - the two new branches of `handle()`: `assets/icon/{icon_id}` (before the resolution of the
    path, like the logo) and `me/icon` (with the reserved segments of the users).
- `src/TowerPhp/Presentation/TowerController.php`:
  - the new `ACTORS` constant and the `IconUploadService` dependency;
  - `handleUserIconUpload()` answers the API plane of the upload;
  - `handleActorIconUpload()` answers the actor plane of the upload. It sits **behind** the
    authentication of the machine plane: an icon of an actor is written into the tower, and only
    a caller of the machine plane may write it;
  - `addressesActorIcon()` recognises `actors/{namespace}/{actor_id}/icon`.
- `src/TowerPhp/Bootstrap/TowerBootstrap.php` — `iconDirectory()` derives `data/icons` the way
  `repositoryRoot()` does; the bootstrap builds the `IconStore` and the `IconUploadService` and
  hands them to both controllers.
- `src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php` — the seed keeps the profile of an account that
  is already in the tower (`bio`, `icon_id`, `locale`, `created_at`). The seed runs on **every**
  request when `TOWER_SEED=1`, and it used to write `icon_id = NULL` over the icon that a user
  had just uploaded (the same was true of the bio of piece A). The seeding is still idempotent.
- The seven theme style sheets (`src/TowerPhp/Presentation/Front/Themes/*.css`) — the rule of
  `.header-avatar-image`, right after the rule of `.header-avatar-letter`, in the shape of the
  existing `.header-avatar`:

  ```css
  .header-avatar-image {
    display: block;
    width: 100%;
    height: 100%;
    object-fit: cover;
    border-radius: 999px;
  }
  ```

- `tools/bump_conformance_fixture_version.py` — the decided item `tower-icon-upload-v1` of the
  fixture `front.golden.json`. The tool was missing the four items of the disclosure stages
  (TOWER-11-DISCLOSURE-STAGES, fixture 1.8.0) that the two front fixtures carry, so a run of the
  tool dropped them; they are back in the tool as the shared constant `STAGE_ITEMS`, and a run of
  the tool is now faithful to the fixtures.
- `tests/conformance/v1/*.json` — the fixture set goes **1.8.0 → 1.8.1**. The change is the
  version and the decided item only; **no case and no assertion was added or changed**. The
  manifest records the new digests; the case counts are unchanged (`front.golden` 26,
  `front.levels.golden` 76).
- `docs/tower/conformance.md` — the section 7.15 (the decided item and its reasoning), the entry
  of the revision history for 1.8.1, and the version of the fixture set in the header.

Not changed, by design: `src/Tower/` (C#) is untouched (the instruction says so, and the fixture
change carries no case). The actor profile Push is piece C. The badges are M2-5.

## Verification

`php -l` on all fifteen changed and added PHP files: no syntax errors.

`bash tools/test_tower_icon_upload.sh` (new) — **all 38 checks passed**:

1. a PNG of at most 512 KiB on `POST /api/v1/users/{user_name}/icon` → 200, the answer carries
   `status: ok` and an `icon_id` of 16 hex digits,
2. the same PNG on `POST /me/icon` (session cookie) → 200 with **the same** `icon_id`; the same
   plane without a session → 401,
3. the refusals, all `400 invalid_icon`: a PNG of more than 512 KiB, a GIF, an SVG, a file that
   is not an image, and a PNG of 600 by 600 pixels,
4. the delivery: 200, `Content-Type: image/png`, `Cache-Control: public, max-age=86400`, an
   `ETag` of 64 hex digits, and the bytes are the bytes that were uploaded; the delivery without
   a credential is a 200 as well,
5. the refusals of the delivery: `/assets/icon/ZZZZ` → 404, and an id of the right shape that the
   tower does not hold → 404,
6. exactly one file under `data/icons/`, named `data/icons/{icon_id}.png`; the row of the account
   carries the 16 hex digits in `front_accounts.icon_id`; the table of the accounts holds no path
   column,
7. the header of the front carries `<img class="header-avatar-image">` and **no** letter element
   beside it; a viewer without an icon keeps the letter and has no image; all seven themes carry
   the rule of `.header-avatar-image`.

The existing smokes, all `bash tools/<name>.sh`, all passed (logs under `tools/out/`):
`test_tower_user_profile`, `test_tower_user_registration`, `test_tower_bootstrap`,
`test_front_user_pages`, `test_front_admin_page`, `test_front_login`, `test_front_pages`,
`test_front_levels`, `test_front_header`, `test_front_theme`, `test_front_stages`,
`test_front_cache`, `test_front_deleted_milestone`, `test_push_content_idempotency`.

Conformance, current line counts:

- `dotnet run --project tests/conformance/ConformanceHarness -- --self-test`:
  `conformance: 515/515 passed, 0 failed`.
- PHP tower (fresh database, `TOWER_SEED=1`, port 8399) with the seven scope tokens:
  `conformance: 192/192 passed, 0 failed` (report under `tools/out/conformance-run/`).
- `dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness`: the suite
  accepts the reference tower and detects every injected defect.
- `dotnet build MeOwVERsE.sln`: 0 errors (the 4 warnings are pre-existing).

## The acceptance items, one by one

1. `POST .../api/v1/users/{user_name}/icon` with a PNG of at most 512 KiB → 200 and an `icon_id`
   of `^[0-9a-f]{16}$`; `POST .../me/icon` with a session → 200 with the same id. **Met.**
2. More than 512 KiB → `400 invalid_icon`; a non-image, a GIF and an SVG → `400 invalid_icon`; a
   PNG of more than 512 by 512 pixels → `400 invalid_icon`. **Met.**
3. `GET .../assets/icon/{icon_id}` → 200, the bytes are the bytes, `Content-Type: image/png`,
   `Cache-Control: public, max-age=86400`, an ETag, and a 200 without an authentication.
   **Met.**
4. `GET .../assets/icon/ZZZZ` → 404; an id of 16 hex digits that the tower does not hold → 404.
   **Met.**
5. One file appears under `data/icons/` and `front_accounts.icon_id` holds the 16 hex digits;
   `front_accounts` holds no path column. **Met.**
6. The header of the front holds the `header-avatar-image` image and does not draw the letter
   beside it. **Met.**
7. The new smoke `tools/test_tower_icon_upload.sh` passes every item; the existing smokes (the set
   of the acceptance item 6 of piece A plus `test_tower_user_profile`) all pass. **Met.**
8. The conformance `--self-test` passes every case after the version bump, the PHP tower passes
   192/192, and every changed PHP file is `php -l` clean. **Met.**
9. This report. **Met.**

## Open items

- **The actor plane of the upload is wired but not complete.** `POST .../api/v1/actors/{ns}/{id}/icon`
  validates the bytes, writes the file and answers with the `icon_id`, behind the authentication of
  the machine plane. It does **not** push an `actor-profile` entry into the ledger: that is piece
  C, and the design 5.5 says the icon travels with its identification and the bytes stay in the
  tower. The wiring is in place so that piece C only has to add the Push.
- **The permission of the actor plane is not decided yet.** The entrance accepts any actor token
  of the machine plane. The design 5.7 says the namespace of the actor comes from the owner and
  that an actor outside the namespace of the caller is refused with 403 `permission_denied`; the
  namespace of an owner is derived in piece C (the actor profiles), so the check waits for it.
- **The `TOWER_SEED=1` seeding no longer takes the profile of an account away.** The seed runs on
  every request, and it used to write `icon_id = NULL` (and `bio = ''`) over the profile of the
  users. It now keeps the `bio`, the `icon_id`, the `locale` and the `created_at` of an account
  that is already in the tower. This touches piece A's `bio` as well, and it is the reason the
  icon survives a request.
- **The icon of the front is shown in the header of the viewer only.** The page of another account
  (`/users/{user_name}`) and the badges (M2-5) do not draw the icon yet: the badges are out of
  scope, and the page of another account is the business of the pieces that follow.
- **The `data/icons/` directory is not under the `data/` of a configurable tower.** The path is
  derived from `TowerBootstrap::repositoryRoot()`, exactly as `TowerBootstrap::defaultDatabasePath()`
  derives the path of the database. A tower that is installed elsewhere puts its icons next to
  its database.
- **The conformance fixture carries the decision, not a case.** The decided item
  `tower-icon-upload-v1` is recorded in `front.golden.json` and in the section 7.15 of
  `docs/tower/conformance.md`. No case was added, for the reason the section 7.15 writes down:
  the upload of an icon is a management operation of the whole tower, and it does not fit the
  premise of the suite (every golden file observes a ledger of its own). The C# copy
  (TOWER-M2-6) can write its test from the decided item.
- **`locale` has no display effect** (column only, per the auditor ruling of piece A), and the
  `bio` of piece A is not carried into `FrontUser` (also optional there).
