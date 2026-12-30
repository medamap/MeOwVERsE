# TOWER-M2-3A worker report (MCT-0054): the user pages of the front

## What was built

The front answers the page of the own account (`/me`) and the page of another account
(`/users/{name}`), rendered by `UserPageRenderer` (TOWER-M2-3A).

## Changed files

- `src/TowerPhp/Presentation/Front/UserPageRenderer.php` (new, previous session):
  `render(string $repository, UserSummary $user, ?FrontRenderContext $context = null): string`.
  Renderer name `story-user`; the page carries the user name, the display name and the role.
- `src/TowerPhp/Presentation/Front/FrontController.php`:
  - `ME_SEGMENT`/`USERS_SEGMENT` constants and the optional constructor dependencies
    `?UserPageRenderer $userPages` and `?UserRegistrationService $users` (previous session),
  - the dispatch of `['me']` and `['users', name]` before the path resolution (previous session),
  - `handleMe()` and `handleUserPage()` (this session): the shared preamble refuses a wiring
    without the screens (404), looks the repository up with `find()` so that an unknown repository
    is a 404 and no repository is created on the spot, and authenticates the session (401 without
    a credential). `handleUserPage()` refuses a plain user with 403 `permission_denied` before any
    lookup. The detail is read with `UserRegistrationService::detail()` and the outcome is turned
    into a response with `status()`/`reason`/`detail`; an unknown user is a 404.
  - `renderUserPage()` builds the `FrontRenderContext` as `handleBootstrapScreen` does and answers
    200 with the same content-type and theme headers.
  - `UserSummary` import added.
- `src/TowerPhp/Bootstrap/TowerBootstrap.php`: the `FrontController` is wired with
  `new UserPageRenderer()` and the existing `$users` (`UserRegistrationService`) as the two trailing
  arguments; the `UserPageRenderer` import was added.
- `tools/test_front_user_pages.sh` (new): the smoke test of the screens (see below).

## Verification

`php -l` on `FrontController.php`, `TowerBootstrap.php` and `UserPageRenderer.php`: no syntax
errors.

`bash tools/test_front_user_pages.sh` — all checks passed:

- `GET /front.mewmew/me` without a cookie: 401,
- with the boss cookie: 200, the page carries the display name `Boss` and the role `boss`,
- a `delegate-owner` user is made by `POST /api/v1/users` (boss actor token) and signs in on the
  front,
- `GET /front.mewmew/users/boss` as the delegate-owner: 403,
- `GET /front.mewmew/users/{created}` as the boss: 200 with the display name and the role,
- `GET /front.mewmew/users/nonexistent` as the boss: 404,
- `GET /unknownrepo.mewmew/me` with the boss cookie: 404.

The existing front smokes, all run with `bash` after the wiring:

| test | result |
| --- | --- |
| `test_front_pages` | PASS |
| `test_front_login` | PASS |
| `test_front_levels` | PASS |
| `test_front_header` | PASS |
| `test_front_theme` | PASS |
| `test_front_stages` | PASS |
| `test_front_cache` | PASS |
| `test_front_deleted_milestone` | PASS |
| `test_tower_bootstrap` | PASS |
| `test_tower_user_registration` | PASS |

## Open items

- `format=json` for the `/me` and `/users/{name}` screens is left out, per the scope of the
  instruction: the screens answer HTML only, like the bootstrap screen guidance. The JSON shape of
  the user detail already exists on the API plane (`GET /api/v1/users/{name}`).