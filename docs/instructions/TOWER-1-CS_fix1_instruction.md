# TOWER-1-CS continuation — finish the last two deliverables (MCT-0019)

The previous worker session implemented the C# tower in `src/Tower/` and ended mid-way through its final step. The implementation itself is DONE — do not rewrite it. Auditor-verified state from the previous session's logs and artifacts:

- Conformance harness against the C# tower: **59/59 passed** (artifact: `artifacts/conformance-cs.json`, checked=59, passed=59, failed=0), reproduced on a fresh DB. A second run against the same DB fails 5 cases as `duplicate` — expected, same as the PHP tower.
- Suites: Domain 721/721, Contract 502/502 (the Contract project auto-globs `src/**/*.csproj`, so the Tower assemblies are covered by the ArchitectureTests and pass ARCH-01..05).
- Leftover processes from the previous session (a Tower Host and a PHP built-in server) may still be running. Kill them or work around them; at the very end, leave NO servers running.

## Remaining work (only these)

1. **PHP ↔ C# response diff.** Start the PHP tower (`src/TowerPhp/`, seeded, fresh DB) and the C# tower (seeded, fresh DB) side by side on different ports, and compare their observable responses across the API surface: for each endpoint, exercise success and error cases (unauthorized, unknown token, invalid input, out-of-scope, not-authoritative, name conflict, frozen, duplicate resend, pull with since values, queue/dequeue incl. lease and stale epoch). Compare status codes, error `code` values, the version header, and payload shapes. Record every difference you find — or state explicitly that there are none beyond the differences you list.
   - PHP tower: `TOWER_DATABASE_PATH=<fresh tmp path> TOWER_SEED=1 php -S 127.0.0.1:8901 src/TowerPhp/public/router.php`
   - C# tower: run the host from `src/Tower/` with `TOWER_DATABASE_PATH` / `TOWER_SEED=1` on port 8902 (follow the previous session's own run method, documented in the code/host config).
   - Seeding on both sides mirrors StubTower (same tokens/scopes/actors), as already implemented.
2. **Worker report.** Write `docs/instructions/TOWER-1-CS_worker-report.md` containing: the project layout created under `src/Tower/`, the exact commands to run the host (env vars, port), the harness result (59/59, fresh-DB condition), the suite totals (Domain 721/721, Contract 502/502, incl. the ArchitectureTests note), the **response-diff list from step 1**, any spec/PHP divergences you noticed, and anything left unresolved. If you stop early for any reason, write progress and what remains into the same file before stopping.

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- For dotnet, set `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`.
- Do not modify the implementation under `src/Tower/` or `src/TowerPhp/` unless the diff in step 1 exposes a genuine C#-side defect; if it does, fix the C# side to match the spec/PHP behavior and note the fix in the report.
- Do not commit, push, or merge. Shut down all servers you started when finished.
