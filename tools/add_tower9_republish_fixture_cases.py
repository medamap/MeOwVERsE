#!/usr/bin/env python3
"""Adds the cases of TOWER-9-REPUBLISH to the conformance fixtures.

The change is the fixture set 1.7.0:

- `push.golden.json` gains the group `push_content_idempotency` (9 cases) in the **new** sequence
  `push_content_idempotency`. The existing cases and the existing sequences are left as they are,
  byte for byte. The group fixes:

  - the **content idempotency**: a re-publish of the same kind, the same identity key and the same
    content hash is answered with `duplicate`, carries the id of the matching entry in
    `duplicate_of`, carries the watermark of that entry and does not move the head watermark,
  - the **changed content**: the same identity key with another content hash is a new entry
    (accepted), because the ledger is append only,
  - the **identity key**: another ticket id with the same payload is not a duplicate,
  - the **inspection order**: the identity comparison comes after the sha256 comparison and after
    the scope check, so a scope that is out of the scope of the node is answered `out_of_scope` and
    a digest that does not match the payload is answered `hash_mismatch` — never `duplicate`.

- `front.levels.golden.json` gains the group `deleted` (9 cases) and the **new** domain `deleted`
  in its setup. The existing domains, the existing entries and the existing cases are left as they
  are. The group fixes:

  - a milestone whose payload carries `deleted: true` is hidden: no card, no ticket of it in the
    lists, no count in the aggregates, and its page and the pages of its tickets answer a 404,
  - the deletion is **reversible**: a later entry that says `deleted: false` **explicitly** brings
    everything back,
  - a milestone whose payload carries no `deleted` key is not deleted (backward compatibility),
  - the deletion hides the tickets from the **authenticated** viewer too: `deleted` is a system of
    its own, not a cut of the visibility.

- `entries.canonical.json` gains the canonical sample `entry.milestone.deleted`: a milestone whose
  payload carries `deleted: true`. The rules of the canonical form are not changed, so the existing
  32 samples are left as they are.

The canonical form of the payloads is the one of docs/tower/conformance.md section 3.1, so that the
digests the fixtures record are the digests the tower computes.

Usage:
    python3 tools/add_tower9_republish_fixture_cases.py
"""

from __future__ import annotations

import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "tests" / "conformance" / "v1"

# The domain the cases of the content idempotency run against: the emulator domain of the setup of
# the fixture. It is in the scope of the full scope token and it is not frozen.
EMULATOR = "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61"

# The identity of the ticket the cases of the content idempotency publish.
TICKET = "PUSH-CI-0001"
# The identity of the ticket that carries the same payload under another identity key.
OTHER_TICKET = "PUSH-CI-0002"

# The slug of the milestone the content idempotency publishes twice.
MILESTONE = "m20"
# The slug of the milestone that carries the same payload under another identity key.
OTHER_MILESTONE = "m21"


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


def ticket_payload(title: str) -> dict:
    """The payload of a ticket of the content idempotency."""
    return {
        "domain_id": EMULATOR,
        "kind": "implement",
        "status": "new",
        "title": title,
    }


def milestone_payload(slug: str) -> dict:
    """The payload of a milestone of the content idempotency."""
    return {
        "display_name": slug.upper(),
        "domain_id": EMULATOR,
        "slug": slug,
        "title": slug.upper(),
    }


def wire(entry_id: str, kind: str, payload: dict, sha256: str | None = None,
         ticket_id: str | None = None, actor_id: str = "actor:operator:kk",
         created_at: str = "2026-12-16T00:00:00.000Z") -> dict:
    """An entry of a request of the fixture, with the digest of its payload."""
    entry = {
        "id": entry_id,
        "kind": kind,
        "actor_id": actor_id,
        "created_at": created_at,
        "payload": payload,
        "sha256": sha256 if sha256 is not None else digest(payload),
    }
    if ticket_id is not None:
        entry["ticket_id"] = ticket_id
    return entry


# The payload of the ticket of the cases of the content idempotency. The cases publish it as it
# is, and they publish it again with another title, so that the content hash differs.
BASE_TITLE = "The ticket of the content idempotency"
CHANGED_TITLE = "The ticket of the content idempotency, changed"
CHANGED_TWICE_TITLE = "The ticket of the content idempotency, changed twice"
HASH_TITLE = "The ticket of the content idempotency, changed for the hash"

BASE = ticket_payload(BASE_TITLE)
CHANGED = ticket_payload(CHANGED_TITLE)
CHANGED_TWICE = ticket_payload(CHANGED_TWICE_TITLE)
HASH = ticket_payload(HASH_TITLE)


def push_cases() -> list:
    """The cases the fixture of the push gains."""
    return [
        {
            "case_id": "push.content_idempotency.the_same_ticket_content_is_taken_once",
            "case_type": "content_idempotency",
            "sequence": "push_content_idempotency",
            "note": "The ticket is published once. The entry is accepted and receives a "
                    "watermark: the ledger holds it as the current state of its identity.",
            "request": {
                "method": "POST",
                "path": "/push.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e01", "ticket", BASE,
                             ticket_id=TICKET),
                    ],
                },
            },
            "expect": {
                "status": 200,
                "headers": {
                    "x-tower-protocol-version": "v1",
                },
                "assertions": [
                    {"path": "$.results[0].status", "op": "equals", "value": "accepted"},
                    {"path": "$.results[0].watermark", "op": "watermark_assigned"},
                    {"path": "$.head_watermark", "op": "integer_gt", "value": 0},
                    {"path": "$.results", "op": "array_length", "value": 1},
                ],
            },
        },
        {
            "case_id": "push.content_idempotency.the_same_ticket_content_again_is_a_duplicate",
            "case_type": "content_idempotency",
            "sequence": "push_content_idempotency",
            "note": "The same content is published again under another entry id. The tower "
                    "recognises the identity and the content, so it does not make a second entry: "
                    "the answer is `duplicate`, it names the entry that carries the content, and "
                    "the head watermark does not move.",
            "request": {
                "method": "POST",
                "path": "/push.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e02", "ticket", BASE,
                             ticket_id=TICKET, created_at="2026-12-16T00:01:00.000Z"),
                    ],
                },
            },
            "expect": {
                "status": 200,
                "headers": {
                    "x-tower-protocol-version": "v1",
                },
                "assertions": [
                    {"path": "$.results[0].status", "op": "equals", "value": "duplicate"},
                    {"path": "$.results[0].duplicate_of",
                     "op": "equals", "value": "018f4c42-0000-7a3e-9c55-2b8e1f0d3e01"},
                    {"path": "$.results[0].watermark", "op": "equals", "value": "previous_head"},
                    {"path": "$.results[0].sha256", "op": "equals", "value": digest(BASE)},
                    {"path": "$.head_watermark", "op": "watermark_unchanged"},
                    {"path": "$.results", "op": "array_length", "value": 1},
                ],
            },
        },
        {
            "case_id": "push.content_idempotency.the_same_milestone_content_again_is_a_duplicate",
            "case_type": "content_idempotency",
            "sequence": "push_content_idempotency",
            "note": "The same milestone content is published twice in one batch. The first entry "
                    "is accepted, the second one is the same content under the same identity key, "
                    "so it is a duplicate that names the entry of the first one and carries its "
                    "watermark.",
            "request": {
                "method": "POST",
                "path": "/push.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e03", "milestone",
                             milestone_payload(MILESTONE), actor_id="actor:auditor:tetra"),
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e04", "milestone",
                             milestone_payload(MILESTONE), actor_id="actor:auditor:tetra",
                             created_at="2026-12-16T00:02:00.000Z"),
                    ],
                },
            },
            "expect": {
                "status": 200,
                "headers": {
                    "x-tower-protocol-version": "v1",
                },
                "assertions": [
                    {"path": "$.results", "op": "array_length", "value": 2},
                    {"path": "$.results[0].status", "op": "equals", "value": "accepted"},
                    {"path": "$.results[0].watermark", "op": "watermark_assigned"},
                    {"path": "$.results[1].status", "op": "equals", "value": "duplicate"},
                    {"path": "$.results[1].duplicate_of", "op": "equals", "value": "$.results[0].id"},
                    {"path": "$.results[1].watermark", "op": "equals", "value": "$.results[0].watermark"},
                    {"path": "$.head_watermark", "op": "watermark_increased"},
                ],
            },
        },
        {
            "case_id": "push.content_idempotency.a_changed_ticket_content_is_accepted_as_history",
            "case_type": "content_idempotency",
            "sequence": "push_content_idempotency",
            "note": "The same identity is published with another content. The content hash "
                    "differs, so this is not a duplicate: the entry is accepted and the ledger "
                    "keeps it as the history of the identity.",
            "request": {
                "method": "POST",
                "path": "/push.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e05", "ticket", CHANGED,
                             ticket_id=TICKET, created_at="2026-12-16T00:03:00.000Z"),
                    ],
                },
            },
            "expect": {
                "status": 200,
                "headers": {
                    "x-tower-protocol-version": "v1",
                },
                "assertions": [
                    {"path": "$.results[0].status", "op": "equals", "value": "accepted"},
                    {"path": "$.results[0].watermark", "op": "watermark_assigned"},
                    {"path": "$.head_watermark", "op": "watermark_increased"},
                    {"path": "$.results", "op": "array_length", "value": 1},
                ],
            },
        },
        {
            "case_id": "push.content_idempotency.a_changed_ticket_content_keeps_the_identity_once",
            "case_type": "content_idempotency",
            "sequence": "push_content_idempotency",
            "note": "The identity is published a third time with another content. The entry is "
                    "accepted again: the ledger keeps the history, and the front counts the "
                    "identity once (the front fixes the counting in its own group).",
            "request": {
                "method": "POST",
                "path": "/push.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e06", "ticket", CHANGED_TWICE,
                             ticket_id=TICKET, created_at="2026-12-16T00:04:00.000Z"),
                    ],
                },
            },
            "expect": {
                "status": 200,
                "headers": {
                    "x-tower-protocol-version": "v1",
                },
                "assertions": [
                    {"path": "$.results[0].status", "op": "equals", "value": "accepted"},
                    {"path": "$.results[0].watermark", "op": "watermark_assigned"},
                    {"path": "$.head_watermark", "op": "watermark_increased"},
                    {"path": "$.results", "op": "array_length", "value": 1},
                ],
            },
        },
        {
            "case_id": "push.content_idempotency.a_different_ticket_with_the_same_payload_is_accepted",
            "case_type": "content_idempotency",
            "sequence": "push_content_idempotency",
            "note": "Another ticket carries the same payload. The content hash is the same, but "
                    "the identity key is not, so this is not a duplicate: two tickets with the "
                    "same title are two tickets.",
            "request": {
                "method": "POST",
                "path": "/push.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e07", "ticket", BASE,
                             ticket_id=OTHER_TICKET, created_at="2026-12-16T00:05:00.000Z"),
                    ],
                },
            },
            "expect": {
                "status": 200,
                "headers": {
                    "x-tower-protocol-version": "v1",
                },
                "assertions": [
                    {"path": "$.results[0].status", "op": "equals", "value": "accepted"},
                    {"path": "$.results[0].sha256", "op": "equals", "value": digest(BASE)},
                    {"path": "$.results[0].watermark", "op": "watermark_assigned"},
                    {"path": "$.head_watermark", "op": "watermark_increased"},
                    {"path": "$.results", "op": "array_length", "value": 1},
                ],
            },
        },
        {
            "case_id": "push.content_idempotency.a_different_milestone_slug_with_the_same_payload_is_accepted",
            "case_type": "content_idempotency",
            "sequence": "push_content_idempotency",
            "note": "Another milestone carries the same payload beside another slug. The identity "
                    "key of a milestone is the pair of its domain id and its slug, so this is "
                    "not a duplicate either.",
            "request": {
                "method": "POST",
                "path": "/push.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e08", "milestone",
                             milestone_payload(OTHER_MILESTONE), actor_id="actor:auditor:tetra",
                             created_at="2026-12-16T00:06:00.000Z"),
                    ],
                },
            },
            "expect": {
                "status": 200,
                "headers": {
                    "x-tower-protocol-version": "v1",
                },
                "assertions": [
                    {"path": "$.results[0].status", "op": "equals", "value": "accepted"},
                    {"path": "$.results[0].watermark", "op": "watermark_assigned"},
                    {"path": "$.head_watermark", "op": "watermark_increased"},
                    {"path": "$.results", "op": "array_length", "value": 1},
                ],
            },
        },
        {
            "case_id": "push.content_idempotency.the_content_idempotency_is_checked_after_the_scope",
            "case_type": "content_idempotency",
            "sequence": "push_content_idempotency",
            "scope": "sound",
            "note": "The content is the content of the first case, but the domain of the entry is "
                    "outside the scope of the issuing node. The scope check comes before the "
                    "comparison of the identities, so the answer is `out_of_scope` and not "
                    "`duplicate`: the tower does not tell that an entry of this content exists.",
            "request": {
                "method": "POST",
                "path": "/push.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e09", "ticket", BASE,
                             ticket_id=TICKET, actor_id="actor:worker:mc",
                             created_at="2026-12-16T00:07:00.000Z"),
                    ],
                },
            },
            "expect": {
                "status": 200,
                "headers": {
                    "x-tower-protocol-version": "v1",
                },
                "assertions": [
                    {"path": "$.results[0].status", "op": "equals", "value": "rejected"},
                    {"path": "$.results[0].reason", "op": "equals", "value": "out_of_scope"},
                    {"path": "$.results[0].duplicate_of", "op": "absent"},
                    {"path": "$.results[0].watermark", "op": "absent"},
                    {"path": "$.head_watermark", "op": "watermark_unchanged"},
                ],
            },
        },
        {
            "case_id": "push.content_idempotency.the_content_idempotency_is_checked_after_the_hash",
            "case_type": "hash_mismatch",
            "sequence": "push_content_idempotency",
            "note": "The declared sha256 is the digest of the content of the first case, but the "
                    "payload is another one. The comparison of the sha256 comes before the "
                    "comparison of the identities, so the answer is `hash_mismatch` and not "
                    "`duplicate`: the tower does not judge the content of an entry whose digest "
                    "it has not verified.",
            "request": {
                "method": "POST",
                "path": "/push.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        wire("018f4c42-0000-7a3e-9c55-2b8e1f0d3e0a", "ticket", HASH,
                             sha256=digest(BASE), ticket_id=TICKET,
                             created_at="2026-12-16T00:08:00.000Z"),
                    ],
                },
            },
            "expect": {
                "status": 200,
                "headers": {
                    "x-tower-protocol-version": "v1",
                },
                "assertions": [
                    {"path": "$.results[0].status", "op": "equals", "value": "rejected"},
                    {"path": "$.results[0].reason", "op": "equals", "value": "hash_mismatch"},
                    {"path": "$.results[0].duplicate_of", "op": "absent"},
                    {"path": "$.results[0].watermark", "op": "absent"},
                    {"path": "$.head_watermark", "op": "watermark_unchanged"},
                ],
            },
        },
    ]


# The domain the cases of the deleted milestones run against. It is at `full_open`, so that the
# lists and the aggregates are there to be counted.
DELETED_DOMAIN = "018f4c40-cccc-7a3e-9c55-2b8e1f0d3d61"
# The slug of the milestone that is deleted.
DELETED_MILESTONE = "dm1"
# The slug of the milestone that carries no mark of the deletion.
PLAIN_MILESTONE = "dm2"
# The identity of the ticket that belongs to the deleted milestone.
DELETED_TICKET = "LEVELS-0011"
# The identity of the ticket that belongs to the milestone that is not deleted.
PLAIN_TICKET = "LEVELS-0012"


def levels_setup_entries() -> list:
    """The entries the setup of the fixture of the levels gains."""
    def entry(entry_id: str, kind: str, payload: dict, ticket_id: str | None = None,
              actor_id: str = "actor:boss", created_at: str = "2026-12-16T00:00:00.000Z") -> dict:
        wire_entry = {
            "id": entry_id,
            "kind": kind,
            "actor_id": actor_id,
            "created_at": created_at,
            "payload": payload,
            "sha256": digest(payload),
        }
        if ticket_id is not None:
            wire_entry["ticket_id"] = ticket_id
        return wire_entry

    return [
        # The domain the cases of the deleted milestones run against.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d70", "domain", {
            "authority_repository": "levels.mewmew",
            "display_name": "Deleted",
            "domain_id": DELETED_DOMAIN,
            "parent_domain_id": "018f4c40-0000-7a3e-9c55-2b8e1f0d3d61",
            "slug": "deleted",
            "state": "active",
        }),
        # The milestone that is deleted: its payload carries the mark.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d71", "milestone", {
            "deleted": True,
            "display_name": "Deleted milestone",
            "domain_id": DELETED_DOMAIN,
            "slug": DELETED_MILESTONE,
            "title": "Deleted milestone",
        }, actor_id="actor:auditor:tetra"),
        # The milestone that is not deleted: its payload carries no mark at all, which is the
        # backward compatible form.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d72", "milestone", {
            "display_name": "Plain milestone",
            "domain_id": DELETED_DOMAIN,
            "slug": PLAIN_MILESTONE,
            "title": "Plain milestone",
        }, actor_id="actor:auditor:tetra"),
        # The ticket of the deleted milestone.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d73", "ticket", {
            "domain_id": DELETED_DOMAIN,
            "kind": "implement",
            "labels": ["deleted"],
            "milestone": DELETED_MILESTONE,
            "status": "new",
            "title": "The ticket of the deleted milestone",
        }, ticket_id=DELETED_TICKET, actor_id="actor:operator:kk"),
        # The ticket of the milestone that is not deleted.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d74", "ticket", {
            "domain_id": DELETED_DOMAIN,
            "kind": "implement",
            "labels": ["deleted"],
            "milestone": PLAIN_MILESTONE,
            "status": "new",
            "title": "The ticket of the plain milestone",
        }, ticket_id=PLAIN_TICKET, actor_id="actor:operator:kk"),
        # The rule that puts the domain at `full_open`.
        entry("018f4c41-0000-7a3e-9c55-2b8e1f0d3d75", "visibility-rule", {
            "subject": {
                "type": "domain",
                "value": DELETED_DOMAIN,
            },
            "value": "full_open",
        }),
    ]


def levels_cases() -> list:
    """The cases the fixture of the levels gains."""
    domain_path = "/levels.mewmew/deleted?format=json"

    return [
        {
            "case_id": "front.levels.deleted.the_deleted_milestone_is_not_listed",
            "case_type": "deleted",
            "note": "The milestone whose payload carries `deleted: true` has no card: the page "
                    "of the domain lists the milestone that is not deleted only.",
            "request": {
                "method": "GET",
                "path": domain_path,
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {"path": "$.milestones", "op": "array_excludes_slug", "value": DELETED_MILESTONE},
                    {"path": "$.milestones", "op": "array_contains_slug", "value": PLAIN_MILESTONE},
                    {"path": "$.milestones", "op": "array_length", "value": 1},
                ],
            },
        },
        {
            "case_id": "front.levels.deleted.the_tickets_of_the_deleted_milestone_are_not_listed",
            "case_type": "deleted",
            "note": "The ticket of the deleted milestone is not in the list of the tickets of "
                    "the domain: a milestone that is deleted hides the tickets below it too.",
            "request": {
                "method": "GET",
                "path": domain_path,
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {"path": "$.items", "op": "array_excludes_ticket", "value": DELETED_TICKET},
                    {"path": "$.items", "op": "array_contains_ticket", "value": PLAIN_TICKET},
                    {"path": "$.items", "op": "array_length", "value": 1},
                ],
            },
        },
        {
            "case_id": "front.levels.deleted.the_tickets_of_the_deleted_milestone_are_not_counted",
            "case_type": "deleted",
            "note": "The aggregates of the domain count the ticket of the deleted milestone not: "
                    "the vitals follow the identities that are shown.",
            "request": {
                "method": "GET",
                "path": domain_path,
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {"path": "$.totals.total", "op": "equals", "value": "1"},
                    {"path": "$.totals.completed", "op": "equals", "value": "0"},
                    {"path": "$.totals.cancelled", "op": "equals", "value": "0"},
                ],
            },
        },
        {
            "case_id": "front.levels.deleted.the_ticket_page_is_not_found",
            "case_type": "deleted",
            "note": "The page of the ticket of the deleted milestone answers a 404: the tower "
                    "does not tell that the ticket exists.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/deleted!11?format=json",
            },
            "expect": {
                "status": 404,
                "assertions": [
                    {"path": "$.code", "op": "equals", "value": "not_found"},
                ],
            },
        },
        {
            "case_id": "front.levels.deleted.the_deleted_milestone_page_is_not_found",
            "case_type": "deleted",
            "note": "The page of the deleted milestone answers a 404 as well: a node that the "
                    "rules do not publish is answered the same way.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/deleted@dm1?format=json",
            },
            "expect": {
                "status": 404,
                "assertions": [
                    {"path": "$.code", "op": "equals", "value": "not_found"},
                ],
            },
        },
        {
            "case_id": "front.levels.deleted.the_undeleted_milestone_is_listed",
            "case_type": "deleted",
            "note": "The milestone that is not deleted is listed as it is: its card is there, "
                    "its ticket is in the list and the ticket is counted in the aggregates. The "
                    "deletion of the other milestone does not touch it.",
            "request": {
                "method": "GET",
                "path": domain_path,
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {"path": "$.milestones", "op": "array_contains_slug", "value": PLAIN_MILESTONE},
                    {"path": "$.items", "op": "array_contains_ticket", "value": PLAIN_TICKET},
                    {"path": "$.totals.total", "op": "equals", "value": "1"},
                ],
            },
        },
        {
            "case_id": "front.levels.deleted.the_deletion_is_reversible",
            "case_type": "deleted",
            "note": "The milestone is published again with `deleted: false` **explicitly**. The "
                    "state of the deletion is the state of the newest entry that carries the "
                    "mark, so everything comes back: the card, the ticket in the list, the count "
                    "and the page. Publishing the milestone again **without** the mark would not "
                    "bring it back: an entry that omits a field does not erase it.",
            "before": {
                "method": "POST",
                "path": "/levels.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        {
                            "id": "018f4c41-0000-7a3e-9c55-2b8e1f0d3d76",
                            "kind": "milestone",
                            "actor_id": "actor:auditor:tetra",
                            "created_at": "2026-12-16T00:01:00.000Z",
                            "payload": {
                                "deleted": False,
                                "display_name": "Deleted milestone",
                                "domain_id": DELETED_DOMAIN,
                                "slug": DELETED_MILESTONE,
                                "title": "Deleted milestone",
                            },
                            "sha256": digest({
                                "deleted": False,
                                "display_name": "Deleted milestone",
                                "domain_id": DELETED_DOMAIN,
                                "slug": DELETED_MILESTONE,
                                "title": "Deleted milestone",
                            }),
                        },
                    ],
                },
            },
            "request": {
                "method": "GET",
                "path": domain_path,
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {"path": "$.milestones", "op": "array_contains_slug", "value": DELETED_MILESTONE},
                    {"path": "$.items", "op": "array_contains_ticket", "value": DELETED_TICKET},
                    {"path": "$.totals.total", "op": "equals", "value": "2"},
                ],
            },
        },
        {
            "case_id": "front.levels.deleted.a_milestone_without_the_mark_is_not_deleted",
            "case_type": "deleted",
            "note": "A milestone whose payload carries no mark of the deletion is not deleted: "
                    "the absence of the mark is the absence of the deletion (backward "
                    "compatibility). Its page answers.",
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/deleted@dm2?format=json",
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {"path": "$.target.kind", "op": "equals", "value": "milestone"},
                    {"path": "$.milestones", "op": "array_contains_slug", "value": PLAIN_MILESTONE},
                ],
            },
        },
        {
            "case_id": "front.levels.deleted.the_deletion_hides_the_tickets_for_the_authenticated_viewer_too",
            "case_type": "deleted",
            "note": "The deletion hides the tickets from the authenticated viewer too: the "
                    "deletion is a system of its own and not a cut of the visibility. The "
                    "milestone is marked as deleted again first, so that the case observes a "
                    "deleted milestone.",
            "before": {
                "method": "POST",
                "path": "/levels.mewmew/api/v1/push",
                "body": {
                    "entries": [
                        {
                            "id": "018f4c41-0000-7a3e-9c55-2b8e1f0d3d77",
                            "kind": "milestone",
                            "actor_id": "actor:auditor:tetra",
                            "created_at": "2026-12-16T00:02:00.000Z",
                            "payload": {
                                "deleted": True,
                                "display_name": "Deleted milestone",
                                "domain_id": DELETED_DOMAIN,
                                "slug": DELETED_MILESTONE,
                                "title": "Deleted milestone, marked again",
                            },
                            "sha256": digest({
                                "deleted": True,
                                "display_name": "Deleted milestone",
                                "domain_id": DELETED_DOMAIN,
                                "slug": DELETED_MILESTONE,
                                "title": "Deleted milestone, marked again",
                            }),
                        },
                    ],
                },
            },
            "request": {
                "method": "GET",
                "path": "/levels.mewmew/deleted?format=json",
                "headers": {
                    "authorization": "Bearer front-session-boss",
                },
            },
            "expect": {
                "status": 200,
                "assertions": [
                    {"path": "$.milestones", "op": "array_excludes_slug", "value": DELETED_MILESTONE},
                    {"path": "$.items", "op": "array_excludes_ticket", "value": DELETED_TICKET},
                ],
            },
        },
    ]


def canonical_case() -> dict:
    """The canonical sample the fixture of the canonical forms gains."""
    payload = {
        "deleted": True,
        "display_name": "M8",
        "domain_id": "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61",
        "slug": "m8",
        "title": "M8",
    }
    return {
        "case_id": "entry.milestone.deleted",
        "case_type": "representative",
        "kind": "milestone",
        "note": "A milestone that carries the mark of the deletion. The mark is a member of the "
                "payload of the milestone, like every other member: it takes its place in the "
                "canonical form by the name.",
        "entry": {
            "id": "018f4c2a-6d1b-7a3e-9c55-2b8e1f0d3a83",
            "kind": "milestone",
            "actor_id": "actor:auditor:tetra",
            "created_at": "2026-12-14T00:00:32.000Z",
            "payload": payload,
        },
        "canonical_payload": canonical(payload),
        "sha256": digest(payload),
    }


def add_push_cases() -> None:
    """Adds the group of the content idempotency to the fixture of the push."""
    path = FIXTURES / "push.golden.json"
    document = json.loads(path.read_text(encoding="utf-8"))

    cases = document["cases"]
    known = {case["case_id"] for case in cases}
    new_cases = push_cases()
    for case in new_cases:
        if case["case_id"] in known:
            print(f"the fixture already holds the case {case['case_id']}", file=sys.stderr)
            return

    # The group opens at the end of the fixture: the cases of a sequence run in the recorded order
    # against the same tower, so the new sequence must not be mixed into the old ones.
    cases.extend(new_cases)
    path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"added {len(new_cases)} cases to push.golden.json")
    print(f"the fixture holds {len(cases)} cases")


def add_levels_cases() -> None:
    """Adds the group of the deleted milestones to the fixture of the levels."""
    path = FIXTURES / "front.levels.golden.json"
    document = json.loads(path.read_text(encoding="utf-8"))

    setup_entries = document["setup"]["body"]["entries"]
    known_ids = {item["id"] for item in setup_entries}
    new_entries = levels_setup_entries()
    for item in new_entries:
        if item["id"] in known_ids:
            print(f"the setup already holds the entry {item['id']}", file=sys.stderr)
            return
    setup_entries.extend(new_entries)

    cases = document["cases"]
    known = {case["case_id"] for case in cases}
    new_cases = levels_cases()
    for case in new_cases:
        if case["case_id"] in known:
            print(f"the fixture already holds the case {case['case_id']}", file=sys.stderr)
            return

    # The group opens at the end of the fixture: the cases of the group observe the state the
    # cases before them left behind, so the group must not be mixed into the older ones.
    cases.extend(new_cases)
    path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"added {len(new_cases)} cases to front.levels.golden.json")
    print(f"the fixture holds {len(cases)} cases")


def add_canonical_case() -> None:
    """Adds the sample of the mark of the deletion to the fixture of the canonical forms."""
    path = FIXTURES / "entries.canonical.json"
    document = json.loads(path.read_text(encoding="utf-8"))

    cases = document["cases"]
    known = {case["case_id"] for case in cases}
    sample = canonical_case()
    if sample["case_id"] in known:
        print(f"the fixture already holds the case {sample['case_id']}", file=sys.stderr)
        return
    cases.append(sample)
    path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"added {len(cases)} cases to entries.canonical.json")


def fix_setup_collision() -> None:
    """Corrects the collision of the setup of the push with the content idempotency.

    The setup of `push.golden.json` registers the ticket `TOWER-0001` with the **same** payload
    that the case `push.accept.batch_mixed` publishes. Under the content idempotency that case
    would answer `duplicate` instead of `accepted`, so its meaning would change.

    The design assumed that no existing case hits the new check (design chapter 3.2), and that
    assumption is false for this one case. The fixture is the ruler, so the ruler is corrected
    here: the entry of the setup keeps the ticket and gets another title, so that the case
    publishes a content of its own and keeps its meaning. **The case itself is not touched.**
    """
    path = FIXTURES / "push.golden.json"
    document = json.loads(path.read_text(encoding="utf-8"))

    entries = document["setup"]["body"]["entries"]
    registration = next(
        (item for item in entries
         if item.get("ticket_id") == "TOWER-0001" and item["kind"] == "ticket"),
        None)
    if registration is None:
        print("the setup holds no ticket TOWER-0001", file=sys.stderr)
        return

    payload = dict(registration["payload"])
    payload["title"] = "Implement the pull endpoint (registered)"
    registration["payload"] = payload
    registration["sha256"] = digest(payload)

    path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("the registration of TOWER-0001 in the setup of push.golden.json was corrected")


def document_push_envelope() -> None:
    """Documents the content idempotency in the envelope of the fixture of the push.

    The response of a duplicate of the content carries the member `duplicate_of`, and the order
    of the inspection carries the content idempotency between the authority check and the name
    conflict. Neither of them is a case, so no case of the fixture changes.
    """
    path = FIXTURES / "push.golden.json"
    document = json.loads(path.read_text(encoding="utf-8"))

    fields = document["response_envelope"]["result_fields"]
    if "duplicate_of" not in fields:
        fields["duplicate_of"] = ("Id of the entry that carries the same content. Present when "
                                  "the status is duplicate and the duplicate is the content "
                                  "idempotency; the duplicate of the id carries none.")

    order = document["inspection_order"]
    if "content idempotency (kind, identity key and content hash)" not in order:
        order.insert(order.index("authority check") + 1,
                     "content idempotency (kind, identity key and content hash)")
    document["inspection_order_note"] = (
        "The tower inspects in this order (spec 3.3 with the scope and authority checks "
        "inserted by domain design 4.2, and the content idempotency of spec 2.3 between the "
        "authority check and the name conflict). An entry that fails an earlier check is not "
        "evaluated by later checks, and the reported reason is the first failing check. The "
        "content idempotency comes after the checks that do not leak: the tower does not tell "
        "an issuer that an entry of this content exists when the issuer may not know of it.")

    path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("the envelope of push.golden.json was documented")


def main() -> int:
    add_push_cases()
    add_levels_cases()
    add_canonical_case()
    fix_setup_collision()
    document_push_envelope()
    return 0


if __name__ == "__main__":
    sys.exit(main())
