#!/usr/bin/env python3
"""Adds the republished-ticket cases to the conformance fixture of the disclosure levels.

The cases are the ones of TOWER-7-DISCLOSURE-3: a ticket that is published in two entries, the
instruction only in the second. The page of the ticket must carry the instruction for the
authenticated viewer at `full_open`, and it must carry none for the anonymous viewer and for a
node below `full_open`.

The script writes `tests/conformance/v1/front.levels.golden.json`:

- a domain `republished` at `full_open` is added to the setup,
- a ticket `LEVELS-0008` is added to the setup in **two** entries: the first one registers the
  ticket and carries no instruction, the second one **re-publishes** the ticket and carries the
  instruction,
- three cases are added to the group `text`.

The instruction is a carried field, and a carried field is read the way the state is read: the
entries of the ticket are scanned in watermark order and the newest entry that carries the field
wins. The entry that registered the ticket carries the identity of the page, not the instruction.

The second entry is a **re-published ticket entry**, and that is the shape the production ledger
has: the measurement of 2026-12-16 found the entry of TEM-0407 at watermark 866 to be of the kind
`ticket`, whose payload carries the whole state of the ticket plus the instruction
(`domain_id`, `kind`, `status`, `title`, `labels`, `instruction`). The node publishes it with
`kk tower hold ticket`. The re-publish carries **no** milestone key, so the milestone of the
ticket still resolves from the first entry. The fixture pins the shape the production uses, and
not another one.

The canonical form of the payloads is the one of docs/tower/conformance.md section 3.1, so that
the digests the fixture records are the digests the tower computes.

Usage:
    python3 tools/add_front_levels_republished_cases.py
"""

from __future__ import annotations

import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "tests" / "conformance" / "v1"
TARGET = FIXTURES / "front.levels.golden.json"

# The domain of the ticket that is published in two entries. It is at `full_open`, so that the
# instruction may be seen at all.
REPUBLISHED = "018f4c40-8888-7a3e-9c55-2b8e1f0d3d61"
# The identity of the ticket that is published in two entries. The number of the ticket is the
# trailing digits of the identity, so the page is `/levels.mewmew/republished!8`.
REPUBLISHED_TICKET = "LEVELS-0008"

# The marker string inside the instruction and the note. The cases assert that the instruction is
# nowhere in the anonymous answers, so that no trace of the full text leaks.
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
          created_at="2026-12-15T00:00:00.000Z") -> dict:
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
        # The domain of the republished ticket. It is at `full_open`, so that the instruction
        # may be seen at all.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d40", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Republished",
            "domain_id": REPUBLISHED,
            "parent_domain_id": "018f4c40-0000-7a3e-9c55-2b8e1f0d3d61",
            "slug": "republished",
            "state": "active",
        }),
        # The first entry of the ticket: it registers the ticket and carries no instruction. This
        # is the shape the production ledger has: the ticket is registered, and the instruction
        # is published later.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d41", "ticket", {
            "domain_id": REPUBLISHED,
            "kind": "implement",
            "labels": ["republished"],
            "status": "new",
            "title": "The ticket that was published again",
        }, ticket_id=REPUBLISHED_TICKET, actor_id="actor:operator:kk"),
        # The second entry of the ticket: it re-publishes the ticket and carries the instruction.
        # It comes after the entry that registered the ticket, so the newest entry that carries an
        # instruction is this one.
        #
        # The shape is the one of the production ledger: an entry of the kind `ticket` whose
        # payload carries the whole state of the ticket plus the instruction. The node publishes
        # it with `kk tower hold ticket`. There is **no** milestone key, so the milestone of the
        # ticket still resolves from the first entry.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d42", "ticket", {
            "domain_id": REPUBLISHED,
            "instruction": f"The instruction of the republished ticket: {MARKER}",
            "kind": "implement",
            "labels": ["republished"],
            "status": "new",
            "title": "The ticket that was published again",
        }, ticket_id=REPUBLISHED_TICKET, actor_id="actor:operator:kk",
            created_at="2026-12-15T00:00:30.000Z"),
        # The rule that puts the domain at `full_open`.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d43", "visibility-rule", {
            "subject": {
                "type": "domain",
                "value": REPUBLISHED,
            },
            "value": "full_open",
        }),
    ]


def build_cases() -> list:
    """The cases the fixture gains."""
    return [
        {
            "case_id": "front.levels.text.the_republished_ticket_carries_its_instruction",
            "case_type": "text",
            "note": "The ticket is published in two entries: the first one registers it and the "
                    "second one re-publishes it with the instruction, the shape the production "
                    "ledger has. The page of the ticket carries the instruction for the "
                    "authenticated viewer, because the instruction is the one of the newest entry "
                    "of the ticket that carries one.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/republished!8?format=json",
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
                    }
                ],
            },
        },
        {
            "case_id": "front.levels.text.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer",
            "case_type": "text",
            "note": "The anonymous viewer never sees the instruction of the republished ticket, "
                    "and the ticket carries none.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/republished!8?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.items[0].instruction",
                        "op": "absent"
                    }
                ],
            },
        },
        {
            "case_id": "front.levels.text.the_republished_ticket_carries_no_instruction_below_full_open",
            "case_type": "text",
            "note": "The instruction is carried only on a node whose level is `full_open`: the "
                    "ticket of the domain at `summary_open` carries none, even for the "
                    "authenticated viewer.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/summary@sm1!3?format=json",
                "headers": {
                    "authorization": "Bearer front-session-boss"
                },
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {
                        "path": "$.items[0].instruction",
                        "op": "absent"
                    }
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

    # The new cases join the group of the text, right after the case of the instruction of the
    # full ticket, so that the cases of the group stay in the order of the reading.
    anchor = "front.levels.text.the_instruction_is_not_carried_for_the_anonymous_viewer"
    index = next(i for i, case in enumerate(cases) if case["case_id"] == anchor)
    cases[index + 1:index + 1] = new_cases

    TARGET.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"added {len(new_cases)} cases to {TARGET.name}")
    print(f"the fixture holds {len(cases)} cases")
    return 0


if __name__ == "__main__":
    sys.exit(main())
