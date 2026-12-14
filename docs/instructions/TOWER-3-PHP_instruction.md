# TOWER-3-PHP instruction (MCT-0022)

Deepen the PHP tower's Queue/Dequeue and lease handling in `src/TowerPhp/` to the full specification: 基本仕様 (docs/tower/TOWER_spec.md) chapter 3 and ドメイン設計 (docs/tower/TOWER_domain_design.md) chapter 4.3. The current implementation already passes the v1.2.0 conformance fixtures; as with TOWER-2, this ticket closes the gap between "passes the fixtures" and "implements the spec", and extends the fixtures so the new depth is pinned.

## Spec scope (from the ticket registration)

- **Queue**: queue-item entries are pushed with a destination of a role or an actor pool.
- **Dequeue**: the tower atomically selects the oldest unclaimed item and returns it with a lease (15 minutes). Fencing by claim_epoch. Lease expiry is judged by the tower's clock. A dedicated **lease-extend** operation is included.
- **Domain scoping**: a queue-item's domain membership filters the dequeue candidates (out-of-scope items are never candidates).

## Work items

1. **Gap audit first.** Read the current Queue/Dequeue path (services, ledger repository, controller, routes) against the spec, item by item. Pay particular attention to: whether a lease-extend operation exists at all and in what form; whether dequeue's select-and-lease is genuinely atomic (single transaction, no read-then-write window); whether claim_epoch fencing rejects stale holders on every operation that takes an epoch (not just one); whether expiry uses the tower clock consistently; whether role/actor-pool addressing and domain scoping filter candidates as specified. List every gap in the worker report before fixing.
2. **Implement the gaps.** Atomicity must be guaranteed by DB transactions — no application-level shortcuts. If lease-extend needs a route/payload form the spec leaves open, decide it the way the conformance process prescribes: record it as a decided item in `docs/tower/conformance.md` (§7 style, with an ID) and pin it with a fixture case. Do not modify the two spec documents.
3. **Extend the conformance fixtures** (`tests/conformance/v1/`) with new Queue/Dequeue cases pinning the new depth, at minimum:
   - lease-extend success (expiry moves, epoch unchanged or as decided) and lease-extend by a stale epoch holder (rejected)
   - dequeue after lease expiry: the item becomes claimable again and the epoch advances
   - fencing: an operation carrying an old epoch after re-claim is rejected
   - domain scoping: an item whose domain is outside the caller's scope is not dequeued even when it is the oldest
   - role/actor-pool addressing: an item addressed to a different pool is not dequeued
   Follow the version rules in `docs/tower/conformance.md` for the bump (state the rule and why), recompute manifest digests (the tools from MCT-0018/0020 may be reused/adapted), and keep existing cases' meanings unchanged. Align the harness StubTower to any new semantics so `--verify-harness` stays green.
4. **Do not touch** the C# tower (`src/Tower/`) or the kk client (`src/KittenKitten/Tower/`) — TOWER-3-CS mirrors afterwards.

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- For dotnet, set `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`.
- Framework-free hand-written PHP only; PHP 8.3 compatible; `php -l` everything you change. DDD + Onion layering preserved.
- Conformance runs always use a **fresh database**.
- Do not commit, push, or merge.

## Completion conditions (all required)

1. Run the PHP tower (seeded, fresh DB) and the full conformance harness from the repo root; iterate until ALL cases pass (the current 69 plus your new ones). Record final counts and the new fixture version.
2. Run `--self-test` and `--verify-harness`; both fully green.
3. Write the worker report to `docs/instructions/TOWER-3-PHP_worker-report.md` containing: the gap list from step 1 (before fixing), what you implemented per gap, any new decided items (IDs and forms), the new fixture cases (ids and what each pins), the version-bump rule applied, the final results with exact commands, and anything left unresolved or escalated. If you stop early for any reason, write progress and what remains into the same file before stopping.
