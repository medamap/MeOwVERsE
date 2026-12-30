# TOWER-M2-4C worker report (MCT-0040 piece C): the actor profiles (the kind `actor-profile` and the registration API)

## What was built

The profile of an actor is a ledger entry of a new kind, and the tower answers the operations on
the actors of the front.

- **The kind** `actor-profile` (`EntryKind::ACTOR_PROFILE`). It is a known kind, and it is in
  neither `ticketDependent()` nor `stateTransition()`.
- **The attribution**: `SqliteLedgerRepository::domainOfEntry()` answers `null` for it, the same
  way it does for `node` and `event`. The entry is a common entry of the repository and it is
  delivered to every scope of the repository (domain design 2.3). The pull of `GET /api/v1/pull`
  therefore shows it.
- **The payload** carries the seven members of the design 5.5: `namespace`, `actor_id`,
  `display_name`, `bio`, `icon_id`, `kind` and `owner_user_id`. The bytes of the icon are not in
  it (design 5.4 and 5.5).
- **The registration** `POST /{repository}.mewmew/api/v1/actors` takes
  `{"actor_id":"writer","display_name":"Writer","bio":"...","kind":"writer"}`. The namespace is
  **not** in the request: it is derived from the owner (`ActorNamespace::ofUser()`), and a request
  that names a foreign namespace is refused with 403 `permission_denied`. The answer is
  `{"status":"ok","actor_id":"actor:delegate-1:writer","namespace":"delegate-1","display_name":"Writer"}`.
- **The change** `PATCH /{repository}.mewmew/api/v1/actors/{namespace}/{actor_id}` adds a new
  entry. The ledger is append only, so the old entry stays in the ledger. A change in the
  namespace of somebody else is refused with 403 `permission_denied`.
- **The list** `GET /{repository}.mewmew/api/v1/actors` holds the actors of the namespace of the
  caller (an administrator reads the actors of every namespace), and **the detail**
  `GET .../api/v1/actors/{namespace}/{actor_id}` holds one actor.
- **The icon entrance** `POST /{repository}.mewmew/api/v1/actors/{namespace}/{actor_id}/icon`
  calls the service of piece B (`IconUploadService::uploadActor()`). The bytes are validated and
  saved by that service; the answer is `{"status":"ok","icon_id":"..."}`.
- **The registration goes through the Push.** The service builds the entry of the kind
  `actor-profile` and hands it to the existing `PushService`, so the entry goes through the same
  inspections as every other entry (the shape, the sha256, the scope, the authority, the content
  idempotency, the name rules, the freeze and the state transition). The entry belongs to no
  domain, so the scope check, the authority check and the freeze check pass through it, exactly
  as the existing rule of the common entries says.

## The two rulings of the auditor, and how they are honoured

### U-4 (the identity aggregation): `IdentityKey` was **not** touched

`src/TowerPhp/Domain/Entries/IdentityKey.php` is **unchanged**. `IdentityKey::of()` still answers
`null` for an entry of the kind `actor-profile`, and `SqliteLedgerRepository::splitIdentityKey()`
still expects the three parts it always expected. The consequence is the one the ruling asks
for: the content idempotency does **not** cover the actor profile, so **every push of an actor
profile is a new entry** (verified: registering the same actor with the same content twice leaves
two entries in the ledger, with the same sha256 and with different ids).

The aggregation is on the **read side**, in a function of its own, in the same spirit as the
aggregation of the tickets (`LedgerIdentity`):

- `ActorProfileService::merge()` — the merged view of the entries of one identity. The entries
  are walked from the oldest to the newest, and **every field is taken from the newest entry that
  carries it**. The carrying of a field is decided by the **key** of the payload and not by its
  value: an entry that carries `bio` with an empty string carries the field, and it clears the
  bio of the older entry. An entry that omits a field does not erase it.
- `ActorProfileService::profilesOf()` — the same aggregation over **all** the identities of the
  ledger, grouped by the pair of the namespace and the actor id.

The place of the aggregation function is the **Application layer**, in the new
`ActorProfileService` (`src/TowerPhp/Application/Front/ActorProfileService.php`). The service is
the one entrance of the actor profiles: the registration, the change, the list and the detail go
through it, and so does the screen of piece D (the instruction names the same entrance for it).

### U-5 (`actor_aliases`): out of scope

Nothing of the alias table and nothing of the migration of the existing actors was implemented.
The existing actor identities (`actor:boss`, `actor:worker:mc`, `actor:worker:cue`,
`actor:worker:tetra`, `actor:auditor:top`) are **not** touched by this piece: no entry of the
kind `actor-profile` was created for them and no existing identity was rewritten.

### U-6 (the grammar of the actor id): in `ActorNamespace`

`ActorNamespace::isValidActorId()` is the new check: lowercase letters, digits, hyphens and
underscores, **1 to 32 characters** (the design 4.1). The constants `ACTOR_ID_MINIMUM` and
`ACTOR_ID_MAXIMUM` carry the two bounds. The check sits in `ActorNamespace` so that the copy to
C# (M2-6) has one place to read: the same file, the same class, the same method name.

## Changed files

New:

- `src/TowerPhp/Domain/Front/ActorProfile.php` — the value of the profile: the namespace, the
  actor id, the display name, the bio, the identification of the icon, the kind, the owner and
  the two moments. `identity()` gives the complete identity `actor:{namespace}:{actor_id}`,
  `toWire()` gives the wire form, `toPayload()` gives the payload of the entry, and
  `ofEntry()` reads a profile out of an entry of the ledger.
- `src/TowerPhp/Domain/Front/ActorProfileOutcome.php` — the outcome of an operation on the
  actor profiles, with the reason codes `permission_denied` (403), `unauthorized` (401),
  `invalid_request` (400) and `not_found` (404).
- `src/TowerPhp/Application/Front/ActorProfileService.php` — **the one entrance** of the actor
  profiles. `register()`, `update()`, `list()`, `profileOf()` and `profilesOf()`; the aggregation
  of the entries of one identity is here, and so is the push of the entry.
- `tools/test_tower_actor_profiles.sh` — the smoke test (see below).

Changed:

- `src/TowerPhp/Domain/Entries/EntryKind.php` — the constant `ACTOR_PROFILE = 'actor-profile'`
  and its entry in `KNOWN`. Neither `ticketDependent()` nor `stateTransition()` was touched.
- `src/TowerPhp/Domain/Front/ActorNamespace.php` — `isValidActorId()` and the two bounds.
- `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` — `domainOfEntry()`
  answers `null` for the kind `actor-profile`.
- `src/TowerPhp/Presentation/TowerController.php`:
  - the new dependency `?ActorProfileService $actors = null` (the last one of the constructor,
    so the existing callers are unaffected);
  - the branch of `dispatch()` for `actors` and `actors/...`, in the same shape as the branch of
    `self::USERS`, and it resolves the credential with the **two planes** of the design 8.3
    (`operatorOf()`);
  - `handleActors()`, `handleActorRegister()`, `handleActorUpdate()`, `handleActorDetail()`,
    `handleActorList()` and `actorError()`;
  - the branch of the icon of an actor (`addressesActorIcon()`) now sits **before** the branch of
    the actors, because the icon entrance is behind the authentication of the **machine** plane
    while the operations on the actors open with the two planes of the front. Before the change the
    branch of the actors swallowed the icon entrance and answered 405.
- `src/TowerPhp/Bootstrap/TowerBootstrap.php` — the bootstrap builds the `ActorProfileService`
  with the `PushService` it already had and hands it to the controller.
- `tools/bump_conformance_fixture_version.py` — the decided item `tower-actor-profile-entry-v1` of
  the fixture `front.golden.json`.
- `tests/conformance/v1/*.json` — the fixture set goes **1.8.1 → 1.8.2**. The change is the
  version and the decided item only; **no case and no assertion was added or changed**. The
  manifest records the new digests; the case counts are unchanged (`front.golden` 26,
  `front.levels.golden` 76).
- `docs/tower/conformance.md` — the section 7.16 (the decided item and its reasoning), the entry
  of the revision history for 1.8.2, and the version of the fixture set in the header.

Not changed, by design: `src/Tower/` (C#) is untouched (the instruction says so, and the fixture
change carries no case). `IdentityKey.php` is untouched (the ruling U-4). The badges are M2-5 and
the screens are piece D.

## Verification

`php -l` on all the changed and added PHP files: no syntax errors. The sweep over every file of
`src/TowerPhp` is clean too.

`bash tools/test_tower_actor_profiles.sh` (new) — **all 82 checks passed**:

1. the registration by the session of an owner → 200, and the answer carries the status, the
   identity `actor:boss-admin:writer`, the namespace `boss-admin` and the display name,
2. the entry of the kind `actor-profile` is in the ledger and the pull of `GET /api/v1/pull`
   delivers it with the payload of the design 5.5 (the namespace, the actor id, the display name,
   the bio, the kind and the owner; the icon is null), and the attribution of the entry is `null`
   in the `entries` table,
3. the `actor_id` of the entry is the complete identity of the actor,
4. another owner registers the same actor id `writer` → 200, the two actors live side by side (two
   entries of the kind), the namespaces of the two entries differ and so do the identities,
5. the refusals of the registration: no credential → 401 `unauthorized`; a request that names the
   namespace of somebody else → 403 `permission_denied`; an actor id of 33 characters, an actor
   id with an upper case letter and an actor id with a slash → 400 `invalid_request` each; a
   registration without a display name → 400; a registration by an actor token of the machine plane
   → 403 (an actor token owns no namespace of the front),
6. the change → 200, the answer carries the new display name and the new bio and keeps the
   namespace and the kind, a new entry is added to the ledger and the old entry stays there (the
   ledger is append only),
7. the aggregation: the detail of the actor carries the new display name and the new bio; a change
   that names no field keeps the value it had; a change that empties the bio shows an empty bio
   (the newest entry that carries the field wins),
8. the refusals of the change: a change in the namespace of somebody else → 403
   `permission_denied`; a change of an actor that does not exist → 404; a change without a
   credential → 401,
9. the list and the detail: the list of an owner holds the actors of that owner and no other; the
   list of an administrator holds the actors of every namespace; the detail of an actor of
   somebody else → 403; the detail of an actor that does not exist → 404,
10. the icon entrance: a PNG → 200 and an `icon_id` of 16 hex digits, and the payload of the
    profile carries no bytes of the icon.

The existing smokes, all `bash tools/<name>.sh`, all passed (logs under `tools/out/`):
`test_tower_user_registration`, `test_tower_bootstrap`, `test_tower_user_profile`,
`test_tower_icon_upload`, `test_front_user_pages`, `test_front_admin_page`, `test_front_login`,
`test_front_pages`, `test_front_levels`, `test_front_header`, `test_front_theme`,
`test_front_stages`, `test_front_cache`, `test_front_deleted_milestone`,
`test_push_content_idempotency`.

Conformance, current line counts:

- `dotnet run --project tests/conformance/ConformanceHarness -- --self-test`:
  `conformance: 515/515 passed, 0 failed`.
- PHP tower (fresh database, `TOWER_SEED=1`, port 8399) with the seven scope tokens:
  `conformance: 192/192 passed, 0 failed` (report under `tools/out/conformance-run/`).
- `dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness`: the suite
  accepts the reference tower and detects every injected defect.
- `dotnet build MeOwVERsE.sln`: 0 errors (the 4 warnings are pre-existing).

**The number of the cases after the version bump is unchanged: `front.golden` 26 and
`front.levels.golden` 76.** The `--self-test` total is **515/515** before and after the bump,
because the piece adds a decided item and no case.

## The acceptance items, one by one

1. `POST .../api/v1/actors` (the session of the boss, the request of the instruction) → 200, and
   the answer is of the ruled shape
   (`{"status":"ok","actor_id":"actor:delegate-1:writer","namespace":"delegate-1","display_name":"Writer"}`).
   **Met.**
2. The entries of `GET .../api/v1/pull?since=0` carry the kind `actor-profile`, and the payload is
   of the ruled shape (`namespace` / `actor_id` / `display_name` / `bio` / `icon_id` / `kind` /
   `owner_user_id`). **Met.**
3. Another owner registers the same actor id `writer` → two entries with two namespaces and two
   identities. **Met.**
4. A registration outside the namespace of the caller → 403 `permission_denied`; no credential →
   401; a broken actor id (an upper case letter, 33 characters, `a/b`) → 400. **Met.**
5. The `PATCH` → 200, a new entry is added, the aggregated current value carries the new display
   name and the new bio, the old entry stays in the pull, and a change in the namespace of
   somebody else → 403. **Met.**
6. The existing inspections of the push (the shape, the sha256, the scope, the authority, the
   idempotency, the name collision, the freeze and the state transition) are not broken by the
   actor profile: the existing conforming cases pass as they did, and the PHP tower passes
   192/192. **Met.**
7. The new smoke `tools/test_tower_actor_profiles.sh` passes every item, and the existing smokes
   (the tower ones and the front ones) all pass. **Met.**
8. The `--self-test` passes every case after the version bump, the PHP tower passes 192/192, and
   every changed PHP file is `php -l` clean. **Met.**
9. This report. **Met.**

## Open items

- **The aggregation is in the Application layer, and it is not in `LedgerIdentity`.** The ruling
  U-4 asks for "an aggregation function of its own for the actor profile, in the same spirit as
  the aggregation of the tickets". The function is `ActorProfileService::merge()` (and
  `profilesOf()` over all the identities). It was **not** put into the `LedgerIdentity` class
  itself, because `LedgerIdentity` is the merged view of a ticket or of a milestone and it holds
  a `ticketId` / `domainId` / `slug` triple that does not fit the pair of the namespace and the
  actor id. The C# copy (M2-6) has the same choice to make; the decided item
  `tower-actor-profile-entry-v1` fixes the **rule** ("every field is taken from the newest entry
  that carries it"), not the name of the class.
- **The list and the detail were added beyond the letter of the instruction.** The instruction
  names the registration, the change and the icon entrance, and it says that the list goes through
  the same service (item 5: "the registration, the change and the list go through this service as
  their entrance"). The instruction does not give the path of the list. The paths
  `GET .../api/v1/actors` and `GET .../api/v1/actors/{namespace}/{actor_id}` were chosen here and
  are recorded in the decided item. If piece D needs another shape, the service is the entrance
  and the paths may be changed without touching the rules.
- **The permissions of the list and of the detail are decided here.** The list holds the actors of
  the namespace of the caller, and an administrator (a `boss` session) reads the actors of every
  namespace. An actor token of the machine plane owns no namespace of the front and is refused
  with a 403. The design 3.5 gives the permission of the actor owner to the owner of the
  namespace, and the design 5.7 gives the namespace to the owner, so the two fit together; but the
  design does not name the entry of the list, so this is a decision of this piece.
- **The change of an actor is refused with 404 when the actor does not exist**, after the
  permission check. The refusal of a foreign namespace comes first (403), so that the existence
  of another actor is never revealed (the rule of the design 3.6 that the operations on the users
  follow).
- **The registration pushes an entry whose `actor_id` is the identity of the actor.** The entry
  belongs to no domain, so the attribution is null and the entry is delivered to every scope.
  The `actor_id` of the entry is the **complete** identity of the actor
  (`actor:{namespace}:{actor_id}`), which is the form the machine plane uses (the design 4.1).
- **The caller of the push of the entry is built by the service, not by the authentication.** The
  operations on the actors open with the two credential planes of the design 8.3, and the front
  session carries a user and no actor token. The service therefore builds an `AuthenticatedCaller`
  whose actor id is the identity of the actor and whose scope is the whole repository (the entry
  belongs to no domain). The inspection of the push is the ordinary one and it does not look at
  the node of the caller.
- **The `actor_aliases` table and the migration of the existing actors are not here** (the ruling
  U-5 sends them to the ticket TOWER-M2-ALIAS). The `actor:boss` and the actors of the machine
  plane keep their identities and are not registered as actor profiles by this piece.
- **The `icon_id` of an actor is not put into the ledger by the upload.** The upload entrance of
  the design 5.7 answers with the identification of the icon, and the entry of the profile that
  carries it is written by a separate `PATCH` (or by a registration that names the `icon_id`).
  The wiring of piece B only prepares the bytes; the push of the entry that carries the
  identification is the business of this piece, and it is done by the change.
- **`created_at` and `updated_at` are not members of the payload.** The payload table of the
  design 5.5 has seven members and the two moments are not among them. The two moments are
  therefore read out of the ledger: `created_at` is the moment of the oldest entry of the
  identity and `updated_at` is the moment of the newest one (the rule of `LedgerIdentity`).
- **The bio of an actor is limited to 500 characters**, the limit of the design 5.1 for the self
  introduction of a user. The design gives no limit for the bio of an actor (the table of the
  design 5.3 says "free description, at most 500 characters" for the user profile and only "free
  description" for the actor), so the limit of the user was carried over. A bio that is longer is
  refused with a 400 `invalid_request`.
- **The reason code of a broken request is `invalid_request`.** The design 3.6 has no code of its
  own for the actor profile, and `invalid_request` is the existing code of a request of a wrong
  shape (the same code the registration of a user uses for a broken user name).
