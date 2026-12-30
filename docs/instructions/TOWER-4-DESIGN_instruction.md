# TOWER-4-DESIGN worker instruction (MCT-0027)

The boss decided the front's visual design: **design it new** (not an extension of the progress viewer). Replace the provisional HTML rendering of the PHP tower's front with a designed renderer. The boss's standing requirement for the CSCP tenant front: it must convey **the story of the progress, feature by feature** — not counts and percentages alone.

The boss also asked for a usable login page (`https://cscp.meowverse.poppo.farm/login` or equivalent): today sign-in exists only as a JSON API, so a human cannot log in from a browser. This ticket therefore has two deliverables: (A) the designed renderer, (B) the login page with browser (cookie) sessions.

Scope: `src/TowerPhp/` presentation layer (plus the front authentication transport for the cookie). The projection (data), the ledger, and the JSON API output do not change. The C# tower is NOT in this ticket (its mirror is a later ticket). Read `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php`, the `FrontRenderer` boundary, the front controller, the front authentication service, and the projection classes (`src/TowerPhp/Domain/Front/`) first.

## Deliverable B: login page and cookie sessions

1. **Login page**: `GET /{repository}.mewmew/login` renders a designed HTML form (same design language as Deliverable A) with user name and password fields, posting to the same path. On successful sign-in (reuse the existing front authentication service — do not duplicate the credential check): respond with a redirect to `/{repository}.mewmew` and set the session token in an HttpOnly, SameSite=Lax cookie named `mewmew_front_session` (Path=/, Secure when the request is HTTPS). On failure: re-render the form with a generic error (「ユーザー名またはパスワードが違います」), status 401, and no cookie.
2. **Cookie transport**: the front's credential resolution additionally accepts the `mewmew_front_session` cookie when no Authorization header is present (the header keeps precedence). API clients are unaffected.
3. **Logout**: `GET /{repository}.mewmew/logout` clears the cookie (expired Set-Cookie) and redirects to the repository top. If the session store supports revoking the token, revoke it too; if it does not, say so in the report instead of building a store change.
4. **Root login**: a request to exactly `/login` (no repository segment) redirects to the login page of the repository when exactly one repository exists; when several exist, render a minimal picker page listing the repositories with links to their login pages. Handle this before repository resolution in the front routing, without breaking any existing route (a repository literally named `login` is not a concern: repository segments carry the `.mewmew` suffix in path form — verify how the router parses segments and state your finding in the report).
5. **Verification**: the conformance suite stays untouched and green (102/102, fresh DB). Add a smoke script `tools/test_front_login.sh` that boots the PHP tower with the conformance seed on a local port and checks with curl: the login page renders (200, contains a form), a wrong password yields 401 and no cookie, the correct seeded boss credentials yield a redirect + Set-Cookie, a subsequent GET with only the cookie returns the full view (X-Tower-Front-View: full), the root /login redirects, and logout clears the cookie. Record the outputs in the report.

## What to build

Rewrite the implementation of the HTML renderer (keep the class name and interface; the swap point stays the renderer) so every front view (repository / domain / milestone) renders in the design below. All CSS is inline in a `<style>` element in the page head. No external resources (no webfonts, no images, no scripts). Everything user-derived is escaped with the existing escaping approach.

### Page structure (repository view; the other views scope the same parts)

1. **Header band**: the repository display name as the title (e.g. `cscp.mewmew`), a badge for the view (`公開ビュー` when the projection is the public cut, `認証ビュー` when complete), and a subtitle line with the shape of the repository (domain count, milestone count).
2. **Story strip**: one short narrative paragraph generated from the projection data: totals per ticket status and the overall progress (accepted out of all non-cancelled tickets), e.g. 「全 26 件のうち 19 件が完了し、3 件が進行中です。」 When there is nothing yet, say so plainly.
3. **Milestone chapters**: one card per milestone, in projection order. Each card has:
   - the milestone title as a heading, with its slug as a small sub-label,
   - a progress bar (accepted ÷ non-cancelled tickets of that milestone) with the percentage,
   - a narrative sentence generated from the milestone's data: when some tickets are in progress, name the first in-progress ticket (「いまは『<title>』が進行中です。」); when all are accepted, 「全 <N> 件が完了し、この章は閉じています。」; when none are accepted yet, 「これから始まります。」; when the milestone has no tickets, 「まだチケットはありません。」,
   - the tickets grouped under three sub-headings in this order: 完了 (accepted), 進行中 (in_progress, in_review, processed), これから (new, ready, on_hold); failed/rejected/cancelled tickets go in a fourth group 終わったもの when present. Each ticket row shows: the ticket id, its title, a status chip with the Japanese status label, and its labels as small tags.
4. **Domains**: when the projection carries domain nodes (including mount references), render them as a simple list of cards above the milestones: name/path, and for a mount reference the target it points to. Skip the section entirely when there are no domains beyond the root.
5. **Footer**: one line: `MeOwVERsE Tower` and the repository name.

Status labels (Japanese): new=未着手， ready=着手可， in_progress=進行中， processed=確認待ち， in_review=監査中， accepted=完了， failed=失敗， rejected=差し戻し， interrupted=中断， on_hold=保留， cancelled=中止.

### Style

- Light warm paper background (#faf7f2), ink text (#23202b), one accent (amber #b7791f) used for the progress bars and the header rule; status chips: accepted #2f9e44, in progress #e8590c / amber family, upcoming #748ffc family gray-blue, failed/rejected #e03131, cancelled gray.
- Headings in a serif stack (`"Hiragino Mincho ProN", "Yu Mincho", serif`), body in the system sans stack. Cards with 12px radius, a 1px border (#e7e0d2) and a soft shadow. Content column max 880px, centered, generous line height (1.7).
- Responsive: below 640px the layout is a single column with smaller paddings; ticket rows wrap cleanly.
- Dark mode via `@media (prefers-color-scheme: dark)`: background #17181c, cards #1f2126, ink #e8e6e1, borders #33363d; chips keep readable contrast.

### Hard constraints

- The conformance suite's HTML assertions must keep passing: every projected ticket id and milestone title that the old renderer emitted must still appear in the HTML output. Run the full suite (fresh DB) and keep it at 102/102; `--self-test` stays 290/290; the three existing suites stay green.
- The JSON rendering (`?format=json`) is byte-identical to before (do not touch that path).
- No changes to fixtures, docs/tower specs, the C# tower, or the kk client. `php -l` everything you touch. PHP 8.3 compatible, framework-free.
- Every bash command starts with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `. Never inspect or create files outside the repository. Do not commit, push, or merge.

## Completion conditions

1. The designed renderer is in place and the conformance suite passes 102/102 against a fresh DB, self-test 290/290, existing suites green (record counts).
2. The login deliverable works end to end under `tools/test_front_login.sh` (all checks in Deliverable B §5 pass).
3. A static sample render exists for eyeballing: add a small script `tools/render_front_sample.php` that renders the repository view from the conformance seed data to a file `tools/out/front-sample.html` (gitignored via tools/out), and run it.
4. Write the worker report to `docs/instructions/TOWER-4-DESIGN_worker-report.md`: what you changed (files), the design decisions you took inside the brief, how the login transport works (cookie name, precedence, logout semantics, the root /login behavior and your router finding), the test results with commands, and anything left open. If you stop early, write progress and what remains into the same file before stopping.
