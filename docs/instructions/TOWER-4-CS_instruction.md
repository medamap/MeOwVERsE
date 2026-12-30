# TOWER-4-CS instruction (MCT-0025)

Mirror the TOWER-4-PHP front (accepted in MCT-0024) in the C# tower under `src/Tower/`. The PHP implementation and its worker report (`docs/instructions/TOWER-4-PHP_worker-report.md`) are your primary references. The conformance fixtures are already extended (v1.4.0, 102 cases) — do not modify them, `docs/tower/conformance.md`, the PHP code, or the kk client (`src/KittenKitten/`).

## What the PHP round built (mirror all of it, same forms)

1. **Routing**: `/{name}.mewmew` top, `/{name}.mewmew/api` stays the API; below the repository the domain tree resolves greedily (child-domain slug first), a milestone slug resolves only as the FINAL segment, anything else is 404 (including segments below a milestone).
2. **Projection**: public and full views come from ONE projection code path; the only difference is the visibility cut. Projection items carry id/kind/title/ticket_id/domain/milestone/labels/state — **never raw payloads**. Visibility evaluation: most-specific-first (ticket > label > milestone > domain > repository default), private wins conflicts, default private, nearest-ancestor domain inheritance.
3. **Visibility permission (security)**: `visibility-rule` entries are accepted only from boss / top-auditor actors; others are rejected per-entry with reason **`permission_denied`**. Check placement matters: AFTER shape validation, BEFORE the idempotency check (the PHP report §9.3 explains why the order must match across towers).
4. **Front authentication**: a replaceable provider boundary (interface with authenticate + sign-in), first implementation = local accounts. Passwords and session tokens are stored ONLY as hashes (constant-time comparison). Front session tokens and actor tokens are SEPARATE namespaces even though both travel in the Authorization header — an actor token must never unlock the human full view, and vice versa. An unresolvable credential yields the public view, not an error. Sign-in endpoint and forms follow the decided items in conformance.md §7.5 (`tower-front-projection-endpoint-v1`, `tower-front-sign-in-endpoint-v1`, `tower-front-credential-v1`, `tower-visibility-permission-v1`).
5. **Mount display**: delegated nodes show the destination repository reference only (no traversal).
6. **Renderer**: a thin replaceable rendering boundary with a plain provisional implementation (visual design undecided — do not build elaborate styling). Response format selectable by query (`format=json`), as decided.

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- For dotnet, set `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`.
- **Never inspect or create files outside the repository** (no throwaway projects in /tmp, no inspecting library binaries). Verification code belongs in `tools/` or the test projects inside the repo. If a library fact is needed, write it as an open question in the report instead.
- Conformance runs always use a **fresh database**. Note the harness now also takes `--scope-token boss=token-boss --scope-token auditor=token-auditor`.
- Do not commit, push, or merge.

## Completion conditions (all required)

1. Start the C# tower (seeded, fresh DB) and run the full conformance harness from the repo root; iterate until **102/102**. Record the final counts.
2. Run `--self-test` (290/290 expected) and the full existing suites (Domain, Contract, E2E); all green, totals recorded.
3. Write the worker report to `docs/instructions/TOWER-4-CS_worker-report.md` containing: what you changed per item above (files and approach), the harness result, the suite totals, the security spot-checks you ran (unauthenticated vs boss session on the front repository), any divergence from the PHP semantics (or an explicit statement that there are none), and anything left unresolved. If you stop early for any reason, write progress and what remains into the same file before stopping.
