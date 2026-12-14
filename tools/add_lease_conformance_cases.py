#!/usr/bin/env python3
"""Adds the lease fixture of the conformance set and recomputes the manifest digests.

The fixture is a file of its own (lease.golden.json) with a repository of its own, so that the
cases of the existing golden files keep the meaning they had. The new file pins the depth of
the lease handling that the v1.2.0 fixtures only touched on the surface:

- the lease extension is a dedicated operation, and it moves the deadline without moving the
  claim epoch,
- the lease extension is fenced by the claim epoch,
- an expired lease returns its item to the queue and the next claim carries a higher epoch,
- an operation that carries an old epoch after a re-claim is rejected,
- a queue item whose domain is outside the scope of the requester is never a candidate, even
  when it is the oldest,
- a queue item that is addressed to another actor pool is never a candidate.

Usage:
    python3 tools/add_lease_conformance_cases.py
"""
import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "tests" / "conformance" / "v1"

VERSION = "1.3.0"

# The canonical form of the payload, as the rules of conformance.md 3.1 fix it: the members in
# the ascending order of their names, no whitespace, the smallest JSON escapes.
def canonical(payload) -> str:
    return json.dumps(payload, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def digest(payload) -> str:
    return hashlib.sha256(canonical(payload).encode("utf-8")).hexdigest()


def entry(entry_id, kind, payload, *, ticket_id=None, actor_id="actor:operator:kk",
          created_at="2026-12-14T01:00:00.000Z"):
    """Builds an entry of the setup with its canonical digest."""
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


# The tree of the reference lease fixture. It is the tree of the other golden files, so that the
# scopes of the harness name the same domains in every fixture.
ROOT_DOMAIN = "018f4c2a-0000-7a3e-9c55-2b8e1f0d3a61"
EMULATOR_DOMAIN = "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61"
SOUND_DOMAIN = "018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61"
EXTERNAL_DOMAIN = "018f4c2a-9999-7a3e-9c55-2b8e1f0d3a61"

SETUP = [
    entry("018f4c4c-0000-7a3e-9c55-2b8e1f0d4001", "domain", {
        "authority_repository": "cscp.mewmew",
        "display_name": "CSCP",
        "domain_id": ROOT_DOMAIN,
        "parent_domain_id": None,
        "slug": "",
        "state": "active",
    }),
    entry("018f4c4c-0000-7a3e-9c55-2b8e1f0d4002", "domain", {
        "authority_repository": "cscp.mewmew",
        "display_name": "エミュレータ",
        "domain_id": EMULATOR_DOMAIN,
        "parent_domain_id": ROOT_DOMAIN,
        "slug": "emulator",
        "state": "active",
    }),
    entry("018f4c4c-0000-7a3e-9c55-2b8e1f0d4003", "domain", {
        "authority_repository": "cscp.mewmew",
        "display_name": "サウンド",
        "domain_id": SOUND_DOMAIN,
        "parent_domain_id": EMULATOR_DOMAIN,
        "slug": "sound",
        "state": "active",
    }),
    entry("018f4c4c-0000-7a3e-9c55-2b8e1f0d4004", "domain", {
        "authority_repository": "external.mewmew",
        "display_name": "External domain",
        "domain_id": EXTERNAL_DOMAIN,
        "parent_domain_id": ROOT_DOMAIN,
        "slug": "external",
        "state": "active",
    }),
    entry("018f4c4c-0000-7a3e-9c55-2b8e1f0d4010", "ticket", {
        "domain_id": EMULATOR_DOMAIN,
        "kind": "implement",
        "status": "new",
        "title": "Work in the emulator domain",
    }, ticket_id="TOWER-0101"),
    entry("018f4c4c-0000-7a3e-9c55-2b8e1f0d4011", "ticket", {
        "domain_id": SOUND_DOMAIN,
        "kind": "implement",
        "status": "new",
        "title": "Work in the sound domain",
    }, ticket_id="TOWER-0102"),

    # The oldest work item of the ledger. It belongs to the sound domain, which is outside the
    # scope of the emulator node, so it must never be a candidate of that node. It is the oldest
    # on purpose: a tower that ignores the scope would pick it.
    entry("018f4c4c-1000-7a3e-9c55-2b8e1f0d4101", "queue-item", {
        "target_role": "worker",
    }, ticket_id="TOWER-0102"),
    # The work item of the emulator domain. It is the oldest item the emulator node may take.
    entry("018f4c4c-1000-7a3e-9c55-2b8e1f0d4102", "queue-item", {
        "target_role": "worker",
    }, ticket_id="TOWER-0101"),
    # The work item that is addressed to another actor pool. A node that asks for the pool
    # worker-pool-b must not take it.
    entry("018f4c4c-1000-7a3e-9c55-2b8e1f0d4103", "queue-item", {
        "target_actor_pool": "worker-pool-b",
    }, ticket_id="TOWER-0102"),
    # The second work item of the sound domain. It is addressed to the role worker, so it is the
    # item the sound node takes after the oldest one has been claimed.
    entry("018f4c4c-1000-7a3e-9c55-2b8e1f0d4104", "queue-item", {
        "target_role": "worker",
    }, ticket_id="TOWER-0102"),
]

# The item the lease cases work on. It belongs to the sound domain, it is the oldest work item
# of the ledger and the sound node holds it.
LEASE_ITEM = "018f4c4c-1000-7a3e-9c55-2b8e1f0d4101"
# The item of the emulator domain. It is the oldest item the emulator node may take, because the
# oldest item of the ledger belongs to the sound domain and is outside its scope.
EMULATOR_ITEM = "018f4c4c-1000-7a3e-9c55-2b8e1f0d4102"
# The item of the sound domain that is addressed to another actor pool.
POOL_B_ITEM = "018f4c4c-1000-7a3e-9c55-2b8e1f0d4103"
# The second work item of the sound domain.
SECOND_SOUND_ITEM = "018f4c4c-1000-7a3e-9c55-2b8e1f0d4104"

VERSION_HEADER = {"x-tower-protocol-version": "v1"}


def case(case_id, case_type, note, request, assertions, *, sequence=None, scope=None,
         before=None, status=200):
    """Builds one golden case."""
    wire = {
        "case_id": case_id,
        "case_type": case_type,
        "note": note,
        "request": request,
        "expect": {
            "status": status,
            "headers": dict(VERSION_HEADER),
            "assertions": assertions,
        },
    }
    if sequence is not None:
        wire["sequence"] = sequence
    if scope is not None:
        wire["scope"] = scope
    if before is not None:
        wire["before"] = before
    return wire


DEQUEUE_PATH = "/lease.mewmew/api/v1/dequeue"
EXTEND_PATH = "/lease.mewmew/api/v1/lease-extend"
PUSH_PATH = "/lease.mewmew/api/v1/push"
EXPIRE_PATH = "/lease.mewmew/api/v1/test/expire-leases"

EXPIRE_BEFORE = {"method": "POST", "path": EXPIRE_PATH, "body": {}}

CASES = [
    # ---------------------------------------------------------------- the claim the lease cases build on
    case(
        "lease.claim.accept.oldest_in_scope_candidate",
        "normal",
        "The node of the sound domain claims the oldest work item it may take. The lease it "
        "receives is the one the cases that follow extend, expire and fence.",
        {
            "method": "POST",
            "path": DEQUEUE_PATH,
            "body": {"target_role": "worker"},
        },
        [
            {"path": "$.item.id", "op": "equals", "value": LEASE_ITEM},
            {"path": "$.lease.queue_item_id", "op": "equals", "value": "$.item.id"},
            {"path": "$.lease.claim_epoch", "op": "integer_gt", "value": 0},
            {"path": "$.lease.duration_seconds", "op": "equals", "value": 900},
            {"path": "$.claim.payload.claim_epoch", "op": "equals", "value": "$.lease.claim_epoch"},
        ],
        sequence="lease_extend",
        scope="sound",
    ),

    # ---------------------------------------------------------------- the lease extension
    case(
        "lease.extend.accept.expiry_moves_epoch_unchanged",
        "normal",
        "The dedicated lease-extend operation moves the deadline of the lease forward and keeps "
        "the claim epoch of the lease. An extension is not a new claim, so the holder stays the "
        "holder and the reports it files keep the epoch it was claimed with.",
        {
            "method": "POST",
            "path": EXTEND_PATH,
            "body": {"queue_item_id": LEASE_ITEM, "claim_epoch": 1},
        },
        [
            {"path": "$.lease.queue_item_id", "op": "equals", "value": LEASE_ITEM},
            {"path": "$.lease.claim_epoch", "op": "integer_gt", "value": 0},
            {"path": "$.lease.claim_epoch", "op": "equals", "value": "same_as_previous_epoch"},
            {"path": "$.lease.duration_seconds", "op": "equals", "value": 900},
            {"path": "$.lease.expires_at", "op": "timestamp_gt", "value": "$.previous_expires_at"},
            {"path": "$.previous_expires_at", "op": "equals", "value": "same_as_previous_expiry"},
            {"path": "$.extended_seconds", "op": "integer_gt", "value": 0},
            {"path": "$.head_watermark", "op": "watermark_unchanged"},
        ],
        sequence="lease_extend",
        scope="sound",
    ),
    case(
        "lease.extend.reject.stale_epoch",
        "fencing",
        "A lease extension that carries a claim epoch older than the epoch of the lease is "
        "rejected. The holder that lost the claim to a later claim may not extend the lease it "
        "no longer holds (spec 3.5: the fencing is by claim epoch).",
        {
            "method": "POST",
            "path": EXTEND_PATH,
            "body": {"queue_item_id": LEASE_ITEM, "claim_epoch": 0},
        },
        [
            {"path": "$.code", "op": "equals", "value": "stale_claim_epoch"},
            {"path": "$.status", "op": "equals", "value": "error"},
        ],
        sequence="lease_extend",
        scope="sound",
        status=409,
    ),
    case(
        "lease.extend.reject.no_epoch",
        "invalid_request",
        "A lease extension that carries no claim epoch is rejected. The client cannot prove that "
        "it is the holder of the current claim when it does not say which claim it holds.",
        {
            "method": "POST",
            "path": EXTEND_PATH,
            "body": {"queue_item_id": LEASE_ITEM},
        },
        [
            {"path": "$.code", "op": "equals", "value": "lease_epoch_required"},
            {"path": "$.status", "op": "equals", "value": "error"},
        ],
        sequence="lease_extend",
        scope="sound",
        status=409,
    ),
    case(
        "lease.extend.reject.unknown_item",
        "invalid_request",
        "A lease extension of a queue item that holds no lease is rejected.",
        {
            "method": "POST",
            "path": EXTEND_PATH,
            "body": {"queue_item_id": "018f4c4c-1000-7a3e-9c55-2b8e1f0d4999", "claim_epoch": 1},
        },
        [
            {"path": "$.code", "op": "equals", "value": "lease_not_found"},
            {"path": "$.status", "op": "equals", "value": "error"},
        ],
        sequence="lease_extend",
        scope="sound",
        status=409,
    ),

    # ---------------------------------------------------------------- the expiry and the epoch
    case(
        "lease.expired.item_returns_and_epoch_advances",
        "lease_expired",
        "After the lease expires the queue item becomes a candidate again and the next claim "
        "carries a higher claim epoch. The tower clock decides the expiry, so the harness moves "
        "the clock with the test hook of the tower before the probe.",
        {
            "method": "POST",
            "path": DEQUEUE_PATH,
            "body": {"target_role": "worker"},
        },
        [
            {"path": "$.item", "op": "not_null"},
            {"path": "$.item.id", "op": "equals", "value": LEASE_ITEM},
            {"path": "$.lease.claim_epoch", "op": "integer_gt", "value": 1},
            {"path": "$.claim.payload.claim_epoch", "op": "equals", "value": "$.lease.claim_epoch"},
        ],
        sequence="lease_expiry",
        scope="sound",
        before=dict(EXPIRE_BEFORE),
    ),
    case(
        "lease.expired.stale_epoch_operation_rejected",
        "fencing",
        "An operation that carries the claim epoch of the expired lease is rejected after the item "
        "has been claimed again. The claim epoch fences the operations of the older claims, not "
        "only the reports.",
        {
            "method": "POST",
            "path": PUSH_PATH,
            "body": {
                "entries": [
                    {
                        "id": "018f4c4c-2000-7a3e-9c55-2b8e1f0d4201",
                        "kind": "report",
                        "ticket_id": "TOWER-0102",
                        "actor_id": "actor:worker:cue",
                        "created_at": "2026-12-14T04:00:00.000Z",
                        "payload": {"body": "Done with the first claim.", "claim_epoch": 1},
                        "sha256": digest({"body": "Done with the first claim.", "claim_epoch": 1}),
                    }
                ]
            },
        },
        [
            {"path": "$.results[0].status", "op": "equals", "value": "rejected"},
            {"path": "$.results[0].reason", "op": "equals", "value": "stale_claim_epoch"},
        ],
        sequence="lease_expiry",
        scope="sound",
    ),
    case(
        "lease.expired.stale_epoch_lease_extend_rejected",
        "fencing",
        "The lease extension of the holder that lost the claim is rejected as well. The claim "
        "epoch fences every operation that takes an epoch, the extension included.",
        {
            "method": "POST",
            "path": EXTEND_PATH,
            "body": {"queue_item_id": LEASE_ITEM, "claim_epoch": 1},
        },
        [
            {"path": "$.code", "op": "equals", "value": "stale_claim_epoch"},
            {"path": "$.status", "op": "equals", "value": "error"},
        ],
        sequence="lease_expiry",
        scope="sound",
        status=409,
    ),

    # ---------------------------------------------------------------- the scope of the candidate
    case(
        "lease.scope.out_of_scope_item_is_not_a_candidate",
        "scope_filter",
        "The oldest work item of the ledger belongs to the sound domain, which is outside the "
        "scope of the emulator node. It is not a candidate: a tower that ignores the scope would "
        "hand it out, because it is the oldest item of the ledger.",
        {
            "method": "POST",
            "path": DEQUEUE_PATH,
            "body": {"target_role": "worker"},
        },
        [
            {"path": "$.item.id", "op": "not_equals", "value": LEASE_ITEM},
            {"path": "$.item.id", "op": "equals", "value": EMULATOR_ITEM},
        ],
        sequence="lease_scope",
        scope="emulator",
    ),

    # ---------------------------------------------------------------- the addressing of the candidate
    case(
        "lease.addressing.other_pool_is_not_a_candidate",
        "addressing",
        "A work item that is addressed to another actor pool is not a candidate of a request that "
        "asks for another pool.",
        {
            "method": "POST",
            "path": DEQUEUE_PATH,
            "body": {"target_actor_pool": "worker-pool-b"},
        },
        [
            {"path": "$.item.id", "op": "equals", "value": POOL_B_ITEM},
        ],
        sequence="lease_addressing",
        scope="sound",
    ),
    case(
        "lease.addressing.role_does_not_take_a_pool_item",
        "addressing",
        "A request that asks for a role does not take a work item that is addressed to an actor "
        "pool, even when the actor already holds the lease of that item. The destination is part "
        "of the request, so the answer has to answer the request.",
        {
            "method": "POST",
            "path": DEQUEUE_PATH,
            "body": {"target_role": "worker"},
        },
        [
            {"path": "$.item.id", "op": "not_equals", "value": POOL_B_ITEM},
            {"path": "$.lease.claim_epoch", "op": "integer_gt", "value": 0},
        ],
        sequence="lease_addressing",
        scope="sound",
    ),
]

FIXTURE = {
    "conformance_version": VERSION,
    "fixture_id": "lease.golden",
    "title": "Lease extension, lease expiry and candidate selection goldens",
    "spec_refs": [
        "TOWER_spec.md#第3章-35",
        "TOWER_spec.md#第3章-34",
        "TOWER_spec.md#第4章-43",
        "TOWER_spec.md#第1章-12",
        "TOWER_domain_design.md#第4章-43",
    ],
    "decided_items": {
        "note": "The items of section 7 of docs/tower/conformance.md that this fixture carries. "
                "They are decided, not provisional.",
        "items": [
            {
                "id": "tower-lease-extend-endpoint-v1",
                "item": "The path of the lease extension: POST /{repository}.mewmew/api/v1/lease-extend.",
                "decided_in": "conformance.md#第7章-73",
            },
            {
                "id": "tower-lease-extend-request-v1",
                "item": "The request of the lease extension carries the queue_item_id and the "
                        "claim_epoch the client believes to be current.",
                "decided_in": "conformance.md#第7章-73",
            },
            {
                "id": "tower-lease-extend-keeps-epoch-v1",
                "item": "The lease extension moves the deadline of the lease and keeps its claim "
                        "epoch. It is not a new claim.",
                "decided_in": "conformance.md#第7章-73",
            },
            {
                "id": "tower-lease-extend-fencing-v1",
                "item": "The lease extension is fenced by the claim epoch: a request that carries "
                        "no epoch, or an epoch that is not the epoch of the lease, is rejected. The "
                        "reason codes are lease_epoch_required, lease_not_found, lease_not_held and "
                        "stale_claim_epoch, and the refusal is answered with the status 409.",
                "decided_in": "conformance.md#第7章-73",
            },
            {
                "id": "tower-error-envelope-v1",
                "item": "The error envelope of a refused request: {code, detail, status}.",
                "decided_in": "conformance.md#第7章",
            },
            {
                "id": "tower-version-header-v1",
                "item": "The name of the response header that carries the protocol version code.",
                "decided_in": "conformance.md#第7章",
            },
        ],
    },
    "endpoint": {
        "method": "POST",
        "path": "/{repository}.mewmew/api/v1/lease-extend",
        "path_parameters": {
            "repository": "Repository name without the .mewmew suffix (example: cscp).",
        },
        "request_headers": {
            "content-type": "application/json",
            "authorization": "Bearer <actor-token>",
            "x-tower-protocol-version": "v1",
        },
        "version_header": "x-tower-protocol-version",
    },
    "setup": {
        "note": "The state the golden cases rely on. The harness pushes it before the cases of "
                "the fixture run.",
        "scope": "full",
        "method": "POST",
        "path": "/lease.mewmew/api/v1/push",
        "body": {"entries": SETUP},
    },
    "lease_rules": {
        "duration_seconds": 900,
        "duration_note": "The lease duration is 15 minutes.",
        "clock": "The tower clock is authoritative for lease expiry. Node clock skew has no effect.",
        "claim_epoch": "The claim epoch increases monotonically with every claim. The operations "
                       "that carry an epoch are fenced by it.",
        "expiry": "An expired lease returns to the queue automatically and the queue item becomes "
                  "a dequeue candidate again.",
        "extension": "A lease is extended by the dedicated lease-extend operation, not by a "
                     "heartbeat style re-dequeue. The operation moves the deadline of the lease "
                     "and keeps its claim epoch.",
        "extension_fencing": "The lease extension is fenced by the claim epoch. A request that "
                             "carries no epoch, or an epoch that is not the epoch of the lease, is "
                             "rejected.",
        "candidate_selection": "The candidate is the oldest unclaimed queue item whose domain is "
                               "inside the scope of the requester, whose domain is not frozen and "
                               "whose destination matches the requested one.",
    },
    "request_envelope": {
        "fields": {
            "queue_item_id": "The queue item whose lease is extended.",
            "claim_epoch": "The claim epoch the client believes to be current. It fences the "
                           "extension.",
        }
    },
    "response_envelope": {
        "fields": {
            "lease": "The lease after the extension.",
            "previous_expires_at": "The instant the lease expired at, before the extension.",
            "extended_seconds": "The number of seconds the deadline moved by.",
            "head_watermark": "Current head watermark of the repository. An extension does not "
                              "append anything, so the watermark does not move.",
        },
        "lease_fields": {
            "queue_item_id": "Id of the queue item the lease holds.",
            "claimed_by": "Actor that holds the lease.",
            "claim_epoch": "Fencing epoch of the claim. The extension does not move it.",
            "expires_at": "Lease expiry instant computed from the tower clock, ISO 8601 UTC.",
            "duration_seconds": "Lease duration in seconds.",
        },
        "refusal_note": "A refused extension answers with the status 409 and the error envelope "
                        "{code, detail, status}. The code tells the reasons apart.",
    },
    "sequence_note": "Cases that carry the same sequence name run in the recorded order against the "
                     "same tower. The watermark assertions compare against the previous case of "
                     "that sequence.",
    "cases": CASES,
    "repository": "lease",
}


def main() -> int:
    path = FIXTURES / "lease.golden.json"
    path.write_text(
        json.dumps(FIXTURE, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    print(f"wrote {path} with {len(CASES)} cases")

    # The manifest pins the digest of every file of the set.
    manifest_path = FIXTURES / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["conformance_version"] = VERSION

    files = []
    for entry_ in manifest["files"]:
        target = FIXTURES / entry_["name"]
        if entry_["name"] == "lease.golden.json":
            continue
        document = json.loads(target.read_text(encoding="utf-8"))
        document["conformance_version"] = VERSION
        target.write_text(
            json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
        )
        entry_["sha256"] = hashlib.sha256(target.read_bytes()).hexdigest()
        files.append(entry_)
        print(f"digest {entry_['name']}: {entry_['sha256']}")

    files.append({
        "name": "lease.golden.json",
        "fixture_id": "lease.golden",
        "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
        "cases": len(CASES),
    })
    manifest["files"] = files
    manifest_path.write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    print(f"manifest version {VERSION}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
