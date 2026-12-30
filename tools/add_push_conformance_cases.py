#!/usr/bin/env python3
"""Adds the new Push cases to tests/conformance/v1/push.golden.json (MCT-0020).

The cases pin the depth the TOWER-2-PHP ticket asks for: the expected-version optimistic
concurrency, the sha256 rejection, the idempotent resend of an accepted and of a rejected entry,
the precedence of the inspection order and a mixed batch that carries a state transition.

The script writes the fixture with the same formatting the repository uses (two space indent,
UTF-8, trailing newline) and recomputes the manifest digests afterwards.
"""
import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "tests" / "conformance" / "v1"
PUSH = FIXTURES / "push.golden.json"
VERSION = "1.2.0"

EMULATOR = "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61"
SOUND = "018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61"
EXTERNAL = "018f4c2a-9999-7a3e-9c55-2b8e1f0d3a61"


def canonical(value):
    """The canonical form of the payload (docs/tower/conformance.md 3.1)."""
    if value is None:
        return "null"
    if value is True:
        return "true"
    if value is False:
        return "false"
    if isinstance(value, int):
        return str(value)
    if isinstance(value, str):
        out = '"'
        for character in value:
            if character == '"':
                out += '\\"'
            elif character == '\\':
                out += '\\\\'
            elif character == '\b':
                out += '\\b'
            elif character == '\f':
                out += '\\f'
            elif character == '\n':
                out += '\\n'
            elif character == '\r':
                out += '\\r'
            elif character == '\t':
                out += '\\t'
            elif ord(character) < 0x20:
                out += '\\u' + format(ord(character), '04x')
            else:
                out += character
        return out + '"'
    if isinstance(value, list):
        return '[' + ','.join(canonical(item) for item in value) + ']'
    if isinstance(value, dict):
        return '{' + ','.join(
            canonical(name) + ':' + canonical(value[name]) for name in sorted(value.keys())
        ) + '}'
    raise ValueError(f"unsupported value: {value!r}")


def digest(payload):
    return hashlib.sha256(canonical(payload).encode("utf-8")).hexdigest()


def entry(identifier, kind, payload, ticket=None, actor="actor:auditor:tetra",
          created="2026-12-14T02:00:00.000Z", sha=None):
    wire = {
        "id": identifier,
        "kind": kind,
        "actor_id": actor,
        "created_at": created,
        "payload": payload,
        "sha256": sha if sha is not None else digest(payload),
    }
    if ticket is not None:
        wire["ticket_id"] = ticket
    return wire


def case(case_id, case_type, note, body, assertions, sequence=None, scope=None):
    sample = {
        "case_id": case_id,
        "case_type": case_type,
        "note": note,
        "request": {
            "method": "POST",
            "path": "/push.mewmew/api/v1/push",
            "body": body,
        },
        "expect": {
            "status": 200,
            "headers": {"x-tower-protocol-version": "v1"},
            "assertions": assertions,
        },
    }
    if sequence is not None:
        sample["sequence"] = sequence
    if scope is not None:
        sample["scope"] = scope
    return sample


def equals(path, value):
    return {"path": path, "op": "equals", "value": value}


def present(path):
    return {"path": path, "op": "present"}


def absent(path):
    return {"path": path, "op": "absent"}


def array_length(path, value):
    return {"path": path, "op": "array_length", "value": value}


def watermark_increased():
    return {"path": "$.head_watermark", "op": "watermark_increased"}


def watermark_unchanged():
    return {"path": "$.head_watermark", "op": "watermark_unchanged"}


def watermark_assigned(path):
    return {"path": path, "op": "watermark_assigned"}


def new_cases():
    """The new cases of the TOWER-2-PHP ticket."""
    cases = []

    # --- the optimistic concurrency of the expected version (spec 3.6 and 4.1) ---

    # The ticket TOWER-0001 of the setup has the version 1. A state transition that carries that
    # version is accepted.
    match_payload = {"decision": "accept", "expected_version": 1}
    cases.append(case(
        "push.accept.expected_version_match",
        "expected_version_match",
        "A state transition entry whose expected version is the version the tower holds is "
        "accepted. The tower records the transition and moves the ticket to the next version.",
        {"entries": [entry(
            "018f4c3c-0000-7a3e-9c55-2b8e1f0d3020", "verdict", match_payload, ticket="TOWER-0001")]},
        [
            equals("$.results[0].status", "accepted"),
            equals("$.results[0].id", "018f4c3c-0000-7a3e-9c55-2b8e1f0d3020"),
            equals("$.results[0].sha256", digest(match_payload)),
            watermark_assigned("$.results[0].watermark"),
            watermark_increased(),
        ],
        sequence="push_concurrency",
    ))

    # The ticket moved to the version 2, so a transition that still believes the version is 1 is
    # stale. The tower refuses it explicitly and never overwrites on its own (spec 3.6).
    stale_payload = {"decision": "accept", "expected_version": 1}
    cases.append(case(
        "push.reject.expected_version_stale",
        "expected_version_mismatch",
        "A state transition entry whose expected version is older than the version the tower "
        "holds is rejected with the reason version_mismatch. The tower does not retry and does "
        "not overwrite the state of the ticket.",
        {"entries": [entry(
            "018f4c3c-0000-7a3e-9c55-2b8e1f0d3021", "verdict", stale_payload, ticket="TOWER-0001")]},
        [
            equals("$.results[0].status", "rejected"),
            equals("$.results[0].reason", "version_mismatch"),
            equals("$.results[0].expected_version", 1),
            equals("$.results[0].current_version", 2),
            absent("$.results[0].watermark"),
            watermark_unchanged(),
        ],
        sequence="push_concurrency",
    ))

    # The version the tower reports is the one the client has to carry to proceed.
    fresh_payload = {"decision": "accept", "expected_version": 2}
    cases.append(case(
        "push.accept.expected_version_current",
        "expected_version_match",
        "A state transition entry that carries the version the tower reported is accepted, so "
        "the client can proceed after it has learned the current version.",
        {"entries": [entry(
            "018f4c3c-0000-7a3e-9c55-2b8e1f0d3022", "verdict", fresh_payload, ticket="TOWER-0001")]},
        [
            equals("$.results[0].status", "accepted"),
            equals("$.results[0].sha256", digest(fresh_payload)),
            watermark_assigned("$.results[0].watermark"),
            watermark_increased(),
        ],
        sequence="push_concurrency",
    ))

    # A state transition without an expected version cannot be guarded, so it is refused.
    missing_payload = {"decision": "accept"}
    cases.append(case(
        "push.reject.expected_version_missing",
        "missing_expected_version",
        "A state transition entry that carries no expected version at all is rejected. The "
        "client cannot have seen the current state of the ticket, so the tower does not let the "
        "transition through unguarded.",
        {"entries": [entry(
            "018f4c3c-0000-7a3e-9c55-2b8e1f0d3023", "verdict", missing_payload, ticket="TOWER-0001")]},
        [
            equals("$.results[0].status", "rejected"),
            equals("$.results[0].reason", "missing_expected_version"),
            absent("$.results[0].watermark"),
            watermark_unchanged(),
        ],
        sequence="push_concurrency",
    ))

    # --- the sha256 verification (spec 3.3) ---

    broken_payload = {"display_name": "M7", "domain_id": EMULATOR, "slug": "m7", "title": "M7"}
    cases.append(case(
        "push.reject.hash_mismatch_not_in_scope",
        "hash_mismatch",
        "The declared sha256 does not match the canonical form of the payload. The hash check "
        "comes before the scope check, so the reason is hash_mismatch even though the domain of "
        "the entry is outside the scope of the issuing node as well.",
        {"entries": [entry(
            "018f4c3c-0000-7a3e-9c55-2b8e1f0d3024", "milestone", broken_payload,
            sha="deadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeef")]},
        [
            equals("$.results[0].status", "rejected"),
            equals("$.results[0].reason", "hash_mismatch"),
            present("$.results[0].detail"),
            absent("$.results[0].watermark"),
            watermark_unchanged(),
        ],
        sequence="push_inspection_order",
        scope="sound",
    ))

    # --- the precedence of the scope check over the authority check ---

    # The external domain is outside the scope of the sound node and its authority is another
    # repository. The scope check comes first, so the reason is out_of_scope.
    outside_payload = {"display_name": "M8", "domain_id": EXTERNAL, "slug": "m8", "title": "M8"}
    cases.append(case(
        "push.reject.scope_before_authority",
        "out_of_scope",
        "The domain of the entry is outside the scope of the issuing node and its authority is "
        "another repository as well. The scope check comes before the authority check, so the "
        "reason is out_of_scope.",
        {"entries": [entry(
            "018f4c3c-0000-7a3e-9c55-2b8e1f0d3025", "milestone", outside_payload)]},
        [
            equals("$.results[0].status", "rejected"),
            equals("$.results[0].reason", "out_of_scope"),
            absent("$.results[0].authority_repository"),
            watermark_unchanged(),
        ],
        sequence="push_inspection_order",
        scope="sound",
    ))

    # --- the idempotency of the resend (spec 2.3) ---

    # The accepted entry of the previous sequence is pushed again. It collapses into a duplicate
    # and the watermark of the ledger does not move.
    repeat_payload = {"decision": "accept", "expected_version": 2}
    cases.append(case(
        "push.idempotent.resend_after_acceptance",
        "idempotent_resend",
        "Pushing an entry that the tower has already accepted again collapses it into a "
        "duplicate. The entry is not recorded twice and the watermark of the ledger does not "
        "move.",
        {"entries": [entry(
            "018f4c3c-0000-7a3e-9c55-2b8e1f0d3022", "verdict", repeat_payload, ticket="TOWER-0001")]},
        [
            equals("$.results[0].status", "duplicate"),
            equals("$.results[0].sha256", digest(repeat_payload)),
            present("$.results[0].watermark"),
            watermark_unchanged(),
        ],
        sequence="push_concurrency",
    ))

    # A rejected entry is not recorded, so pushing it again is inspected again and is rejected
    # again with the same reason. The tower keeps no state of the refusal.
    refused_payload = {"decision": "accept", "expected_version": 99}
    refused_entry = entry(
        "018f4c3c-0000-7a3e-9c55-2b8e1f0d3026", "verdict", refused_payload, ticket="TOWER-0001")
    cases.append(case(
        "push.reject.resend_after_refusal",
        "version_mismatch",
        "Pushing an entry that the tower has refused again is inspected again and is refused "
        "again with the same reason. A refused entry is not recorded, so nothing collapses.",
        {"entries": [refused_entry]},
        [
            equals("$.results[0].status", "rejected"),
            equals("$.results[0].reason", "version_mismatch"),
            equals("$.results[0].expected_version", 99),
            present("$.results[0].current_version"),
            watermark_unchanged(),
        ],
        sequence="push_concurrency",
    ))

    # --- a mixed batch that carries a state transition (spec 3.3) ---

    good_payload = {"display_name": "M9", "domain_id": EMULATOR, "slug": "m9", "title": "M9"}
    transition_payload = {"decision": "reject", "expected_version": 99}
    second_payload = {"display_name": "M10", "domain_id": EMULATOR, "slug": "m10", "title": "M10"}
    cases.append(case(
        "push.accept.batch_with_state_transition",
        "mixed_batch",
        "A batch that mixes accepted entries with a state transition that is refused is reported "
        "per entry. The refused entry does not stop the batch and the accepted entries are "
        "recorded.",
        {"entries": [
            entry("018f4c3c-0000-7a3e-9c55-2b8e1f0d3027", "milestone", good_payload),
            entry("018f4c3c-0000-7a3e-9c55-2b8e1f0d3029", "verdict", transition_payload,
                  ticket="TOWER-0001"),
            entry("018f4c3c-0000-7a3e-9c55-2b8e1f0d3028", "milestone", second_payload),
        ]},
        [
            array_length("$.results", 3),
            equals("$.results[0].status", "accepted"),
            equals("$.results[0].id", "018f4c3c-0000-7a3e-9c55-2b8e1f0d3027"),
            equals("$.results[1].status", "rejected"),
            equals("$.results[1].reason", "version_mismatch"),
            equals("$.results[1].expected_version", 99),
            equals("$.results[2].status", "accepted"),
            equals("$.results[2].id", "018f4c3c-0000-7a3e-9c55-2b8e1f0d3028"),
            watermark_increased(),
        ],
        sequence="push_concurrency",
    ))

    # A batch that mixes an accepted entry with an entry whose sha256 is broken is reported per
    # entry as well. The digest of the broken entry is deliberately wrong, so the case carries the
    # case type hash_mismatch, which is the type the consistency check knows about.
    broken_entry_payload = {"display_name": "M11", "domain_id": EMULATOR, "slug": "m11", "title": "M11"}
    cases.append(case(
        "push.accept.batch_with_hash_mismatch",
        "hash_mismatch",
        "A batch that mixes an accepted entry with an entry whose declared sha256 does not match "
        "the canonical form of its payload is reported per entry. The refused entry does not stop "
        "the batch.",
        {"entries": [
            entry("018f4c3c-0000-7a3e-9c55-2b8e1f0d302a", "milestone", broken_entry_payload,
                  sha="deadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeefdeadbeef"),
            entry("018f4c3c-0000-7a3e-9c55-2b8e1f0d302b", "milestone",
                  {"display_name": "M12", "domain_id": EMULATOR, "slug": "m12", "title": "M12"}),
        ]},
        [
            array_length("$.results", 2),
            equals("$.results[0].status", "rejected"),
            equals("$.results[0].reason", "hash_mismatch"),
            equals("$.results[1].status", "accepted"),
            equals("$.results[1].id", "018f4c3c-0000-7a3e-9c55-2b8e1f0d302b"),
            watermark_increased(),
        ],
        sequence="push_concurrency",
    ))

    return cases


def main() -> int:
    document = json.loads(PUSH.read_text(encoding="utf-8"))
    document["conformance_version"] = VERSION

    existing = {sample["case_id"] for sample in document["cases"]}
    added = []
    for sample in new_cases():
        if sample["case_id"] in existing:
            print(f"skip {sample['case_id']} (already present)")
            continue
        added.append(sample["case_id"])
        document["cases"].append(sample)

    # The rejection reasons the tower can report are pinned by the fixture.
    reasons = document["rejection_reasons"]
    reasons["missing_expected_version"] = (
        "A state transition entry carries no expected version, so the optimistic concurrency "
        "cannot guard it.")
    reasons["invalid_entry"] = (
        "The entry itself is malformed: it carries no id, no kind, a kind the tower does not "
        "know, no sha256 or a payload that is not a JSON object.")

    PUSH.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"added {len(added)} cases: {', '.join(added)}")

    manifest_path = FIXTURES / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["conformance_version"] = VERSION
    for item in manifest["files"]:
        path = FIXTURES / item["name"]
        item["sha256"] = hashlib.sha256(path.read_bytes()).hexdigest()
        if item["name"] == "push.golden.json":
            item["cases"] = len(document["cases"])
    manifest_path.write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"manifest version {VERSION}")
    for item in manifest["files"]:
        print(f"digest {item['name']}: {item['sha256']}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
