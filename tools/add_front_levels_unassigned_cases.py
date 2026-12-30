#!/usr/bin/env python3
"""Adds the unassigned-ticket cases to the conformance fixture of the disclosure levels.

The cases are the ones of TOWER-8-UNASSIGNED: a ticket whose payload carries NO `milestone` key
at all, the shape the production ledger has.

The setup gains a domain `unassigned` at `full_open`, a milestone `um1` and a ticket `LEVELS-0010`
whose payload carries no milestone key. The cases fix:

- the ticket resolves at the ROOT address (`/levels.mewmew/!10`) with its page projection,
- it appears in the `unassigned` array of the root projection and in NO milestone list,
- the instruction is carried for the authenticated viewer and hidden for the anonymous one,
- after a second entry that DOES carry a milestone, the ticket leaves the `unassigned` array, the
  root address answers a 404, and the milestone address answers.

The canonical form of the payloads is the one of docs/tower/conformance.md section 3.1, so that
the digests the fixture records are the digests the tower computes.

Usage:
    python3 tools/add_front_levels_unassigned_cases.py
"""

from __future__ import annotations

import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "tests" / "conformance" / "v1"
TARGET = FIXTURES / "front.levels.golden.json"

# The domain the cases of the unassigned tickets run against. It is at `full_open`, so that the
# instruction of the ticket may be seen at all.
#
# The identity is a fresh one: every other domain of the fixture owns one of the slots of the
# `dddd` shape, and the case `front.levels.legacy.private_is_not_published` probes the domain
# `018f4c40-9999-...` on purpose, so that a rule-free domain answers `private`.
UNASSIGNED = "018f4c40-bbbb-7a3e-9c55-2b8e1f0d3d61"
# The slug of the milestone of the domain. The ticket is bound to it by the second entry.
UNASSIGNED_MILESTONE = "um1"
# The identity of the ticket that carries no milestone. The number of the ticket is the trailing
# digits of the identity, so the root address is `/levels.mewmew/!10`.
UNASSIGNED_TICKET = "LEVELS-0010"

# The marker string inside the instruction. The cases assert that the anonymous viewer never sees
# it, so that no trace of the full text leaks.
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
        # The domain the cases of the unassigned tickets run against. It is at `full_open`, so
        # that the instruction of the ticket may be seen at all.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d60", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Unassigned",
            "domain_id": UNASSIGNED,
            "parent_domain_id": "018f4c40-0000-7a3e-9c55-2b8e1f0d3d61",
            "slug": "unassigned",
            "state": "active",
        }),
        # The milestone of the domain. The ticket is bound to it by a later entry, so the
        # milestone list of the domain is empty until then.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d61", "milestone", {
            "display_name": "Unassigned milestone",
            "domain_id": UNASSIGNED,
            "slug": UNASSIGNED_MILESTONE,
            "title": "Unassigned milestone",
        }, actor_id="actor:auditor:tetra"),
        # The ticket that carries NO milestone. The payload has NO `milestone` key at all: this is
        # the shape the production ledger has (the keys are `domain_id`, `instruction`, `kind`,
        # `labels`, `status` and `title`).
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d62", "ticket", {
            "domain_id": UNASSIGNED,
            "instruction": f"The instruction of the unassigned ticket: {MARKER}",
            "kind": "implement",
            "labels": ["unassigned"],
            "status": "new",
            "title": "The ticket that carries no milestone",
        }, ticket_id=UNASSIGNED_TICKET, actor_id="actor:operator:kk"),
        # The rule that puts the domain at `full_open`.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d63", "visibility-rule", {
            "subject": {
                "type": "domain",
                "value": UNASSIGNED,
            },
            "value": "full_open",
        }),
    ]


def build_binding_entry() -> dict:
    """The entry that binds the ticket to the milestone of its domain.

    The ticket is published again, and the second entry DOES carry a milestone. The binding of a
    ticket is the milestone of the newest entry of the ticket that CARRIES a milestone, so the
    ticket leaves the section of the unassigned tickets and its canonical address becomes the
    milestone one (TOWER-8-UNASSIGNED).
    """
    payload = {
        "domain_id": UNASSIGNED,
        "instruction": f"The instruction of the bound ticket: {MARKER}",
        "kind": "implement",
        "labels": ["unassigned"],
        "milestone": UNASSIGNED_MILESTONE,
        "status": "new",
        "title": "The ticket that carries no milestone",
    }
    return {
        "id": "018f4c41-0000-7a3e-9c55-2b8e1f0d3d64",
        "kind": "ticket",
        "actor_id": "actor:operator:kk",
        "created_at": "2026-12-16T00:02:00.000Z",
        "ticket_id": UNASSIGNED_TICKET,
        "payload": payload,
        "sha256": digest(payload),
    }


def build_cases() -> list:
    """The cases the fixture gains."""
    binding_push = {
        "method": "POST",
        "path": "/levels.mewmew/api/v1/push",
        "body": {"entries": [build_binding_entry()]},
    }

    return [
        {
            "case_id": "front.levels.unassigned.the_ticket_resolves_at_the_root_address",
            "case_type": "unassigned",
            "note": "A ticket whose payload carries no milestone key has no page under the "
                    "milestone form, because it belongs to no milestone. The ROOT address "
                    "`/levels.mewmew/!10` names it, and the page it answers is the page of the "
                    "ticket.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/!10?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.target.kind",
                        "op": "equals",
                        "value": "ticket",
                    },
                    {
                        "path": "$.target.ticket_id",
                        "op": "equals",
                        "value": UNASSIGNED_TICKET,
                    },
                    {
                        "path": "$.items",
                        "op": "array_contains_ticket",
                        "value": UNASSIGNED_TICKET,
                    },
                    {
                        "path": "$.items[0].milestone",
                        "op": "absent",
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.unassigned.the_root_carries_the_unassigned_array",
            "case_type": "unassigned",
            "note": "The root of the repository carries the section of the tickets that carry no "
                    "milestone, so that a milestone-less ticket is listed somewhere.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.unassigned",
                        "op": "array_contains_ticket",
                        "value": UNASSIGNED_TICKET,
                    },
                    {
                        "path": "$.unassigned[0].milestone",
                        "op": "absent",
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.unassigned.the_ticket_is_in_no_milestone_list",
            "case_type": "unassigned",
            "note": "The ticket that carries no milestone belongs to no milestone list: the list of "
                    "the milestone of its domain does not hold it.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/unassigned@um1?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.items",
                        "op": "array_excludes_ticket",
                        "value": UNASSIGNED_TICKET,
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.unassigned.the_instruction_is_carried_for_the_authenticated_viewer",
            "case_type": "unassigned",
            "note": "The page of the ticket at the root address carries the instruction for the "
                    "authenticated viewer, under the rules of the disclosure levels.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/!10?format=json",
                "headers": {
                    "authorization": "Bearer front-session-boss"
                },
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.items[0].instruction",
                        "op": "present",
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.unassigned.the_instruction_is_hidden_for_the_anonymous_viewer",
            "case_type": "unassigned",
            "note": "The anonymous viewer never sees the instruction of the ticket at the root "
                    "address, exactly as it never sees it under the milestone form.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/!10?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.items[0].instruction",
                        "op": "absent",
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.unassigned.the_ticket_leaves_the_unassigned_array_after_the_binding",
            "case_type": "unassigned",
            "note": "The ticket is published again, and the second entry DOES carry a milestone. "
                    "The binding of a ticket is the milestone of the newest entry that CARRIES "
                    "one, so the ticket leaves the section of the unassigned tickets.",
            "before": binding_push,
            "request": {
                "method": "GET",
                "path": "/levels.mewmew?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.unassigned",
                        "op": "array_excludes_ticket",
                        "value": UNASSIGNED_TICKET,
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.unassigned.the_root_address_answers_404_after_the_binding",
            "case_type": "unassigned",
            "note": "Once the ticket carries a milestone, its canonical address is the milestone "
                    "one, and the root address of it answers a 404.",
            "before": binding_push,
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/!10?format=json",
            },
            "expect": {
                "status": 404,
                "assertions": [
                    {
                        "path": "$.code",
                        "op": "equals",
                        "value": "not_found",
                    },
                ],
            },
        },
        {
            "case_id": "front.levels.unassigned.the_milestone_address_works_after_the_binding",
            "case_type": "unassigned",
            "note": "Once the ticket carries a milestone, the milestone address of it answers the "
                    "page of the ticket.",
            "before": binding_push,
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/unassigned@um1!10?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.target.ticket_id",
                        "op": "equals",
                        "value": UNASSIGNED_TICKET,
                    },
                    {
                        "path": "$.items[0].milestone",
                        "op": "equals",
                        "value": UNASSIGNED_MILESTONE,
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

    # The new cases open the group of the unassigned tickets, right after the cases of the
    # identities, so that the groups of the fixture stay in the order of the reading.
    anchor = "front.levels.identities.the_republished_milestone_carries_no_note_for_the_anonymous_viewer"
    index = next(i for i, case in enumerate(cases) if case["case_id"] == anchor)
    cases[index + 1:index + 1] = new_cases

    TARGET.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"added {len(new_cases)} cases to {TARGET.name}")
    print(f"the fixture holds {len(cases)} cases")
    return 0


if __name__ == "__main__":
    sys.exit(main())
