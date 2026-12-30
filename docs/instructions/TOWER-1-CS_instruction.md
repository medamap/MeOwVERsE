# TOWER-1-CS instruction (MCT-0019)

Implement the C# tower in `src/Tower/` (ASP.NET Core, DDD + Onion Architecture), functionally identical to the PHP tower in `src/TowerPhp/` that was accepted in MCT-0018. The PHP implementation is your primary reference for structure and behavior; the specification documents in `docs/tower/` (TOWER_spec.md, TOWER_domain_design.md, conformance.md) are the ultimate authority.

## Acceptance bar

Run the TOWER-0 conformance harness against your running C# tower and pass **59/59**, exactly as the PHP tower does. Also keep `--self-test` at 153/153 and the existing C# suites (MeOwVERsE.Tests.Domain, MeOwVERsE.Tests.Contract) fully green.

## Settled interpretations from the PHP round (follow these exactly — do not re-decide)

`docs/tower/conformance.md` §7 is now DECIDED (fixtures 1.1.1). The seven decided items — canonical JSON form, error envelope, version header name, queue endpoint, visibility probe, lease-expiry hook, claim payload — are recorded there with IDs (`tower-canonical-json-v1`, `tower-error-envelope-v1`, `tower-version-header-v1`, `tower-queue-endpoint-v1`, `tower-visibility-probe-v1`, `tower-lease-expiry-hook-v1`, `tower-claim-payload-v1`). Implement to those forms.

Behavioral interpretations the PHP round settled against the fixtures (mirror them; the PHP code is the reference):

1. **Authority**: a repository that holds the whole domain tree inherits the authority declared by the tree's root; domains delegated to another repository (in the fixtures: sound, external) are `not_authoritative` there. See `PushService::holdsAuthority()` in the PHP code.
2. **Frozen domains**: entries of kind `domain` and `ticket` are exempt from the frozen-domain rejection (a frozen domain's existing tickets must still register in setup).
3. **Name conflicts**: a `domain` entry conflicts if its slug collides with a child-domain slug OR a milestone slug under the same parent node; a `milestone` entry conflicts only with child-domain slugs of its own node (milestone-vs-milestone same slug is allowed, and the same slug under different parents is allowed).
4. **Node scope**: a node's scope is exactly the set of named domains (no subtree expansion). Subtree expansion belongs to the repository descriptor's `scope_domain_ids`, not to node scope. Ancestor `domain` entries are still delivered as the tree skeleton.
5. **Leases**: expiry is judged with the tower clock advanced by the lease duration (the PHP hook approach); `claim_epoch` is recorded per ticket at dequeue time and increases monotonically; stale epochs are rejected.
6. **Placeholder root**: repository creation creates a placeholder root node; a self-declaring `domain` entry (null parent) replaces it, so the tree always has exactly one root.
7. **Provisioning** mirrors the harness's StubTower (same token names, scopes, actors), as the PHP seed does (`src/TowerPhp/Bootstrap/Seed/`). Seeding must be opt-in (environment switch), never on by default.
8. **Conformance runs need a fresh database every run** — the fixtures push fixed entry ids, so a second run against the same DB fails 5 cases as `duplicate`. Always start from a new DB file.

## Structure and plumbing

- Mirror the PHP layering with C# projects under `src/Tower/` following this repo's existing C# conventions (Domain / Application / Infrastructure / Presentation-host). The host must be runnable with `dotnet run` and configurable like the PHP one: database path and seed switch via environment (`TOWER_DATABASE_PATH`, `TOWER_SEED`) so the auditor can repeat your runs verbatim.
- Tower DB is SQLite. Do not modify: the two spec documents, `docs/tower/conformance.md`, the fixtures under `tests/conformance/`, or the PHP code under `src/TowerPhp/` (read-only reference).
- If you find a place where the PHP behavior and the spec documents genuinely diverge, do NOT decide alone: implement the spec, and list the divergence prominently in your report as an escalation for the auditor.

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- For dotnet, set `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`.
- Do not commit, push, or merge.

## Completion conditions (all required)

1. Start your C# tower, run the harness from the repo root against a fresh DB:
   `dotnet run --project tests/conformance/ConformanceHarness -c Release -- --base-url http://127.0.0.1:8899 --token token-full --scope-token emulator=token-emulator --scope-token sound=token-sound --scope-token external=token-external --scope-token frozen=token-frozen`
   (use the port your host listens on; document it). Iterate until 59/59 or genuinely blocked; record final counts and failing case names.
2. Run the Domain and Contract suites and record their totals.
3. Write the worker report to `docs/instructions/TOWER-1-CS_worker-report.md` containing: project layout you created, how to run the host (exact commands incl. env vars), the harness result, the suite totals, a **response-diff list between the C# tower and the PHP tower** (any observable difference in status codes, error codes, headers, or payload shapes — or an explicit statement that there are none), any spec/PHP divergences you escalated, and anything left unresolved. If you stop early for any reason, write progress and what remains into the same file before stopping.
