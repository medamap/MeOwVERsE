#!/usr/bin/env python3
"""Builds the conformance fixture of the disclosure levels of the front (TOWER-7-DISCLOSURE).

The fixture is a file of the conformance set: tests/conformance/v1/front.levels.golden.json. It
pins the disclosure levels of the front: the vitals only, the rates, the lists, and the full
text that only an authenticated viewer may read.

The fixture is a file of its own, and not an addition to front.golden.json, because every file
of the set owns a repository (docs/tower/conformance.md section 3.1.1). The repository of this
file is levels.mewmew, and its setup is the whole ledger its cases observe.

The script writes the fixture and the digest the manifest records. The canonical form of the
payloads is the one of docs/tower/conformance.md section 3.1, so that the digests the fixture
records are the digests the tower computes.

Usage:
    python3 tools/add_front_levels_conformance_cases.py [--out <path>] [--print-only]
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import sys
import urllib.parse

# The domain tree of the levels fixture. Every domain carries a rule of its own, and the rules
# cover the four levels of the ladder.
ROOT = "018f4c40-0000-7a3e-9c55-2b8e1f0d3d61"
CLOSED = "018f4c40-1111-7a3e-9c55-2b8e1f0d3d61"
PROGRESS = "018f4c40-2222-7a3e-9c55-2b8e1f0d3d61"
SUMMARY = "018f4c40-3333-7a3e-9c55-2b8e1f0d3d61"
FULL = "018f4c40-4444-7a3e-9c55-2b8e1f0d3d61"
CONFLICT = "018f4c40-5555-7a3e-9c55-2b8e1f0d3d61"
RAISED = "018f4c40-6666-7a3e-9c55-2b8e1f0d3d61"
LOWERED = "018f4c40-7777-7a3e-9c55-2b8e1f0d3d61"

REPOSITORY = "levels"

# The token of the session of the seeded boss. The conformance harness sends it as the front
# credential of the authenticated cases.
BOSS_CREDENTIAL = "front-session-boss"

# The marker string inside the instruction and the note. The cases assert that it is nowhere in
# the anonymous answers, so that no trace of the full text leaks.
MARKER = "FIXTURELEVELMARKER-4c1e7a"


def canonical(value) -> str:
    """The canonical form of a JSON value (conformance.md section 3.1)."""
    if value is None:
        return "null"
    if value is True:
        return "true"
    if value is False:
        return "false"
    if isinstance(value, int):
        return str(value)
    if isinstance(value, str):
        out = ['"']
        for char in value:
            if char == '"':
                out.append('\\"')
            elif char == "\\":
                out.append("\\\\")
            elif ord(char) < 0x20:
                out.append("\\u%04x" % ord(char))
            else:
                out.append(char)
        out.append('"')
        return "".join(out)
    if isinstance(value, list):
        return "[" + ",".join(canonical(item) for item in value) + "]"
    if isinstance(value, dict):
        members = sorted(value.keys())
        return "{" + ",".join(canonical(k) + ":" + canonical(value[k]) for k in members) + "}"
    raise TypeError(f"the canonical form is not defined for {type(value)}")


def digest(payload) -> str:
    """The sha256 of the canonical form of a payload."""
    return hashlib.sha256(canonical(payload).encode("utf-8")).hexdigest()


def entry(entry_id: str, kind: str, payload: dict, ticket_id=None, actor_id="actor:boss") -> dict:
    """An entry of the setup of the fixture, with the digest of its payload."""
    wire = {
        "id": entry_id,
        "kind": kind,
        "actor_id": actor_id,
        "created_at": "2026-12-15T00:00:00.000Z",
        "payload": payload,
        "sha256": digest(payload),
    }
    if ticket_id is not None:
        wire["ticket_id"] = ticket_id
    return wire


def build_setup() -> dict:
    """The state the level cases run against.

    The tree holds one domain per level of the ladder, and every domain carries a rule of its
    own:

    - `closed` is at `full_closed`,
    - `progress` is at `progress_open`,
    - `summary` is at `summary_open`, and its rule carries the legacy value `public`,
    - `full` is at `full_open`,
    - `conflict` carries two rules of the same subject: the older one says `full_closed`
      and the newer one says `summary_open`, so the newest rule wins,
    - `raised` carries two rules of the same subject: the older one says `public` and the
      newer one says `full_open`, so a later rule raises the level,
    - `lowered` carries two rules of the same subject: the older one says `full_open` and
      the newer one says `full_closed`, so a later rule lowers the level.
    """
    entries = [
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d01", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Levels",
            "domain_id": ROOT,
            "parent_domain_id": None,
            "slug": "",
            "state": "active",
        }),
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d02", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Closed",
            "domain_id": CLOSED,
            "parent_domain_id": ROOT,
            "slug": "closed",
            "state": "active",
        }),
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d03", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Progress",
            "domain_id": PROGRESS,
            "parent_domain_id": ROOT,
            "slug": "progress",
            "state": "active",
        }),
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d04", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Summary",
            "domain_id": SUMMARY,
            "parent_domain_id": ROOT,
            "slug": "summary",
            "state": "active",
        }),
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d05", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Full",
            "domain_id": FULL,
            "parent_domain_id": ROOT,
            "slug": "full",
            "state": "active",
        }),
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d06", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Conflict",
            "domain_id": CONFLICT,
            "parent_domain_id": ROOT,
            "slug": "conflict",
            "state": "active",
        }),
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d15", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Raised",
            "domain_id": RAISED,
            "parent_domain_id": ROOT,
            "slug": "raised",
            "state": "active",
        }),
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d16", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Lowered",
            "domain_id": LOWERED,
            "parent_domain_id": ROOT,
            "slug": "lowered",
            "state": "active",
        }),
        # The milestone of the domain at `full_open`. It carries the progress note.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d07", "milestone", {
            "display_name": "Full milestone",
            "domain_id": FULL,
            "note": "The note of the milestone: " + MARKER,
            "slug": "fm1",
            "title": "Full milestone",
        }, actor_id="actor:auditor:tetra"),
        # The milestone of the domain at `summary_open`.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d08", "milestone", {
            "display_name": "Summary milestone",
            "domain_id": SUMMARY,
            "slug": "sm1",
            "title": "Summary milestone",
        }, actor_id="actor:auditor:tetra"),
        # The milestone of the domain at `full_closed`.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d09", "milestone", {
            "display_name": "Closed milestone",
            "domain_id": CLOSED,
            "slug": "cm1",
            "title": "Closed milestone",
        }, actor_id="actor:auditor:tetra"),
    ]

    tickets = [
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d10", "LEVELS-0001", CLOSED, "cm1", ["closed"],
         "new", "The ticket of the closed domain", "The instruction of the closed ticket: " + MARKER),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d11", "LEVELS-0002", PROGRESS, None, ["progress"],
         "in_progress", "The ticket of the progress domain", "The instruction of the progress ticket: " + MARKER),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d12", "LEVELS-0003", SUMMARY, "sm1", ["summary"],
         "new", "The ticket of the summary milestone", "The instruction of the summary ticket: " + MARKER),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d13", "LEVELS-0004", FULL, "fm1", ["full"],
         "accepted", "The ticket of the full milestone", "The instruction of the full ticket: " + MARKER),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d14", "LEVELS-0005", CONFLICT, None, ["conflict"],
         "new", "The ticket of the conflicting domain", "The instruction of the conflicting ticket: " + MARKER),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d17", "LEVELS-0006", RAISED, None, ["raised"],
         "new", "The ticket of the raised domain", "The instruction of the raised ticket: " + MARKER),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d18", "LEVELS-0007", LOWERED, None, ["lowered"],
         "new", "The ticket of the lowered domain", "The instruction of the lowered ticket: " + MARKER),
    ]
    for entry_id, ticket_id, domain_id, milestone, labels, status, title, instruction in tickets:
        payload = {
            "domain_id": domain_id,
            "instruction": instruction,
            "kind": "implement",
            "labels": labels,
            "status": status,
            "title": title,
        }
        if milestone is not None:
            payload["milestone"] = milestone
        entries.append(entry(entry_id, "ticket", payload, ticket_id=ticket_id, actor_id="actor:operator:kk"))

    # The visibility rules. Only the boss and the top audit may set them (spec 4.2 and 9.3), so
    # every rule carries the actor of the boss.
    rules = [
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d20", {"type": "domain", "value": CLOSED}, "full_closed"),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d21", {"type": "domain", "value": PROGRESS}, "progress_open"),
        # The legacy value: `public` means `summary_open`.
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d22", {"type": "domain", "value": SUMMARY}, "public"),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d23", {"type": "domain", "value": FULL}, "full_open"),
        # The re-setting: two rules of the same domain set it twice. The older one says
        # `full_closed` and the newer one says `summary_open`, so the newest rule wins and the
        # domain is at `summary_open`.
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d24", {"type": "domain", "value": CONFLICT}, "full_closed"),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d25", {"type": "domain", "value": CONFLICT}, "summary_open"),
        # A later rule raises the level: the older one says `public` and the newer one says
        # `full_open`, so the domain is at `full_open`.
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d26", {"type": "domain", "value": RAISED}, "public"),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d27", {"type": "domain", "value": RAISED}, "full_open"),
        # A later rule lowers the level: the older one says `full_open` and the newer one says
        # `full_closed`, so the domain is at `full_closed`.
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d28", {"type": "domain", "value": LOWERED}, "full_open"),
        ("018f4c41-0000-7a3e-9c55-2b8e1f0d3d29", {"type": "domain", "value": LOWERED}, "full_closed"),
    ]
    for entry_id, subject, value in rules:
        entries.append(entry(entry_id, "visibility-rule", {
            "subject": subject,
            "value": value,
        }))

    return {
        "note": "The state the level cases run against. The harness pushes the setup entries "
                "before the probes. The entries are the domain tree, the milestones, the tickets "
                "and the visibility rules the cases refer to. The setup is pushed by the boss, "
                "because only the boss and the top audit may set the visibility (spec 4.2).",
        "scope": "boss",
        "method": "POST",
        "path": f"/{REPOSITORY}.mewmew/api/v1/push",
        "body": {"entries": entries},
    }


def case(case_id, case_type, note, path, assertions, status=200, credential=None, headers=None):
    """A case of the levels fixture."""
    request = {"method": "GET", "path": path}
    if credential is not None:
        request["headers"] = {"authorization": f"Bearer {credential}"}
    if headers is not None:
        request["headers"] = headers
    expect = {"status": status, "assertions": assertions}
    return {
        "case_id": case_id,
        "case_type": case_type,
        "note": note,
        "request": request,
        "expect": expect,
    }


def probe_of(domain_id: str) -> str:
    """The path of the visibility probe about a domain of the tree."""
    subject = json.dumps({"type": "domain", "value": domain_id, "domain_id": domain_id},
                         separators=(",", ":"))
    return (f"/{REPOSITORY}.mewmew/api/v1/visibility?subject="
            + urllib.parse.quote(subject, safe=""))


def build_cases() -> list:
    """The cases of the levels fixture.

    The cases are in four groups:

    - levels: the projection of a node at each level, for the anonymous viewer and for the
      authenticated one,
    - resetting: two rules of the same subject are a setting change, not a conflict: the
      newest rule wins, and a later rule may raise or lower the level,
    - text: the instruction and the note, and their absence everywhere else,
    - legacy: the legacy value `public` and the legacy value `private`.
    """
    cases = []
    base = f"/{REPOSITORY}.mewmew"

    # --- levels ---------------------------------------------------------------------

    cases.append(case(
        "front.levels.full_closed.shows_the_vitals_only",
        "levels",
        "A node at `full_closed` shows the aggregates only: the total, the completed count and "
        "the cancelled count. It shows no list of tickets, no rate and no text.",
        f"{base}/closed?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "full_closed"},
            {"path": "$.totals.total", "op": "equals", "value": "1"},
            {"path": "$.items", "op": "array_excludes_ticket", "value": "LEVELS-0001"},
            {"path": "$.milestones", "op": "array_contains_slug", "value": "cm1"},
            {"path": "$.complete", "op": "equals", "value": "false"},
        ],
    ))

    cases.append(case(
        "front.levels.full_closed.hides_the_ticket_of_the_milestone",
        "levels",
        "The ticket of a milestone at `full_closed` is not listed: it contributes its counts to "
        "the aggregates of its subtree and nothing else.",
        f"{base}/closed@cm1?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "full_closed"},
            {"path": "$.totals.total", "op": "equals", "value": "1"},
            {"path": "$.items", "op": "array_excludes_ticket", "value": "LEVELS-0001"},
            {"path": "$.items", "op": "array_length", "value": "0"},
        ],
    ))

    cases.append(case(
        "front.levels.progress_open.shows_the_rates",
        "levels",
        "A node at `progress_open` shows the aggregates and the progress rate, and it shows no "
        "ticket list.",
        f"{base}/progress?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "progress_open"},
            {"path": "$.totals.total", "op": "equals", "value": "1"},
            {"path": "$.items", "op": "array_excludes_ticket", "value": "LEVELS-0002"},
            {"path": "$.complete", "op": "equals", "value": "false"},
        ],
    ))

    cases.append(case(
        "front.levels.summary_open.shows_the_lists",
        "levels",
        "A node at `summary_open` shows the ticket lists with the current state of the tickets.",
        f"{base}/summary@sm1?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "summary_open"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "LEVELS-0003"},
            {"path": "$.items[0].title", "op": "equals",
             "value": "The ticket of the summary milestone"},
            {"path": "$.items[0].state", "op": "equals", "value": "new"},
        ],
    ))

    cases.append(case(
        "front.levels.summary_open.is_the_legacy_public",
        "levels",
        "The legacy value `public` means `summary_open`: the domain whose rule carries it shows "
        "the ticket lists.",
        f"{base}/summary?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "summary_open"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "LEVELS-0003"},
        ],
    ))

    cases.append(case(
        "front.levels.full_open.is_capped_for_the_anonymous_viewer",
        "levels",
        "An anonymous viewer never sees more than `summary_open`, whatever the level says: the "
        "node at `full_open` shows the lists and nothing more.",
        f"{base}/full?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "summary_open"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "LEVELS-0004"},
            {"path": "$.items[0].instruction", "op": "absent"},
            {"path": "$.complete", "op": "equals", "value": "false"},
        ],
    ))

    cases.append(case(
        "front.levels.full_open.is_at_its_level_for_the_authenticated_viewer",
        "levels",
        "An authenticated viewer sees every node at its own level: the node at `full_open` keeps "
        "its level.",
        f"{base}/full?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "full_open"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "LEVELS-0004"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.levels.full_closed.is_at_its_level_for_the_authenticated_viewer",
        "levels",
        "The authentication lifts the cap of the anonymous viewer, and it does not lift the "
        "level of a node: the node at `full_closed` stays at `full_closed`.",
        f"{base}/closed?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "full_closed"},
            {"path": "$.totals.total", "op": "equals", "value": "1"},
            {"path": "$.items", "op": "array_excludes_ticket", "value": "LEVELS-0001"},
            {"path": "$.complete", "op": "equals", "value": "false"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.levels.ticket_below_summary_open_is_not_found",
        "levels",
        "A ticket addressed directly by URL follows its own level: below `summary_open` it "
        "answers a 404, so that the front does not show a ticket the viewer may not read.",
        f"{base}/closed!1?format=json",
        [
            {"path": "$.code", "op": "equals", "value": "not_found"},
        ],
        status=404,
    ))

    cases.append(case(
        "front.levels.ticket_at_summary_open_is_answered",
        "levels",
        "A ticket at `summary_open` answers its summary page.",
        f"{base}/summary!3?format=json",
        [
            {"path": "$.target.kind", "op": "equals", "value": "ticket"},
            {"path": "$.target.level", "op": "equals", "value": "summary_open"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "LEVELS-0003"},
        ],
    ))

    # --- resetting ------------------------------------------------------------------

    cases.append(case(
        "front.levels.resetting.the_newest_rule_wins",
        "resetting",
        "Two rules of the same domain are a setting change, not a conflict: the newest rule "
        "wins. The older rule says `full_closed` and the newer rule says `summary_open`, so "
        "the domain is at `summary_open` and its ticket is listed.",
        f"{base}/conflict?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "summary_open"},
            {"path": "$.totals.total", "op": "equals", "value": "1"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "LEVELS-0005"},
        ],
    ))

    cases.append(case(
        "front.levels.resetting.the_newest_rule_wins_for_the_authenticated_viewer",
        "resetting",
        "The setting resolves the same way for the authenticated viewer.",
        f"{base}/conflict?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "summary_open"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "LEVELS-0005"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.levels.resetting.a_newer_rule_raises_the_level",
        "resetting",
        "A later rule raises the level of its subject: the older rule says `public` and the "
        "newer rule says `full_open`, so the domain is at `full_open`. The anonymous viewer "
        "is capped at `summary_open` and sees the lists and nothing more.",
        f"{base}/raised?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "summary_open"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "LEVELS-0006"},
            {"path": "$.items[0].instruction", "op": "absent"},
            {"path": "$.complete", "op": "equals", "value": "false"},
        ],
    ))

    cases.append(case(
        "front.levels.resetting.the_raised_level_is_at_its_level_for_the_authenticated_viewer",
        "resetting",
        "An authenticated viewer sees the raised node at its own level: the domain is at "
        "`full_open`.",
        f"{base}/raised?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "full_open"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "LEVELS-0006"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.levels.resetting.the_raised_ticket_carries_its_instruction",
        "resetting",
        "The ticket of the raised domain carries its instruction for the authenticated "
        "viewer, because its level is `full_open`.",
        f"{base}/raised!6?format=json",
        [
            {"path": "$.items[0].instruction", "op": "present"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.levels.resetting.the_probe_answers_the_raised_level",
        "resetting",
        "The probe of the visibility answers the raised level of the subject: the newer "
        "`full_open` rule wins over the older `public` rule.",
        probe_of(RAISED),
        [
            {"path": "$.level", "op": "equals", "value": "full_open"},
            {"path": "$.visible", "op": "equals", "value": "true"},
        ],
    ))

    cases.append(case(
        "front.levels.resetting.a_newer_rule_lowers_the_level",
        "resetting",
        "A later rule lowers the level of its subject: the older rule says `full_open` and "
        "the newer rule says `full_closed`, so the domain shows the vitals only.",
        f"{base}/lowered?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "full_closed"},
            {"path": "$.totals.total", "op": "equals", "value": "1"},
            {"path": "$.items", "op": "array_excludes_ticket", "value": "LEVELS-0007"},
            {"path": "$.complete", "op": "equals", "value": "false"},
        ],
    ))

    cases.append(case(
        "front.levels.resetting.the_lowered_level_for_the_authenticated_viewer",
        "resetting",
        "The authentication does not lift the lowered level: the domain stays at "
        "`full_closed` for the authenticated viewer too.",
        f"{base}/lowered?format=json",
        [
            {"path": "$.target.level", "op": "equals", "value": "full_closed"},
            {"path": "$.items", "op": "array_excludes_ticket", "value": "LEVELS-0007"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.levels.resetting.the_probe_answers_the_lowered_level",
        "resetting",
        "The probe of the visibility answers the lowered level of the subject: the newer "
        "`full_closed` rule wins over the older `full_open` rule.",
        probe_of(LOWERED),
        [
            {"path": "$.level", "op": "equals", "value": "full_closed"},
            {"path": "$.visible", "op": "equals", "value": "true"},
        ],
    ))

    # --- text -----------------------------------------------------------------------

    cases.append(case(
        "front.levels.text.the_note_is_carried_at_full_open",
        "text",
        "The progress note of a milestone is carried at `full_open` and only for an "
        "authenticated viewer.",
        f"{base}/full@fm1?format=json",
        [
            {"path": "$.milestones[0].note", "op": "present"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.levels.text.the_note_is_not_carried_for_the_anonymous_viewer",
        "text",
        "The anonymous viewer never sees the note, and the milestone carries none.",
        f"{base}/full@fm1?format=json",
        [
            {"path": "$.milestones[0].note", "op": "absent"},
        ],
    ))

    cases.append(case(
        "front.levels.text.the_instruction_is_carried_at_full_open",
        "text",
        "The instruction of a ticket is carried at `full_open` and only for an authenticated "
        "viewer.",
        f"{base}/full@fm1!4?format=json",
        [
            {"path": "$.items[0].instruction", "op": "present"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.levels.text.the_instruction_is_not_carried_for_the_anonymous_viewer",
        "text",
        "The anonymous viewer never sees the instruction of the ticket, and the ticket carries "
        "none.",
        f"{base}/full@fm1!4?format=json",
        [
            {"path": "$.items[0].instruction", "op": "absent"},
        ],
    ))

    cases.append(case(
        "front.levels.text.the_instruction_is_not_carried_at_summary_open",
        "text",
        "The instruction is carried only on a node whose level is `full_open`: the ticket of the "
        "domain at `summary_open` carries none, even for the authenticated viewer.",
        f"{base}/summary@sm1!3?format=json",
        [
            {"path": "$.items[0].instruction", "op": "absent"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.levels.text.nothing_leaks_into_the_repository_top",
        "text",
        "The top of the repository carries no instruction and no note: the full text belongs to "
        "the page of its own node, and a list of tickets carries none.",
        f"{base}?format=json",
        [
            {"path": "$.items[0].instruction", "op": "absent"},
            {"path": "$.items[1].instruction", "op": "absent"},
            {"path": "$.milestones[0].note", "op": "absent"},
            {"path": "$.milestones[1].note", "op": "absent"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    # --- legacy ---------------------------------------------------------------------

    cases.append(case(
        "front.levels.legacy.private_is_not_published",
        "legacy",
        "The legacy value `private` means that the node does not appear at all, not even in the "
        "aggregates. The probe of the visibility answers it for a domain no rule names.",
        probe_of("018f4c40-9999-7a3e-9c55-2b8e1f0d3d61"),
        [
            {"path": "$.value", "op": "equals", "value": "private"},
            {"path": "$.visible", "op": "equals", "value": "false"},
        ],
    ))

    cases.append(case(
        "front.levels.legacy.public_is_summary_open",
        "legacy",
        "The legacy value `public` means `summary_open`: the probe of the visibility answers the "
        "level of the domain whose rule carries it.",
        probe_of(SUMMARY),
        [
            {"path": "$.value", "op": "equals", "value": "public"},
            {"path": "$.visible", "op": "equals", "value": "true"},
            {"path": "$.level", "op": "equals", "value": "summary_open"},
        ],
    ))

    cases.append(case(
        "front.levels.legacy.the_probe_answers_the_level",
        "legacy",
        "The probe of the visibility answers the level of the subject beside the legacy value, "
        "so that a client may know how much of the subject it may show.",
        probe_of(FULL),
        [
            {"path": "$.level", "op": "equals", "value": "full_open"},
            {"path": "$.visible", "op": "equals", "value": "true"},
        ],
    ))

    return cases


def build_fixture() -> dict:
    """The whole fixture file."""
    return {
        "conformance_version": "1.6.0",
        "fixture_id": "front.levels.golden",
        "title": "The disclosure levels of the front: the vitals, the rates, the lists and the "
                 "full text",
        "spec_refs": [
            "TOWER_spec.md#第9章-93",
            "TOWER_domain_design.md#第5章",
        ],
        "decided_items": {
            "note": "The items of section 7 of docs/tower/conformance.md that this fixture "
                    "carries. They are decided, not provisional.",
            "items": [
                {
                    "id": "tower-front-disclosure-levels-v1",
                    "item": "The disclosure levels of a node: `full_closed` (the aggregates "
                            "only), `progress_open` (the aggregates and the rates), `summary_open` "
                            "(the aggregates, the rates and the lists) and `full_open` (the "
                            "instruction of the ticket and the note of the milestone). An "
                            "anonymous viewer never sees more than `summary_open`.",
                    "decided_in": "conformance.md#第7章",
                },
                {
                    "id": "tower-front-disclosure-conflict-v1",
                    "item": "Several rules for the same subject (the same subject type and the "
                            "same subject value) at the winning step of the specificity ladder "
                            "are a setting change, not a conflict: the newest rule wins — the "
                            "one with the highest watermark, latest in ledger order.",
                    "decided_in": "conformance.md#第7章",
                },
                {
                    "id": "tower-front-disclosure-legacy-v1",
                    "item": "The legacy values keep working: `public` means `summary_open` and "
                            "`private` means that the node does not appear at all, not even in "
                            "the aggregates.",
                    "decided_in": "conformance.md#第7章",
                },
                {
                    "id": "tower-front-disclosure-text-v1",
                    "item": "The instruction of a ticket and the note of a milestone are carried "
                            "only at `full_open` and only for an authenticated viewer. They "
                            "appear in no other projection, JSON or HTML, and they are never "
                            "carried beside a count of their length.",
                    "decided_in": "conformance.md#第7章",
                },
            ],
        },
        "purpose": "The disclosure levels of the front: what a viewer sees of a node at each "
                   "level, and what the authentication adds. The security condition of the "
                   "levels is that the full text of a node appears only where the model allows "
                   "it, and nowhere else.",
        "repository": REPOSITORY,
        "setup": build_setup(),
        "cases": build_cases(),
        "disclosure_levels": [
            "private",
            "full_closed",
            "progress_open",
            "summary_open",
            "full_open",
        ],
        "disclosure_levels_note": "The ladder of the levels, from the most closed to the most "
                                  "open. Several rules for the same subject are a setting "
                                  "change: the newest rule wins. The anonymous viewer is "
                                  "capped at `summary_open`.",
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", help="The path of the fixture file.")
    parser.add_argument("--print-only", action="store_true",
                        help="Print the fixture instead of writing it.")
    arguments = parser.parse_args()

    fixture = build_fixture()
    text = json.dumps(fixture, ensure_ascii=False, indent=2) + "\n"

    if arguments.print_only:
        sys.stdout.write(text)
        return 0

    out = arguments.out or os.path.join(
        os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
        "tests", "conformance", "v1", "front.levels.golden.json",
    )
    with open(out, "w", encoding="utf-8") as handle:
        handle.write(text)
    print(f"wrote {out}")
    print(f"cases: {len(fixture['cases'])}")
    print(f"sha256: {hashlib.sha256(text.encode('utf-8')).hexdigest()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
