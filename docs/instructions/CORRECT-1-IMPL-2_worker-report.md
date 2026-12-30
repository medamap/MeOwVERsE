# CORRECT-1-IMPL-2 worker report (MCT-0058)

Implementer: Dojima Keisuke (per the boss's 2026-12-19 ruling for CORRECT-1).
Design: `docs/CORRECT-1_design.md` (MCT-0056), decisions D-2 and D-4.

## What was built

1. **`kk correct <ticket> (--prompt | --prompt-file) [--supersedes <correction-id>]`**
   (`WorkflowCommands.Correct` + the CLI verb): registers a correction with source='manual'
   into the corrections store from IMPL-1. Prompt validation follows the verdict prompt's
   discipline (exactly one form, never blank, unreadable file is an argument error).
2. **State gate**: registration is allowed only while the ticket is in_progress, processed,
   in_review, rejected, interrupted or on_hold; any other state is a state error and the
   ledger is unchanged.
3. **Actor gate**: the boss (RegistryService.IsBoss), a top-level auditor (active actor with
   the "top-level" skill tag — the same capability ConsultService checks), or the actor bound
   to the ticket's auditor participant. Anyone else gets a permission error. WorkflowCommands
   gained an optional IParticipantRepository for the binding lookup.
4. **`--supersedes`**: retires exactly the named pending correction of the same ticket,
   recording superseded_by = the new correction's id. A missing, foreign or non-pending
   target is an error and nothing is registered.
5. **`kk correct list <ticket>`**: the ticket's corrections in registration order with id,
   source, verdict id (for verdict-sourced ones), author, session, state, superseded_by,
   delivered_session_id, prompt and created_at.
6. **`kk show` counts**: a `"corrections": {"pending", "delivered", "superseded"}` aggregate
   next to the existing verdict_prompts section.
7. **Escalation warning**: when the ticket already has two or more delivered corrections,
   registration still succeeds and one warning line is printed to stderr, mirroring the
   verdict escalation warning's intent.
8. Help text and the command registry gained the new verb.

## Tests

New E2E file `tests/MeOwVERsE.Tests.E2E/CorrectionCliTests.cs` (6 tests, CORRECT-1/6..11):
registration + list + show counts; refusal on new and accepted tickets with the ledger
unchanged; the actor gate (assignee and unrelated operator refused; top-level, the ticket's
auditor and the boss allowed); the warning after two delivered corrections; --supersedes
semantics including the non-pending error; prompt form validation. Full suites re-measured
by the auditor.

## Not in this ticket

- Entrance composition (all pending corrections delivered at spawn/resume, the
  explicit-prompt supersede rule retired, resume context `corrections` array): MCT-0059
  (IMPL-3), which also carries the CSCP entrance-change notice.
- No schema change in this ticket.
