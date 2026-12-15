# TOWER-8-HEADER — the front header: logo home link, sign in / sign out, viewer avatar

Ticket: (assigned at registration). Milestone: TOWER-M1. Tower: PHP only in this ticket (the C#
tower takes the header in a later copy ticket, as with TOWER-7).

## What the boss asked for (2026-12-16)

1. Clicking the logo at the top left returns to the top page of the repository.
2. At the top right, an anonymous viewer sees a "Sign in" link; an authenticated viewer sees
   "Sign out".
3. An authenticated viewer also sees a round user icon at the top right — the classic circle
   avatar. Front accounts have no image field yet, so the circle carries the first character
   of the viewer's display name (fall back to the user name). A later ticket (user profiles)
   will let it show a registered image; build the markup so the letter can be replaced by an
   image without restructuring the header.

## Where things live (measured, do not re-derive)

- The logo markup is `FrontLogo::markup($repository)` in
  `src/TowerPhp/Presentation/Front/FrontLogo.php`; the pages are composed by
  `PlainHtmlRenderer` and the login page by `LoginPageRenderer`.
- The repository top address is `/{repository}.mewmew`.
- The front controller (`FrontController::handle`) already knows the viewer:
  `$this->authentication->authenticate($this->credentialOf($request))` returns the front user
  or null. The render context (`FrontRenderContext`) does not carry the viewer yet — plumb it
  (an optional viewer value with display name / user name) from the controller into the
  renderer. The login page is rendered for anonymous viewers; keep its header consistent
  (logo link, no sign-out/avatar there unless the viewer is signed in).
- Sign in goes to the existing login route of the repository (`/{repository}.mewmew/login`).
  Sign out uses the existing logout route — read `FrontController::handleLogout` and use
  exactly the method and path it implements; do not invent a new route.
- The JSON answers are the conformance contract: they must not change at all. The header is
  HTML-only.

## Rules

- The header appears on every HTML page of the front (repository top, domain, milestone,
  ticket, and the login page where it makes sense), always with the same markup shape.
- The avatar circle and the sign in / sign out links are styled for all 7 themes. Put the
  geometry (round, size, alignment) in the shared front styles and let each theme's colours
  decide the avatar's background and letter colour, the way the themes already divide that
  labour. No external resources, no images, no JavaScript for the header.
- Escape the display name / initial the same way the surrounding markup escapes text.
- The auto-refresh of the options must not resurrect a stale header state: the header is
  rendered per request from the current credential, nothing is cached in a cookie.
- Do not touch `src/Tower` (the C# tower), the conformance fixtures, or the JSON wire.

## Verification (all of it, measured by the worker, reported with numbers)

1. A new smoke `tools/test_front_header.sh` (bash, same shape as the other front smokes,
   everything under tools/out/) that boots the tower with the levels seed and asserts:
   - the logo is wrapped in a link whose href is the repository top, on the top page and on
     a ticket page;
   - an anonymous page contains "Sign in" and no "Sign out" and no avatar;
   - an authenticated page (the front seed credential the levels smoke uses) contains
     "Sign out", the avatar element, and the expected initial letter;
   - the JSON of the same pages is byte-identical in shape to before (assert the target
     level fields only — the smoke of the levels already covers the rest).
2. The existing smokes still pass: pages, login, theme (106), levels (all).
3. Conformance self-test and the conformance run against the PHP tower still pass at the
   current fixture version (1.6.0), on a fresh database.
4. `php -l` on every changed PHP file.

## Report

Write `docs/instructions/TOWER-8-HEADER_worker-report.md`: the files changed, how the viewer
state is plumbed, the logout route as found in the code (method + path), and the measured
results of every verification above. Do not commit, push, or merge.
