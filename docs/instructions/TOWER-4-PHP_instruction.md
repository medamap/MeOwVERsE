# TOWER-4-PHP instruction (MCT-0024)

Build the tower front in the PHP tower (`src/TowerPhp/`): URL routing, the public projection, visibility rules, and the authenticated full view. Sources: 基本仕様 (docs/tower/TOWER_spec.md) chapter 9, ドメイン設計 (docs/tower/TOWER_domain_design.md) chapters 3 and 5, and the registration scope below.

## Scope

1. **URL routing**: `/{name}.mewmew` is the repository top, `/{name}.mewmew/api` is the API (existing), the domain tree resolves greedily below the repository, and a milestone name may appear only as the final segment. A name that is both a child-domain slug and a milestone slug under the same node is a registration-time conflict (already prevented by the registry rules — route accordingly).
2. **Public projection (unauthenticated)**: a read-only view cut by the visibility rules — default private; rule evaluation most-specific-first (individual ticket > label > milestone > domain > repository default); on conflict for the same target, private wins; only boss/top-auditor actors may set visibility (the API must refuse others). **Nothing private may appear in the unauthenticated view — this is the ticket's hard security condition.**
3. **Authenticated view**: front user authentication through a replaceable provider boundary (local accounts first; the boundary is designed so OIDC/SAML/LDAP delegation can replace it later WITHOUT the tower holding enterprise passwords). Authenticated users see the full view. Human front users and machine actor tokens remain separate planes.
4. **Mount display**: for subcloned (delegated) nodes, show the reference to the transfer destination only (following the mount into an integrated view is TOWER-M2, out of scope).
5. **Rendering layer — provisional**: server-rendered plain HTML is enough for this ticket. The visual design is NOT decided yet (the boss's choice between a fresh design and extending the existing progress viewer is pending), so keep the rendering in a thin, replaceable presentation layer and record the CSCP tenant requirement as a design note in the worker report: the CSCP front must show the STORY of progress per function, not counts and percentages. Do not build elaborate styling.

## Conformance

- Keep the projection rules in a form the conformance fixtures can pin: extend the fixtures with routing/visibility/projection cases (unauthenticated views must provably exclude private content at every specificity level, conflict resolves to private, milestone-as-final-segment routing, greedy domain resolution). Follow the version rules in docs/tower/conformance.md and record any new decided items there (§7 style). Existing cases keep their meanings.
- The C# tower (`src/Tower/`) and kk (`src/KittenKitten/`) stay untouched — TOWER-4-CS mirrors afterwards.

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- For dotnet, set `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`.
- Framework-free hand-written PHP only; PHP 8.3 compatible; `php -l` everything you change. DDD + Onion layering preserved.
- **Never inspect or create files outside the repository** (no throwaway projects in /tmp, no inspecting library binaries). If a fact about a library is needed, state it as an open question in the report instead.
- Conformance runs always use a **fresh database**.
- Do not commit, push, or merge.

## Completion conditions (all required)

1. Run the PHP tower (seeded, fresh DB) and the full conformance harness from the repo root; iterate until ALL cases pass (the current 80 plus your new ones). Record final counts and the new fixture version.
2. Run `--self-test` and `--verify-harness`; both fully green.
3. Demonstrate the security condition in the report with concrete requests: at least one unauthenticated request per specificity level showing private content is absent, and one authenticated request showing the full view.
4. Write the worker report to `docs/instructions/TOWER-4-PHP_worker-report.md` containing: the gap audit of what existed before (routing/projection/auth state), what you implemented per scope item, the auth provider boundary design (interfaces and where IdP delegation would plug in), the new fixture cases and decided items, the security demonstrations, the final results with exact commands, and anything left unresolved or escalated. If you stop early for any reason, write progress and what remains into the same file before stopping.
