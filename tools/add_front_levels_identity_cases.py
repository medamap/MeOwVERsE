#!/usr/bin/env python3
"""Adds the identity cases to the conformance fixture of the disclosure levels.

The cases are the ones of TOWER-7-DISCLOSURE-4: a ticket and a milestone that are published in
two entries each. The ledger is append only, so the front reads an identity, not an entry:

- the ticket appears **once** on the page of its domain, with the state of the newest entry that
  carries one, and the domain vitals count it once,
- the milestone appears **once** on the page of its domain, and its page shows the note of the
  newest entry of the milestone that carries one.

The script writes `tests/conformance/v1/front.levels.golden.json`:

- a domain `collapsed` at `full_open` is added to the setup,
- a milestone `cm2` is added to the setup in **two** entries: the first one registers the milestone
  and carries no note, the second one **re-publishes** it and carries the note,
- a ticket `LEVELS-0009` is added to the setup in **two** entries: the first one registers the
  ticket with the state `new` and carries no instruction, the second one **re-publishes** it with
  the state `accepted` and carries the instruction,
- seven cases are added to the group `identities`.

The canonical form of the payloads is the one of docs/tower/conformance.md section 3.1, so that
the digests the fixture records are the digests the tower computes.

Usage:
    python3 tools/add_front_levels_identity_cases.py
"""

from __future__ import annotations

import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "tests" / "conformance" / "v1"
TARGET = FIXTURES / "front.levels.golden.json"

# The domain the cases of the identities run against. It is at `full_open`, so that the
# instruction of the ticket and the note of the milestone may be seen at all.
#
# The identity is a fresh one: every other domain of the fixture owns one of the slots of the
# `dddd` shape, and the case `front.levels.legacy.private_is_not_published` probes the domain
# `018f4c40-9999-...` on purpose, so that a rule-free domain answers `private`.
COLLAPSED = "018f4c40-aaaa-7a3e-9c55-2b8e1f0d3d61"
# The slug of the milestone that is published in two entries.
COLLAPSED_MILESTONE = "cm2"
# The identity of the ticket that is published in two entries. The number of the ticket is the
# trailing digits of the identity, so the page is `/levels.mewmew/collapsed!9`.
COLLAPSED_TICKET = "LEVELS-0009"

# The marker string inside the instruction and the note. The cases assert that neither of them is
# carried to the anonymous viewer, so that no trace of the full text leaks.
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


def entry(entry_id: str, kind: str, payload: dict, ticket_id=None, actor_id="actor:boss",
          created_at="2026-12-16T00:00:00.000Z") -> dict:
    """An entry of the setup of the fixture, with the digest of its payload."""
    wire = {
        "id": entry_id,
        "kind": kind,
        "actor_id": actor_id,
        "created_at": created_at,
        "payload": payload,
        "sha256": digest(payload),
    }
    if ticket_id is not None:
        wire["ticket_id"] = ticket_id
    return wire


def build_setup_entries() -> list:
    """The entries the setup of the fixture gains."""
    return [
        # The domain the cases of the identities run against. It is at `full_open`, so that the
        # instruction of the ticket and the note of the milestone may be seen at all.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d50", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Collapsed",
            "domain_id": COLLAPSED,
            "parent_domain_id": "018f4c40-0000-7a3e-9c55-2b8e1f0d3d61",
            "slug": "collapsed",
            "state": "active",
        }),
        # The first entry of the milestone: it registers the milestone and carries no note.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d51", "milestone", {
            "display_name": "Collapsed milestone",
            "domain_id": COLLAPSED,
            "slug": COLLAPSED_MILESTONE,
            "title": "Collapsed milestone",
        }, actor_id="actor:auditor:tetra"),
        # The second entry of the milestone: it re-publishes the milestone and carries the note.
        # It comes after the entry that registered the milestone, so the newest entry that carries
        # a note is this one.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d52", "milestone", {
            "display_name": "Collapsed milestone",
            "domain_id": COLLAPSED,
            "note": f"The note of the republished milestone: {MARKER}",
            "slug": COLLAPSED_MILESTONE,
            "title": "Collapsed milestone",
        }, actor_id="actor:auditor:tetra", created_at="2026-12-16T00:00:30.000Z"),
        # The first entry of the ticket: it registers the ticket with the state `new` and carries
        # no instruction.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d53", "ticket", {
            "domain_id": COLLAPSED,
            "kind": "implement",
            "labels": ["collapsed"],
            "status": "new",
            "title": "The ticket that was published again",
        }, ticket_id=COLLAPSED_TICKET, actor_id="actor:operator:kk"),
        # The second entry of the ticket: it re-publishes the ticket with the state `accepted` and
        # carries the instruction. It comes after the entry that registered the ticket, so the
        # newest entry that carries a state and the newest entry that carries an instruction are
        # this one.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d54", "ticket", {
            "domain_id": COLLAPSED,
            "instruction": f"The instruction of the republished ticket: {MARKER}",
            "kind": "implement",
            "labels": ["collapsed"],
            "status": "accepted",
            "title": "The ticket that was published again",
        }, ticket_id=COLLAPSED_TICKET, actor_id="actor:operator:kk",
            created_at="2026-12-16T00:01:00.000Z"),
        # The rule that puts the domain at `full_open`.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d55", "visibility-rule", {
            "subject": {
                "type": "domain",
                "value": COLLAPSED,
            },
            "value": "full_open",
        }),
    ]


def build_cases() -> list:
    """The cases the fixture gains."""
    return [
        {
            "case_id": "front.levels.identities.the_republished_ticket_is_listed_once",
            "case_type": "identities",
            "note": "The ticket is published in two entries. The page of the domain lists the "
                    "ticket once: the identity of a ticket is its ticket id, and the ledger is "
                    "append only.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/collapsed?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.items",
                        "op": "array_length",
                        "value": 1,
                    },
                    {
                        "path": "$.items",
                        "op": "array_contains_ticket",
                        "value": COLLAPSED_TICKET,
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.identities.the_republished_ticket_is_counted_once",
            "case_type": "identities",
            "note": "The vitals of the domain count the ticket once: the counts follow the "
                    "identities, and a ticket that was published again is one ticket.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/collapsed?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.totals.total",
                        "op": "equals",
                        "value": "1",
                    },
                    {
                        "path": "$.totals.completed",
                        "op": "equals",
                        "value": "1",
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.identities.the_republished_ticket_shows_the_newest_state",
            "case_type": "identities",
            "note": "The listed ticket carries the state of the newest entry that carries one: "
                    "the second entry moved the ticket to `accepted`.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/collapsed?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.items[0].state",
                        "op": "equals",
                        "value": "accepted",
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.identities.the_republished_ticket_carries_its_instruction",
            "case_type": "identities",
            "note": "The page of the ticket carries the instruction for the authenticated viewer, "
                    "under the rules of TOWER-7-DISCLOSURE-3: the instruction is the one of the "
                    "newest entry of the ticket that carries one.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/collapsed!9?format=json",
                "headers": {
                    "authorization": "Bearer front-session-boss"
                },
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.items[0].instruction",
                        "op": "present"
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.identities.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer",
            "case_type": "identities",
            "note": "The anonymous viewer never sees the instruction of the republished ticket, "
                    "and the ticket carries none.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/collapsed!9?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.items[0].instruction",
                        "op": "absent"
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.identities.the_republished_milestone_is_listed_once",
            "case_type": "identities",
            "note": "The milestone is published in two entries. The page of the domain holds one "
                    "card for it: the identity of a milestone is the pair of its domain id and "
                    "its slug.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/collapsed?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.milestones",
                        "op": "array_length",
                        "value": 1,
                    },
                    {
                        "path": "$.milestones",
                        "op": "array_contains_slug",
                        "value": COLLAPSED_MILESTONE,
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.identities.the_republished_milestone_carries_its_note",
            "case_type": "identities",
            "note": "The page of the milestone shows the note of the newest entry of the "
                    "milestone that carries one, under the rules of the disclosure levels: the "
                    "note is carried at `full_open` and only for an authenticated viewer.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/collapsed@cm2?format=json",
                "headers": {
                    "authorization": "Bearer front-session-boss"
                },
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.milestones[0].note",
                        "op": "present"
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.identities.the_republished_milestone_carries_no_note_for_the_anonymous_viewer",
            "case_type": "identities",
            "note": "The anonymous viewer never sees the note of the republished milestone, and "
                    "the milestone carries none.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/collapsed@cm2?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.milestones[0].note",
                        "op": "absent"
                    },
                ],
            },
        },
    ]


def main() -> int:
    document = json.loads(TARGET.read_text(encoding="utf-8"))

    setup_entries = document["setup"]["body"]["entries"]
    known_ids = {item["id"] for item in setup_entries}
    for item in build_setup_entries():
        if item["id"] in known_ids:
            print(f"the setup already holds the entry {item['id']}", file=sys.stderr)
            return 1
    setup_entries.extend(build_setup_entries())

    cases = document["cases"]
    known_cases = {case["case_id"] for case in cases}
    new_cases = build_cases()
    for case in new_cases:
        if case["case_id"] in known_cases:
            print(f"the fixture already holds the case {case['case_id']}", file=sys.stderr)
            return 1

    # The new cases open the group of the identities, right after the cases of the text, so that
    # the groups of the fixture stay in the order of the reading.
    anchor = "front.levels.text.nothing_leaks_into_the_repository_top"
    index = next(i for i, case in enumerate(cases) if case["case_id"] == anchor)
    cases[index + 1:index + 1] = new_cases

    TARGET.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"added {len(new_cases)} cases to {TARGET.name}")
    print(f"the fixture holds {len(cases)} cases")
    return 0


if __name__ == "__main__":
    sys.exit(main())
