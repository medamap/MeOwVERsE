# CORRECT-1-IMPL-1 worker report (MCT-0057)

Implementer: Dojima Keisuke (per the boss's 2026-12-19 ruling for CORRECT-1).
Design: `docs/CORRECT-1_design.md` (MCT-0056), decisions D-1 and D-5.

## What was built

1. **Schema v28** (`SqliteTicketingDatabase.Migrations`, one new step): creates `corrections`
   (correction_id PK, ticket_id, source 'verdict'|'manual', verdict_id NULL, author, session,
   prompt, state, superseded_by, delivered_session_id, created_at, updated_at), carries every
   `verdict_prompts` row over (correction_id = the verdict_id it was stored under, source='verdict',
   author/session read from the verdict it was written with, state and delivered_session_id kept),
   drops `verdict_prompts`, adds index `corrections_ticket_state`. The verdicts ledger is untouched.
2. **Domain** (`Judgment/Domain/Correction.cs`): `Correction` record, `CorrectionState`,
   `CorrectionSource`, and `ICorrectionStore` (InsertPending taking the built record, GetPending,
   GetByTicket, MarkConsumed, SupersedePending, SupersedeOne, CountByState).
   `VerdictPrompt` / `IVerdictPromptStore` are retired, as the design decided (no facade).
3. **Infrastructure** (`Judgment/Infrastructure/SqliteCorrectionStore.cs`): the store against the
   new table, mirroring the retired store's behavior.
4. **Rewiring**: `JudgmentService` (ApplyPromptRules builds the verdict-sourced Correction),
   `WorkflowCommands` (Spawn/Resume read and consume through the new store; behavior identical —
   a single pending correction, explicit-prompt supersede rule unchanged; both move in IMPL-3),
   `Program.cs` (`kk show`'s verdict_prompts section reads from corrections with the same shape),
   DI registration.
5. **TrustAnchorStore**: schema version 28 added to the accepted-version lists (the anchor's
   table set does not include the prompt/correction tables, so no definition change was needed).

## Tests

- New: `CorrectionTests` (Domain; the PROMPT-2 cases carried onto the new surface, plus manual
  corrections and CountByState) and `CorrectionMigrationTests` (Contract; a v27 database with
  pending/delivered/superseded prompts migrates to v28 with identity, author, session and state
  preserved; fresh databases start at v28).
- Updated: the retired store's tests (VerdictPromptTests removed; its migration tests updated in
  place), the historical-restore fixtures (`LegacySessionSchema.RestoreV27` added at the head of
  the restore chain; the two inline restore scripts in ExecutionSupervisorTests extended the same
  way), and the schema-version assertions that pin the current head (27 → 28) across the suites.
- Auditor-measured results: Domain 722/722, Contract 505/505, E2E 411/411 (full runs).

## The v28 batch and the redeploy (recorded decision)

The design bundles this migration with EXTREF-1 and GROUP-1 into one v28 batch. Neither has an
implementation ticket yet, so the v28 step on develop currently contains the corrections
migration only. The shared install is **not** redeployed by this ticket: the redeploy is the
point where live databases actually migrate, and it stays held until the batch completes (or
the boss decides to ship the batch as it stands). If EXTREF-1 / GROUP-1 land before that
redeploy, their statements join this same v28 step; after a redeploy they would need v29.

## Not in this ticket

- `kk correct` and the `kk show` corrections aggregate: MCT-0058 (IMPL-2).
- Entrance composition rules (all pending corrections delivered, explicit-prompt rule retired):
  MCT-0059 (IMPL-3), which also carries the CSCP entrance-change notice.
