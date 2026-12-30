# TOWER-M2-3B worker report (MCT-0055): the admin page of the front

## What was built

The front answers the boss-only admin page (`GET /{repo}.mewmew/admin`) that lists the accounts
of the repository and offers a registration form, and the form handler
(`POST /{repo}.mewmew/admin/users`), rendered by `AdminPageRenderer`.

## Changed files

- `src/TowerPhp/Presentation/Front/AdminPageRenderer.php` (new):
  `render(string $repository, array $users, ?string $error = null, ?FrontRenderContext $context = null): string`.
  Renderer name `story-admin`. The account list is a `<ul class="meta-list">` with the user name,
  the display name and the role of every `UserSummary`; no password is shown. The registration form
  posts `user_name`, `password`, `display_name` and `role` to `/{repo}.mewmew/admin/users`; the role
  `<select>` carries the `FrontUser::REGISTERABLE_ROLES` (boss is not registrable), `delegate-owner`
  is the default. A failed registration re-renders the page with the error in
  `<p class="form-error" role="alert">`. The form carries no CSRF token, like the sign-in form.
- `src/TowerPhp/Presentation/Front/FrontController.php`:
  - `ADMIN_SEGMENT` constant,
  - the optional constructor dependency `?AdminPageRenderer $adminPage` as the trailing argument,
  - the dispatch of `['admin']` and `['admin', 'users']` before the GET-only check,
  - `handleAdminPage()`, `handleAdminUsers()`, `adminScreenMissing()` and `renderAdminPage()`:
    the shared preamble refuses a wiring without the screens (404), looks the repository up with
    `find()` so an unknown repository is a 404, authenticates the session (401 without a credential)
    and refuses a non-boss with 403 `permission_denied` before any data is read (a plain
    delegate-owner therefore never sees the account list). Only the administrator reaches the data.
  - `handleAdminUsers()` reads `formBody()` and registers through
    `UserRegistrationService::register(UserOperator::ofUser($user), $fields)` — the same entry point
    as `POST /api/v1/users` — so the keys `user_name`, `password`, `display_name`, `role` are
    shared with the API. Success answers a 302 redirect to `/{repo}.mewmew/admin`; a taken user name
    re-lists the accounts and re-renders the page with the outcome detail and the error paragraph.
  - `renderAdminPage()` answers 200 with the content type, the theme headers and
    `X-Tower-Front-Renderer: story-admin`; the context is built like `renderUserPage()` and carries
    no viewer (the admin page is not a personal screen).
- `src/TowerPhp/Bootstrap/TowerBootstrap.php`: the `AdminPageRenderer` import and
  `new AdminPageRenderer()` wired into the `FrontController` after `new UserPageRenderer()`.
- `tools/test_front_admin_page.sh` (new): the smoke test of the screens (see below).

## Verification

`php -l` on `FrontController.php`, `TowerBootstrap.php` and `AdminPageRenderer.php`: no syntax errors.

`bash tools/test_front_admin_page.sh` — all checks passed:

- `GET /front.mewmew/admin` without a cookie: 401,
- a `delegate-owner` user is made by `POST /api/v1/users` (boss actor token) and signs in on the
  front; `GET /front.mewmew/admin` for it: 403,
- `GET /front.mewmew/admin` with the boss cookie: 200, the list carries the seeded `boss`,
  the role select carries `delegate-owner` selected and no `boss` option, no password leaks,
- the form posted as the boss (`admin-form-user`): 302 with `Location: /front.mewmew/admin`,
  the new account shows up in `GET /api/v1/users` with the boss token,
- a duplicate registration (`user_name` taken): 200 with `class="form-error"`, the page stays
  usable,
- `GET /unknownrepo.mewmew/admin` with the boss cookie: 404.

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
| `test_front_user_pages` | PASS |
| `test_tower_bootstrap` | PASS |
| `test_tower_user_registration` | PASS |

No commit, push or merge was performed.