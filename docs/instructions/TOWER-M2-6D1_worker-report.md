# TOWER-M2-6D1 worker report (MCT-0071 piece D-1): the profile columns of the front accounts in the C# tower

- Ticket: **MCT-0071** = TOWER-M2-6D1 (the C# mirror of TOWER-M2-4A, the piece D-1 of the
  TOWER-M2-6 split of MCT-0042).
- Branch: `ticket/MCT-0071` (the branch HEAD was `a4cec01`, the same commit as `develop`).
- The behavioral original is the PHP tower of MCT-0060 (TOWER-M2-4A), whose worker report is
  `docs/instructions/TOWER-M2-4A_worker-report.md`.
- `src/TowerPhp` was not touched. Nothing was committed, pushed or merged.

## 1. The ported range

D-1 is the profile of a user of the front: the four columns of `front_accounts` (`bio`, `icon_id`,
`locale`, `created_at`), the `LocalAccount` that carries them, and the read/write paths of the
profile (registration, change, detail and the summary). The acceptance gates of the ticket are the
three of prep §1.6: a direct PHP-vs-C# comparison, a C# smoke that mirrors the PHP smoke item for
item, and the conformance self-test as a regression gate only (515/515, the count is not raised).

### 1.1 What was already in the C# tower, and what this ticket changed

The audit of the C# tower against the PHP original found that **the whole of D-1 had already
landed in the C# tower with the M2-6B port** (commit `6c640a4`, "Port TOWER-M2-2 user registration
API and roles to the C# tower"), because the M2-6B port carried the `LocalAccount`, the store and
the registration service with the profile fields in them. The pieces were therefore audited
one by one against the PHP original, and the one difference that was found was fixed.

The audit compared, item for item:

| The PHP original (MCT-0060) | The C# tower | The verdict |
|---|---|---|
| `TowerDatabase::migrate()` → `addProfileColumnsToTheFrontAccounts()` (`PRAGMA table_info` + one `ALTER TABLE` per missing column, the rows are never UPDATEd) | `TowerDatabase.Migrate()` → `AddProfileColumnsToTheFrontAccounts()` (`src/Tower/Infrastructure/Persistence/TowerDatabase.cs:276`) | **the same** (same four columns, same definitions, same order, same guard) |
| the CREATE of `front_accounts` with the four columns after `stage` | `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:211` | **the same** |
| `LocalAccount` with the 11 arguments (the profile ones after `stage`, all defaulted) | `src/Tower/Domain/Front/LocalAccount.cs:34` (the profile ones after `stage`, all defaulted) | **the same** |
| `LocalAccountStore::all()` reads the four columns through `bioOf()` / `iconIdOf()` / `localeOf()` / `createdAtOf()`, a column that is not there reads as the default | `src/Tower/Infrastructure/Front/LocalAccountStore.cs` | **fixed** (see §1.2) |
| `LocalAccountStore::save()` writes the four columns, `created_at` is left out of the `DO UPDATE SET` (write once) | `src/Tower/Infrastructure/Front/LocalAccountStore.cs:100` | **the same** |
| `UserSummary::toWire()` carries `bio` | `src/Tower/Domain/Front/UserSummary.cs:74` (8 members, `bio` among them) | **the same** |
| `UserRegistrationService::register()` takes the `bio`, refuses a bio over 500 characters with `invalid_request`, writes `created_at = gmdate('Y-m-d\TH:i:s\Z')` | `src/Tower/Application/Front/UserRegistrationService.cs:91` | **the same** |
| `UserRegistrationService::update()` takes the `bio` as a partial change, refuses a bio over 500 characters with `invalid_request`, keeps `iconId` / `locale` / `createdAt` | `src/Tower/Application/Front/UserRegistrationService.cs:233` | **the same** |
| `UserRegistrationService::summaryOf()` passes the `bio` into the summary | `src/Tower/Application/Front/UserRegistrationService.cs:434` | **the same** |
| `UserPageRenderer::render()` draws the row `data-meta="bio"`, label 「自己紹介」, escaped | `src/Tower/Presentation/Front/UserPageRenderer.cs:84` | **the same** (the same HTML, byte for byte) |
| `FrontSeedPlan` passes the defaults of the five trailing arguments | `src/Tower/Bootstrap/Seed/FrontSeedPlan.cs:120` | **the same** (and it keeps the profile of an account that is already in the tower) |
| `locale` is a column only and is never drawn (the auditor ruling) | no `data-meta="locale"` in the C# front | **the same** |
| `icon_id` is a column only in this piece (the upload and the delivery are piece B) | the C# tower writes no `icon_id` yet | **the same** (the column exists and stays NULL) |

### 1.2 The one difference that was found and fixed

The PHP store reads the columns of the profile defensively: `bioOf()` is
`$row['bio'] ?? null` and `stageOf()` is guarded by `array_key_exists('stage', $row)`. **A column
that the table does not carry reads as the value that is not there** — the empty bio, the null
icon, the locale `ja`, the null registration time.

The C# store read the columns with `reader.GetOrdinal("bio")`, and `GetOrdinal` **throws** when
the table carries no column of that name. The C# tower never hit the throw in practice (the
migration of the database runs before the store is read), but the behaviour was not the behaviour
of the original, and a store that reads a table of the old shape failed on it.

**The fix** (`src/Tower/Infrastructure/Front/LocalAccountStore.cs`): `All()` collects the names of
the columns the table carries once, and the readers take that set. A column that is not there reads
as the default, exactly like the PHP original:

- `StageOf(reader, columns)` → null,
- `BioOf(reader, columns)` → the empty string,
- `IconIdOf(reader, columns)` → null,
- `LocaleOf(reader, columns)` → `ja`,
- `CreatedAtOf(reader, columns)` → null.

This is the only change of the source code of this ticket. It is one file and it is
`src/Tower/`.

### 1.3 The tools that were added

- `tools/test_tower_user_profile_cs.sh` (new): the C# smoke of the profile. It walks the seven
  acceptance items of the PHP smoke (tools/test_tower_user_profile.sh) **in the same order and with
  the same checks**, including the migration of a database of the old shape.
- `tools/compare_tower_user_profile_php_cs.sh` (new): the direct PHP-vs-C# comparison of the
  profile flows. It boots the two towers side by side, sends the same requests to both and compares
  the status codes and the load bearing fields of the answers.

## 2. The measured results

### 2.1 The C# smoke (acceptance 1)

`bash tools/test_tower_user_profile_cs.sh` — **all 22 checks passed**, exit 0
(log: `tools/out/user-profile-test-cs.log`):

1. the fresh database carries `bio,icon_id,locale,created_at` (PRAGMA),
2. a database of the old shape (no profile columns, one pre-existing row) is migrated in place,
   the four columns appear, and the row keeps its values
   (`legacy-user,Legacy User,boss,public,,NULL,ja,NULL`),
3. the boss registers `profile-user` with a bio on `POST /api/v1/users` → 200, and
   `GET /api/v1/users/profile-user` carries the bio,
4. the user signs in on the front → 302 with a `mewmew_front_session` cookie,
5. `GET /front.mewmew/me` (the session as a cookie) carries the `data-meta="bio"` row and the
   value,
6. a PATCH of the own bio → 200; the detail and the own page show the new bio, the old bio is
   absent,
7. a 501-character bio is refused on both the registration and the change with 400 and reason
   `invalid_request`, and the bio is left alone after the refusal.

**The check names of the C# smoke and of the PHP smoke are identical, item for item** (verified
with a `diff` of the two logs: `tools/out/user-profile-test-php.log` against
`tools/out/user-profile-test-cs.log`; both carry 22 checks and no failure).

`bash tools/test_tower_user_profile.sh` (the PHP smoke, unchanged) — **all 22 checks passed**,
exit 0 (log: `tools/out/user-profile-test-php.log`).

### 2.2 The direct PHP-vs-C# comparison (acceptance 2)

`bash tools/compare_tower_user_profile_php_cs.sh` — **53 checks passed, 0 differences found**,
exit 0 (log: `tools/out/user-profile-compare.log`).

What it compares:

| The step | What is compared |
|---|---|
| 1. the shape of the columns | the whole `PRAGMA table_info('front_accounts')` of the two databases: the name, the kind, the nullability and the default of every column, and the four profile columns by name |
| 1b. the migration of a database of the old shape | a database of the old shape (no profile columns, one row `legacy-user`) is made on both sides, the tower is started on it, and the four columns and the values of the row are compared after the migration |
| 2. the registration with a bio | the status code, `status`, `user_id`, `user_name`, `role`, `display_name` |
| 3. the detail | the status code and the eight members of the summary (`user_id`, `user_name`, `display_name`, `role`, `domain_ids`, `has_actors`, `stage`, `bio`) |
| 4. the row of the user in the database | `user_name`, `display_name`, `role`, `domain_ids`, `stage`, `bio`, `icon_id`, `locale`; the registration time is compared for its shape (it is there, and it is an instant), because it is the clock of the run |
| 5. the sign in on the front | the status code and the presence of the session cookie |
| 6. the own page `/me` | the status code, the row of the bio (the HTML of the `data-meta="bio"` line), the value of the bio, and the fact that **no locale is drawn** |
| 7. the change of the bio by the user itself | the status code and the eight members of the summary |
| 8. the own page after the change | the status code, the new bio, and the fact that the old bio is not drawn |
| 9. a bio over 500 characters | the status code (400), the reason code (`invalid_request`) and the detail of the refusal, on the registration and on the change; and the bio is left alone after the refusal |
| 10. the registration time is write once | the stored registration time is unchanged after a change of the display name, and unchanged after a change that names the registration time |
| 11. the rows of the accounts | every row of `front_accounts` of the two databases, member by member |

### 2.3 The build and the suites (acceptance 3)

| The command | The result |
|---|---|
| `dotnet build MeOwVERsE.sln -c Release` | **Build succeeded. 0 Error(s)**, 4 warnings (the four warnings of `xUnit1031` / `xUnit2029` / `xUnit2031` that were already there) |
| `dotnet test tests/MeOwVERsE.Tests.Domain -c Release` | **Passed! — Failed: 0, Passed: 722, Skipped: 0, Total: 722** |
| `dotnet test tests/MeOwVERsE.Tests.Contract -c Release` | **Passed! — Failed: 0, Passed: 505, Skipped: 0, Total: 505** |
| `dotnet test tests/MeOwVERsE.Tests.E2E -c Release` | **Passed! — Failed: 0, Passed: 419, Skipped: 0, Total: 419** |
| `dotnet run --project tests/conformance/ConformanceHarness -- --self-test` | **conformance: 515/515 passed, 0 failed** (the count was not raised) |

### 2.4 The existing smokes (no regression)

The fourteen PHP smokes, all `bash tools/<name>.sh`, all passed (exit 0, logs under `tools/out/`):
`test_tower_user_registration`, `test_tower_user_profile`, `test_tower_bootstrap`,
`test_front_user_pages`, `test_front_admin_page`, `test_front_login`, `test_front_pages`,
`test_front_levels`, `test_front_header`, `test_front_theme`, `test_front_stages`,
`test_front_cache`, `test_front_deleted_milestone`, `test_front_actor_profiles`,
`test_tower_actor_profiles`.

The four C# smokes, all `bash tools/<name>.sh`, all passed: `test_tower_user_registration_cs`,
`test_tower_bootstrap_cs`, `test_front_users_cs`, `test_front_admin_cs`.

The comparison of the users of the M2-6B, `bash tools/compare_tower_user_registration_php_cs.sh`,
passed too (no difference), so the change of the store did not move the answers of the users.

## 3. The differences from the PHP original

**There is no difference in the behaviour that the acceptance of D-1 measures.** The two towers
answer the same on every step of the comparison of §2.2, and the two smokes carry the same checks
with the same results.

The differences that are left, and that are not the behaviour of D-1:

1. **The shape of the harness is not the shape of the PHP tower.** The C# tower answers the sign in
   of the machine plane on `POST /{repo}.mewmew/sign-in` with a JSON body and a token in the
   answer, and the C# tower holds the actor tokens of the seed plan in the same database as the
   accounts. The PHP tower answers the sign in of the front on `POST /{repo}.mewmew/login` with a
   form body and the token in a cookie. The comparison drives the two towers with their own way of
   signing in, and compares the answers.
2. **`created_at` is the clock of the run.** The PHP tower writes `gmdate('Y-m-d\TH:i:s\Z')` and
   the C# tower writes `DateTimeOffset.UtcNow` in the same shape. The two values are the same
   second only when the two towers start in the same second, so the comparison compares the **shape**
   of the value and compares the **value itself inside one side** (the write once check), and never
   the value across the two sides.
3. **The tower of the C# side migrates the database when the host starts; the tower of the PHP side
   migrates it when the kernel is built, which is on the first request.** The comparison of the
   migration (§2.2, step 1b) therefore sends one request to the tower of the old shape before it
   reads the database. The migration itself is the same on both sides.
4. **The C# store was made tolerant of a table of the old shape, and the PHP store was already
   tolerant.** This is the fix of §1.2, and it is the only difference of the source code of this
   ticket.

## 4. What was not done, and why

- **`icon_id` is a column only.** The upload of the icon and the delivery of it are the piece D-2
  (TOWER-M2-6D2), and the writing of the value of the column belongs to it. The column exists, it
  is read, and it stays NULL.
- **`locale` is a column only.** The multi-language display is out of the scope of the design
  (5.2 fixes the existence of the column), and the auditor ruling of the instruction says so. The
  comparison checks that neither tower draws it.
- **`LocalAccountProvider` / `FrontUser` do not carry the `bio`.** The instruction of M2-4A (item
  5) leaves it optional, and the PHP original leaves it out too. The front session authenticates
  through the store, so it changes nothing.
- **The conformance fixtures were not touched and the count was not raised.** The acceptance of the
  instruction (and prep §1.6) says the self-test is a regression gate. The gate for the piece is
  the smoke and the direct comparison, and both are in `tools/`.
