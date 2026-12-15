# TOWER-5 worker instruction (MCT-0026, tooling part)

Build the production-deployment tooling for the PHP tower in the MeOwVERsE repo. The deployment itself (server access, secrets, the live run) is done by the auditor afterwards — your part is the tooling, templates, and the procedure document, all testable locally. The PHP implementation is in `src/TowerPhp/`; read `src/TowerPhp/public/index.php`, `src/TowerPhp/public/config.php`, and the seed code (`src/TowerPhp/Bootstrap/Seed/`) first to understand the existing shapes. Do not modify the tower implementation (`src/TowerPhp/`), the C# tower, the fixtures, or the kk client.

## Deliverable 1: production provisioning tool — `tools/provision_production.php`

A CLI PHP script (framework-free, PHP 8.3 compatible) that initializes a **production** tower database WITHOUT the conformance seed (the seed provisions fixed test tokens; production must never contain them).

Behavior:
- Usage: `php tools/provision_production.php <database-path> <secrets-output-path>`.
- Creates/opens the tower database at the given path (schema created by the tower's own code), then provisions:
  - the repository `cscp` (cscp.mewmew) with its root domain,
  - actors: `boss` (role boss), `mint` (role top-auditor), `cscp-node` (a node actor for the CSCP-side kk),
  - one strong random actor token per actor (256-bit, from `random_bytes`), stored by the tower the usual way (only its SHA-256 hash in the DB),
  - one front (human) account named `boss` with a strong random password (stored hashed by the tower's local account store),
  - NO other repositories, NO conformance nodes/tokens (no token-full, no scope tokens, no front.mewmew/pull/queue/dequeue test data).
- Writes the plaintext credentials (actor tokens + the front password) to the secrets-output-path as JSON, file permissions 0600, and prints only a summary (names, never values) to stdout.
- Refuses to run against a database that already contains any repository or actor (production provisioning is one-shot; fail loudly instead of merging into existing state).
- Reuse the tower's own domain/application services and registries for provisioning (the same code paths the seed uses, minus the test data). If a needed operation is only reachable through the seed classes, say so in the report instead of copying seed data.

Test it locally against a throwaway DB inside the repo (e.g. `tools/out/` or a test directory) and demonstrate: the tower boots against the provisioned DB with seeding OFF, `GET /cscp.mewmew?format=json` answers, an actor token from the secrets file authenticates (e.g. a pull against cscp), and the conformance test tokens (token-full etc.) do NOT authenticate.

## Deliverable 2: Sakura docroot templates — `tools/deploy/sakura/`

- `index.php`: a one-purpose shim that requires the real front controller at the deployed app path `/home/cyancobra6/apps/meowverse/src/TowerPhp/public/index.php`.
- `.htaccess`: Apache rules for the domain docroot (~/www/cscp.meowverse.poppo.farm): rewrite every request that is not an existing file to `index.php`; deny access to any `*.sqlite*` files as defense in depth.
- The app tree deploys to `/home/cyancobra6/apps/meowverse/` preserving the repo-relative layout (`src/TowerPhp/...` plus `data/` beside `src/`), so `public/config.php`'s default database path resolves to `/home/cyancobra6/apps/meowverse/data/tower.sqlite` — outside the web root. Verify this path arithmetic in your local test by simulating the layout in a temp directory INSIDE the repo.

## Deliverable 3: backup tooling — `tools/tower_backup.sh`

A POSIX shell script with three subcommands, operating on a tower SQLite database:
- `full <db> <outdir>`: a consistent full copy (use sqlite3 `.backup` when available, else a checkpoint+copy) plus a `.sha256` sidecar.
- `diff <db> <since-watermark> <outfile>`: exports the ledger entries with watermark greater than the given one (JSON lines, using the tower DB's own tables) as the differential patch.
- `restore <full-backup> [diff-file] <target-db>`: restores the full backup and, when a diff file is given, replays the entries in watermark order.
Document the watermark semantics you rely on (append-only ledger) in the script header. Test all three subcommands locally: back up a provisioned DB, push entries to raise the watermark, take a diff, restore full+diff into a new file, and show the restored DB's watermark and entry count match the source.

## Deliverable 4: procedure document — `docs/tower/deploy-sakura.md`

Write the deployment procedure (Japanese or English, matching the style of docs/tower/conformance.md): prerequisites (DNS/SSL/docroot already prepared 2026-12-14; deploy route = SSH key from PoppoMac, `ssh -i ~/.ssh/sakura-cyancobra6 cyancobra6@cyancobra6.sakura.ne.jp`), the layout (docroot shim + app tree + DB outside web root), the step-by-step deploy (rsync of src/TowerPhp, docroot files, provisioning, permissions), the verification steps (HTTPS front + API + a kk round-trip), the backup/restore procedure using Deliverable 3, and the rollback step (restore the previous docroot index.html / remove the shim). Leave a clearly-marked section "Measured results (auditor)" empty for the auditor to fill after the live run.

## Rules

- Every bash command must start with `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
- For dotnet, set `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`.
- **Never inspect or create files outside the repository** (no throwaway projects in /tmp). Local test artifacts go under the repo (and are cleaned up or gitignored — state which).
- Framework-free PHP 8.3 only; `php -l` everything you write.
- Do not commit, push, or merge.

## Completion conditions (all required)

1. All four deliverables exist and the local tests above pass (provisioning + boot + auth discrimination; layout simulation; backup full/diff/restore round-trip). Record the exact commands and outputs.
2. The conformance suite still passes 102/102 against the unmodified PHP tower (fresh DB), and `--self-test` stays 290/290 (you should not need to touch fixtures at all).
3. Write the worker report to `docs/instructions/TOWER-5_worker-report.md` containing: what you built per deliverable (files and design decisions), the local test results with commands, how provisioning reuses tower code paths, anything you had to leave open for the auditor's live run, and any divergence or concern. If you stop early for any reason, write progress and what remains into the same file before stopping.
