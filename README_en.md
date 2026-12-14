# MeOwVERsE / Mewverse

[Japanese version (the canonical text)](README.md)

A local ticket system that records AI-agent development work as instruction → execution → evidence-backed report → audit → human acceptance. Built with C# / .NET 10 and SQLite.

- **KittenKitten**: manages tickets, execution sessions, verification, and signed verdicts.
- **MewMew / ZipDeKure**: holds instructions, reports, and events, plus deliverable archives with manifests and hashes.
- **Nyajesty**: a localhost-only operations Web UI (board, consultation, handoff, Doctor).
- External session bodies and execution attempts are recorded separately; pre-launch intents and a project lock prevent duplicate launches. Uncertain executions are handled by explicit recovery.
- Preserved ZIPs and captured reference documents can be restored from the DB byte-for-byte. Local trust-anchor issuance/diagnostics and explicit ContextFiles generation GC are provided (introduced in schema 0019; the current schema is 27).
- At spawn/resume acceptance, a per-ticket staging area `MewMew/Staging/<ticket>/` is prepared and included in the worker's permitted scope, presented via environment variables such as `KK_STAGING_DIR`.

Operations follow the roles boss (human) → auditor (final audit) → operator (execution management) → worker. Audit acceptance and final acceptance are separate operations. A verdict's signature is attribution to actor, model, session, and time, with a hash chain — it is not login authentication.

## Overview: layers and components

MeOwVERsE lets a human and multiple AI agents share development work by role. The layers run, top to bottom: policy → audit → mediation → execution management → ledger → implementation.

```
[ BOSS ] The human. Sets policy, instructs the Top Auditor AI, and gives final acceptance
   ↓
<< CAT-WALK >> A mediation Web service holding the top-audit queue (future form; today, chat windows serve as this path)
   ↓
[ Top Auditor AI ] The highest-responsibility AI. From the BOSS's instructions it decides milestones and tickets, has the operator register them, and performs final audit
   ↓
<< MotherCat >> Deterministically composes instruction documents and operator prompts, bridging auditor and operator (designed)
   ↓
[ Operator AI ] Registers tickets, spawns workers, watches progress, performs the first check
   ↓
<< KittenKitten >> The core ticket ledger: state transitions, evidence (claims) verification, verdicts
   ↓
[ Worker AI ] Implements exactly as instructed and reports with evidence
```

### The roles

- **BOSS (human)**: the policy maker. Instructs the Top Auditor AI and finally accepts (accept) audited deliverables. `accept` is the boss's operation alone.
- **Top Auditor AI**: the highest-responsibility AI. From the BOSS's instructions it designs milestones and tickets and has the operator register them. It audits worker output by the real artifacts (diffs and test results), not by report wording, and issues verdicts. The working handbook for an AI assigned to this role is [For the Top Auditor AI](docs/FOR_TOP_AUDITOR_en.md).
- **Operator AI**: the execution manager. Registers tickets, marks them ready, spawns workers, watches progress, and performs the first check (review).
- **Worker AI**: the implementer. Works exactly as the instruction document says and reports with evidence (claims) attached.

### How the components relate

```
BOSS (human) ── instructions / acceptance ── Top Auditor AI ── registration requests / instructions ── Operator AI
                                                                                                        │ kk CLI
                                                                                                        ▼
Worker AI ── spawn / report ── KittenKitten (ledger) ── MewMew (management data)
                                  │
                                  ├── Nyajesty (human Web UI, localhost)
                                  └── ZipDeKure (deliverable archives)

Future form: MotherCat watches both CAT-WALK (the audit queue) and CAT-TOWER
             (KittenKitten's Web front) and mediates audit traffic going up
             and instructions/judgements coming down.
```

- **KittenKitten (kk)**: the core — tickets, execution sessions, verification, and signed verdicts. Its CLI is `kk`. Implemented and in operation.
- **MewMew**: each project's management-data area (a folder). It holds instruction documents, staging areas, reports, and the generations of context files (ContextFiles).
- **Nyajesty**: a localhost-only human operations Web UI (board, consultation, handoff, Doctor). Implemented.
- **ZipDeKure**: the archiving component that preserves and restores deliverables with manifests and hashes.
- **MotherCat (mc)**: a generator that deterministically composes the auditor's intent (delegation scope, absolute conditions, procedures) into instruction documents and operator prompts. It opens target project DBs read-only only. Designed; implementation starts at milestone MC-M1.
- **CAT-TOWER**: KittenKitten's Web front (roadmap). REST-based ticket registration, update, and reference, with mandatory user authentication and a built-in progress viewer.
- **CAT-WALK**: a Web service holding the top-audit queue and mediating between the Top Auditor and operators (roadmap; one wing of the two-tier tower configuration). The top-auditor-side connecting command is **CatButler**.

Today's standard operation runs BOSS → Top Auditor AI → Operator AI → Worker AI over chat windows and the kk CLI. The resident forms of CAT-WALK / CAT-TOWER / MotherCat are the future form; nothing unimplemented is written here as implemented.

## Installation

### Release binaries

Distribution is via the [Releases](https://github.com/medamap/MeOwVERsE/releases) of the GitHub public mirror. Download the archive for your OS/CPU together with `SHA256SUMS`, verify, and extract into a dedicated directory. Keep the whole folder, including DLLs and native libraries. The self-contained builds need no separate .NET runtime installation. Git, and credentials for the worker CLIs/APIs you use, are needed separately. The shortest install path is the [quick install](docs/guide/quick-install.md) guide.

The distribution zip contains `cli/`, `host/`, `skill-pack/`, documents, and `install.sh` / `install.ps1`. On macOS/Linux, verify the checksum and run the installer from the extracted directory (example: Apple Silicon):

```sh
shasum -a 256 -c MeOwVERsE-osx-arm64.zip.sha256
unzip MeOwVERsE-osx-arm64.zip
sh MeOwVERsE-osx-arm64/install.sh
export PATH="$HOME/.local/bin:$PATH"
kk version
kk --help
```

On Windows x64, compare the `Get-FileHash -Algorithm SHA256` result with `.zip.sha256`, extract with `Expand-Archive`, then run the bundled `install.ps1` in PowerShell. Adding `$HOME\.local\bin` to PATH gives you `kk` (`kk.cmd`).

Install targets are `~/.local/bin/kk` (`kk.cmd` on Windows) and `~/.local/lib/meowverse/`. Reinstalling replaces this app-dedicated folder. The Host is invoked as `~/.local/lib/meowverse/host/MeOwVERsE.Host` and the JSON adapter as `~/.local/lib/meowverse/skill-pack/MeOwVERsE.SkillPack` (`.exe` on Windows). Keep each folder whole, including DLLs and native libraries. The installer does not modify PATH automatically. Old payloads under bin are removed on reinstall. Do not use a development tree as the production copy; install approved distribution artifacts.

The registry default is `~/.local/share/meowverse/installation.db` (`--registry-db`, then `MEOWVERSE_REGISTRY_DB`, take priority). Each project root's `.meowverse/project.json` is the project's identity. Normal operations resolve their target in the order: explicit `--db` / `MEOWVERSE_DB` → nearest root marker → `--project <id>` with the registry; if no target resolves, you get a guidance error. Without a registry, the legacy `.mewmew/project.db` discovery path remains for compatibility. The marker is created automatically when initialization completes; for an existing registered project you can create it with `kk --actor boss project mark --project-id PROJECT-ID --root /absolute/project-root`. `project switch` only records the last switched ID; it is a legacy, informational operation and does not change the operation target.

### From source (build.sh)

Requires the .NET 10 SDK, Git, and NuGet access for the first restore. Extract this repository and run (bash/zsh etc.):

```sh
export MEOWVERSE_SOURCE=/absolute/path/to/MeOwVERsE
cd "$MEOWVERSE_SOURCE"
./build.sh --build-only
dotnet test
kk() { dotnet "$MEOWVERSE_SOURCE/src/Cli/bin/Release/net10.0/MeOwVERsE.Cli.dll" "$@"; }
kk version
kk --help
```

`./build.sh --build-only` is the conventional Release build; extra arguments are passed to `dotnet build`.

Distribution artifacts are produced by `./build.sh` alone. It requires the .NET 10 SDK, Git, `tar`, `zip`, `shasum`, and NuGet access. It can run from any cwd and writes `MeOwVERsE-<RID>.zip`, each `.zip.sha256`, and `SHA256SUMS` under `artifacts/releases/`. Target RIDs are `osx-arm64` / `osx-x64` / `win-x64` / `linux-x64` / `linux-arm64`. CLI, Host, and SkillPack are self-contained-published per RID; documents come from HEAD's tracked `docs/` and `distribution/`, while README and LICENSE come from the working tree. On success it replaces the previous `artifacts/releases/`. Use an approved, clean checkout for publication. Successful generation for all RIDs and verified operation on each OS are separate things.

Generation is local only: no signing, OS packaging, or publication. The manual publish/tar steps in the [first-release procedure](docs/releasing.md) can be replaced by this zip and checksum generation. GitHub authentication, tags, and draft-Release confirmation/publication follow that procedure separately.

### dotnet tool (local feed, side channel)

ADD-02 built binaries are the primary distribution; the kk CLI alone can also be produced as a NuGet dotnet tool. This method requires the .NET 10 SDK and runtime. It is not published to nuget.org. Run at the repository root:

```sh
dotnet pack src/Cli/MeOwVERsE.Cli.csproj --configuration Release
dotnet tool install MeOwVERsE.Cli --version 0.1.0 \
  --source "$PWD/artifacts/nuget" --tool-path "$PWD/artifacts/kk-tool"
./artifacts/kk-tool/kk version
./artifacts/kk-tool/kk --help
```

The output is `artifacts/nuget/MeOwVERsE.Cli.0.1.0.nupkg`, and the command name is `kk`. Specify only the local feed with `--source` and keep it separate from any global install or existing `kk` with `--tool-path`. To reinstall, run `dotnet tool uninstall MeOwVERsE.Cli --tool-path "$PWD/artifacts/kk-tool"` first, then repeat the above. To use it from any cwd, add the install location's absolute path to PATH. For Host, SkillPack, and distribution documents, use the ADD-02 zip. This covers local generation and installation only; publishing to nuget.org is the boss's decision and a separate procedure.

If .NET is installed in a non-standard place such as Homebrew and `kk` cannot detect the runtime, check the actual install location with `dotnet --info` and set `DOTNET_ROOT` to the directory containing the `dotnet` binary and `shared/`. Homebrew example: `export DOTNET_ROOT="$(brew --prefix dotnet)/libexec"`.

## Minimal usage

1. **Initialization**: follow [empty-environment actor registration](distribution/skill-pack-v1/README.md) and [the full project-initialization procedure and plan.json](distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md). `project init --plan` only presents a plan; each stage needs the boss's judgement plus `project approve` → `project init --resume`. When complete, use `<project-root>/<datastore>/project.db`. Do not confuse it with the installation DB.
2. **Tickets**: prepare an Active Actor in the target DB, a real instruction document, and registered/probed workers, then register. Actor registration uses the boss's `actor register`; worker probing uses `probe <actor>` (same as `actor probe`). Initialization carries over only the boss into the project DB, so auditor, operator, and worker must also be registered on the project side. CLI/API workers start Disabled at registration and become Active after a successful authentication probe.
3. **Execution and audit**: the operator marks ready, the worker spawns, reports with evidence, the assignee reviews, the auditor gives the final verdict, and the boss accepts. The example below is for a placed project. Replace IDs, paths, models, and sessions with real values, confirming each stage's success as you go.

```sh
export MEOWVERSE_DB=/absolute/path/to/project/datastore/project.db
export MEOWVERSE_WORKSPACE=/absolute/path/to/project
export MEOWVERSE_MEW_MEW="$MEOWVERSE_WORKSPACE/MewMew"
kk --actor operator --json register --title 'purpose of the change' --instruction Instructions/task.md --assignee worker
# use the returned id in place of KKT-0001 below
kk --actor operator ready KKT-0001
kk --actor worker spawn KKT-0001 --model actual-probed-model --prompt 'the full approved instruction text'
# after the work, evidence, and report are created
kk --actor worker report KKT-0001 --file /absolute/path/to/report.md --claims /absolute/path/to/claims.json
kk --actor operator review KKT-0001 --model actual-review-model --session actual-review-session --reason 'the actual verification basis'
```

`Instructions/task.md` is a MewMew-relative instruction reference. The final audit calls `submit_verdict` as the auditor via the [skill-pack JSON adapter](distribution/skill-pack-v1/README.md) (with `decision=accept` and the real basis, model, and session). Even after successful registration the state remains `in_review`. The human boss confirms the result and executes:

```sh
kk --actor boss accept KKT-0001 --reason 'acceptance reason: audit result and deliverables confirmed'
kk --actor operator --json show KKT-0001
kk --actor operator --json doctor
```

Empty claims do not mean the evidence was verified. For worker registration, adapter prerequisites, rejections, manual operations, and handoff, see the [operations guide](docs/operations.md).

## Command list

This is the current CLI as of 2026-12-05, v1.1.2. Check arguments with `kk <command> --help`. In general, `--db` / `--actor` / `--workspace` / `--mew-mew` / `--json` can be combined. Distinguish the registration/operations DB from the installation registry's `--registry-db`.

| Purpose | Commands / subcommands |
|---|---|
| Tickets | `register`, `register-batch`, `relation add`, `relation remove`, `list`, `show`, `assign`, `ready`, `hold`, `unhold`, `cancel`, `transition`, `force-grant`, `force` |
| Actors & participants | `actor register`, `actor list`, `actor probe`, `probe <actor>`, `participant` |
| Progress & snapshots | `progress <ticket> <percent> <note>`, `snapshot` (writes viewer JSON) |
| Instruction packages | `prompt <ticket>` |
| Execution & audit | `spawn`, `resume`, `interrupt`, `report`, `review`, `verdict`, `accept` |
| Execution recovery | `execution show`, `execution reconcile`, `execution resolve`, `execution resolve-legacy` |
| Archives | `archive <ticket> --action <token> --files <paths...>`, `archive preserve`, `archive restore` |
| Document versions | `document capture`, `document versions`, `document restore` |
| Context & handover | `context`, `context gc`, `handoff`, `handoff-confirm`, `handoff-status` |
| Trust anchors & diagnostics | `anchor init`, `anchor checkpoint`, `doctor` |
| Projects | `project init`, `project resume`, `project show`, `project present`, `project approve`, `project list`, `project mark`, `project switch` (legacy, informational) |
| Development milestones | `milestone strategy`, `milestone create`, `milestone list`, `milestone close`, `milestone note <id> <note>`, `milestone assign`, `milestone tickets` |
| Milestones (wizard) | `wizard list`, `wizard show`, `wizard complete`, `wizard prepare-delivery`, `wizard template`, `wizard set-template` |
| Delegation & compensation | `delegation grant`, `delegation list`, `delegation revoke`, `rollback` |
| VCS | `vcs branch`, `vcs list`, `vcs approve`, `vcs push`, `vcs create`, `vcs status`, `vcs merge` |
| Information | `version`, `--help` |

For restore/recovery/GC/anchor prerequisites and examples, see the [operations guide](docs/operations.md). Archive construction is an explicit operation. Anchor stage 1 cross-checks against the local finalized history; it provides no independent storage or recovery backup. API workers go as far as the contract and unsupported stubs. `probe <actor>` performs the same boss-only probe and registry update as `actor probe`. With `prompt <ticket>`, an Active Actor obtains the instruction document, requires_info deliverables, and related context as a single code block; with `--json` the same body is returned in `text`. Neither command changes ticket state or events.

## Guide

User-facing guidance is in the [MeOwVERsE guide](docs/guide/README.md).

- [Overview and essence](docs/guide/overview.md): have AI agents each role-play while completing one product together. AI agents cover the places a human would otherwise have to attend to — but the human must present all the information the agents need.
- [Architecture](docs/guide/architecture.md) / [KittenKitten](docs/guide/kittenkitten.md) / [MotherCat](docs/guide/mothercat.md) / [MewMew](docs/guide/mewmew.md) / [Meow (voices)](docs/guide/meow.md)
- [Milestone management](docs/guide/milestones.md) / [Ticket management](docs/guide/tickets.md) / [Progress viewer](docs/guide/progress-viewer.md) / [Roles](docs/guide/roles.md)
- [Quick install](docs/guide/quick-install.md) / [How to use](docs/guide/how-to-use.md)

## Documents and development

- [For the Top Auditor AI](docs/FOR_TOP_AUDITOR_en.md): the working handbook for an AI agent assigned as Top Auditor
- [Document index](docs/README.md): design MV1–MV9 and operations materials
- [Operations guide](docs/operations.md): audit, handover, delegation, rollback, Doctor
- [Skill pack v1](distribution/skill-pack-v1/README.md): the install-time JSON adapter and per-role start procedures
- [Mirror setup and first release](docs/releasing.md): manual work performed after boss authentication

The policy is: GitLab (poppo-farm/MeOwVERsE, private) is canonical, and GitHub is a one-way public mirror. The default branch strategy is `main` → `develop` → `milestone/<id>` → `ticket/<ticket-id>`. Design MV1–MV9 is fixed, implementation DM1–DM6 is complete, and the system is in operation on real projects. License: [MIT](LICENSE).
