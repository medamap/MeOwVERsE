# TOWER-2-PHP instruction (MCT-0020)

Deepen the PHP tower's Push and acceptance checks in `src/TowerPhp/` to the full specification: 基本仕様 (docs/tower/TOWER_spec.md) chapter 3 and ドメイン設計 (docs/tower/TOWER_domain_design.md) chapter 4. The TOWER-1 implementation already passes the v1 conformance fixtures; this ticket closes the gap between "passes the fixtures" and "implements the spec", and extends the fixtures so the new depth is pinned.

## Work items

1. **Gap audit first.** Read the current Push path (`Application/Push/`, the ledger repository, the controller) against the spec, item by item. The specified inspection order is: authentication → idempotency (same entry id collapses) → sha256 verification → scope check (`out_of_scope`) → authority check (`not_authoritative`) → state check (expected-version optimistic concurrency). Verify each step exists, fires in exactly this order when several violations coincide, and produces the spec's rejection reasons. List every gap in the worker report before fixing.
2. **Implement the gaps.** The headline item is **expected-version optimistic concurrency** for state-transition entries (the push envelope's `expected_version`): a state-transition entry whose expected_version does not match the ticket's current version must be rejected with the spec's reason; a matching one proceeds. Also complete any other missing rejection paths the gap audit finds (hash mismatch, malformed entries, batch semantics for mixed accepted/rejected entries — per-entry results, never whole-batch failure unless the spec says so).
3. **Extend the conformance fixtures** (`tests/conformance/v1/`) with new Push cases pinning the new depth, at minimum:
   - expected_version match (accepted) and mismatch (rejected with the spec's reason)
   - sha256 mismatch rejection
   - idempotent resend of an already-accepted entry, and resend of a previously rejected entry
   - inspection-order precedence: an entry violating two checks is rejected with the earlier check's reason (cover at least hash-vs-scope and scope-vs-authority pairs)
   - a mixed batch containing a state-transition entry
   Follow the version rules in `docs/tower/conformance.md` for the bump (state the rule you applied and why), recompute the manifest digests (the helper `tools/bump_conformance_fixture_version.py` from MCT-0018 may be reused/adapted), and record the new decisions in conformance.md if any form is newly decided. Do not change the meaning of existing cases. Do not modify the two spec documents.
4. **Do not touch** the C# tower (`src/Tower/`) in this ticket — TOWER-2-CS will mirror afterwards and must pass the extended fixtures too.

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- For dotnet, set `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`.
- Framework-free hand-written PHP only; PHP 8.3 compatible (no 8.4+ syntax/functions); `php -l` everything you change. DDD + Onion layering preserved.
- Conformance runs always use a **fresh database** (fixtures push fixed entry ids).
- Do not commit, push, or merge.

## Completion conditions (all required)

1. Run the PHP tower (seeded, fresh DB) and the full conformance harness from the repo root; iterate until ALL cases pass (the original 59 plus your new ones). Record the final counts and the new fixture version.
2. Run `--self-test` and `--verify-harness`; both must be fully green.
3. Write the worker report to `docs/instructions/TOWER-2-PHP_worker-report.md` containing: the gap list from step 1 (before fixing), what you implemented for each gap, the new fixture cases you added (ids and what each pins), the version-bump rule you applied, the final harness/self-test/verify-harness results with the exact commands, and anything left unresolved or escalated. If you stop early for any reason, write progress and what remains into the same file before stopping.
