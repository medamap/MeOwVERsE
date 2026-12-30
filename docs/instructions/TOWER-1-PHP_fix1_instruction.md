# TOWER-1-PHP fix round 1 — delta instruction (MCT-0018)

The first implementation pass produced 41 files under `src/TowerPhp/` but stopped before the entry point was written, and the auditor's measured run found two defects. Fix exactly the items below. Do not rewrite the existing classes wholesale; make the smallest correct changes.

## Measured ground truth (auditor-verified — do not re-investigate, just fix)

1. **Bug A — `Infrastructure/Persistence/SqliteLedgerRepository.php`, `descriptor()` (around lines 41-47).**
   The code chains `->bindValue(...)` and calls `fetch()` on its return value. `PDOStatement::bindValue()` returns `bool`, not the statement, so every call throws `Error: Call to a member function fetch() on true` and the repository creation/descriptor path always returns HTTP 500. Fix by preparing the statement, binding, executing, then fetching, in separate steps. Check the whole file (and the other Sqlite* persistence classes) for the same chained-`bindValue` pattern and fix every occurrence the same way.

2. **Bug B — `Infrastructure/Persistence/SqliteRepositoryRegistry.php`, `find()` (lines 27-37) and `open()` (line 39 onward) call each other forever.**
   `find()` returns `$this->open($name)->descriptor()` when a row exists; `open()` begins by checking `$this->find($name) === null`. For any existing repository this recurses until PHP's 30-second execution limit kills the request (auditor's server log: 2,328,101 frames of each). Restructure so neither method calls the other in a cycle: e.g. one private method that fetches the raw row (or null), `find()` builds the descriptor from that row (opening the ledger only if truly needed), and `open()` uses the same private row lookup for its existence check. The public behavior of both methods must stay as the Application layer expects.

3. **Missing entry point — the tower cannot boot as delivered.**
   There is no front controller, no autoloader, and no `IClock` implementation in the repo. Add, inside the repo, following the existing layering:
   - A composition root / bootstrap that wires: the PSR-4-style autoloader for `MeOwVERsE\TowerPhp\` → `src/TowerPhp/`, a `SystemClock` implementing `Domain/Time/IClock`, `TowerDatabase`, the Sqlite registries, the Application services, `TowerController`, and `HttpKernel`.
   - A front controller usable both by the PHP built-in server (as its router script) and under Apache/mod_php on shared hosting (the production target runs PHP 8.3.37, SAPI apache2handler, PDO sqlite available). Put the web entry under `src/TowerPhp/public/index.php` and make the built-in-server router delegate to it.
   - The SQLite database file path must be configurable (environment variable or a config file next to the entry point), defaulting to a path under the repository's data directory; document the choice in the worker report.

4. **Finalize the provisional decisions (conformance.md §7) for this ticket's scope.**
   The implementation already follows the §7 provisional decisions. Now formalize them: update `docs/tower/conformance.md` §7 so the items this ticket implements are recorded as decided (not provisional), and update the conformance fixtures under `tests/conformance/v1/` following the version rules written in `docs/tower/conformance.md` itself (bump the fixture version as the rules require and recompute the manifest digests). If you find a place where the implementation does NOT match a §7 provisional decision, fix the implementation to match the decision and note it in the report. Do not modify `docs/tower/TOWER_spec.md` or `docs/tower/TOWER_domain_design.md`.

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- Framework-free hand-written PHP only (this is a decided project rule). No composer, no vendor directory.
- PHP 8.3 compatible: no asymmetric visibility, no property hooks, no PHP 8.4+ functions (array_find, mb_trim, etc.). Run `php -l` on every file you create or change.
- Do not commit, push, or merge.

## Completion conditions (all required)

1. Start the tower with the PHP built-in server using your in-repo entry point, then run the conformance harness against it from the repo root:
   `dotnet run --project tests/conformance/ConformanceHarness -c Release -- --base-url http://127.0.0.1:8899 --token token-full --scope-token emulator=token-emulator --scope-token sound=token-sound --scope-token external=token-external --scope-token frozen=token-frozen`
   (For provisioning, mirror what the harness's StubTower does — same token names, scopes, and actors — in your bootstrap/seed step, and document how you seeded in the report.)
   Iterate until the harness passes, or until you are genuinely blocked; record the final pass/fail counts and the names of any failing cases.
2. Write the worker report to `docs/instructions/TOWER-1-PHP_worker-report.md` containing: what you fixed for Bug A and Bug B (files and approach), the entry-point files you added, the §7 decisions you finalized and the fixture version you set, the harness command you ran and its final result, and anything left unresolved. If you stop early for any reason, write the progress and what remains into the same file before stopping.
