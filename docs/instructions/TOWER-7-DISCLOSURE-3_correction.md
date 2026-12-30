Correction for MCT-0034 (TOWER-7-DISCLOSURE-3). The implementation is accepted as
correct — do not change `instructionOfTicket()`, the gate, or `ticketEntryOf()`.

The defect is only in the new tests. Measured production ground truth: on the
production tower, TEM-0407's instruction arrived at watermark 866 in an entry of kind
`ticket` whose payload keys are [domain_id, instruction, kind, labels, status, title]
— a re-published ticket entry carrying the full state plus the instruction (the CSCP
node publishes with `kk tower hold ticket`). Your fixture cases and the levels smoke
section 11 instead publish the instruction in a second entry of kind `instruction`.
That shape is not what production does, and the conformance suite must pin the shape
production uses.

Do exactly this:
1. In the conformance fixture setup (front.levels.golden.json, via your generator
   script), change the second entry for LEVELS-0008 to kind `ticket`, carrying the
   same ticket_id and a payload of the production re-publish shape:
   domain_id, kind, status, title, labels, instruction (no milestone key — the
   production re-publish omitted it, and the milestone assignment must still resolve
   from the first entry). The three cases keep their ids and their intent.
2. In the levels smoke, make the section-11 second push a `ticket` entry of the same
   shape (reshape `tools/make_instruction_push.php` or replace it with an aptly named
   tool; keep the section's checks and their meaning).
3. Regenerate the fixture manifest/hashes, and correct the conformance.md 7.8 decision
   text so it describes the re-published ticket entry as the pinned shape.
4. Re-run the full verification set from the original instruction (php -l, all front
   smokes, conformance on a fresh database, --self-test) and update the worker report
   with the new measured results and a note of this correction.

Do not commit, push or merge. Every bash command begins with
`cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && `.
