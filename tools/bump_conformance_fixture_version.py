#!/usr/bin/env python3
"""Bumps the conformance fixture set to 1.1.1 and records the decided items of section 7.

The change is documentation only: no case and no assertion changes, so the version follows the
PATCH row of the version rules of docs/tower/conformance.md 5.2.
"""
import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "tests" / "conformance" / "v1"
VERSION = "1.1.1"

DECIDED_REF = "conformance.md#第7章"

# The decided items of section 7 and the fixtures that carry them.
DECISIONS = {
    "entries.canonical.json": [
        {
            "id": "tower-canonical-json-v1",
            "item": "The canonical form of the payload of an entry.",
            "decided_in": DECIDED_REF,
        },
    ],
    "push.golden.json": [
        {
            "id": "tower-error-envelope-v1",
            "item": "The error envelope of a refused request: {code, detail, status}.",
            "decided_in": DECIDED_REF,
        },
        {
            "id": "tower-version-header-v1",
            "item": "The name of the response header that carries the protocol version code.",
            "decided_in": DECIDED_REF,
        },
    ],
    "pull.golden.json": [
        {
            "id": "tower-error-envelope-v1",
            "item": "The error envelope of a refused request: {code, detail, status}.",
            "decided_in": DECIDED_REF,
        },
        {
            "id": "tower-version-header-v1",
            "item": "The name of the response header that carries the protocol version code.",
            "decided_in": DECIDED_REF,
        },
    ],
    "queue.golden.json": [
        {
            "id": "tower-queue-endpoint-v1",
            "item": "The path of the queue endpoint: POST /{repository}.mewmew/api/v1/queue.",
            "decided_in": DECIDED_REF,
        },
        {
            "id": "tower-error-envelope-v1",
            "item": "The error envelope of a refused request: {code, detail, status}.",
            "decided_in": DECIDED_REF,
        },
        {
            "id": "tower-version-header-v1",
            "item": "The name of the response header that carries the protocol version code.",
            "decided_in": DECIDED_REF,
        },
    ],
    "dequeue.golden.json": [
        {
            "id": "tower-lease-expiry-hook-v1",
            "item": "The test hook that expires the leases: POST .../api/v1/test/expire-leases.",
            "decided_in": DECIDED_REF,
        },
        {
            "id": "tower-claim-payload-v1",
            "item": "The payload of a claim entry: {claim_epoch, queue_item_id}.",
            "decided_in": DECIDED_REF,
        },
        {
            "id": "tower-error-envelope-v1",
            "item": "The error envelope of a refused request: {code, detail, status}.",
            "decided_in": DECIDED_REF,
        },
        {
            "id": "tower-version-header-v1",
            "item": "The name of the response header that carries the protocol version code.",
            "decided_in": DECIDED_REF,
        },
    ],
    "rules.cases.json": [
        {
            "id": "tower-visibility-probe-v1",
            "item": "The path of the visibility probe: GET /{repository}.mewmew/api/v1/visibility.",
            "decided_in": DECIDED_REF,
        },
    ],
}


def main() -> int:
    manifest_path = FIXTURES / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["conformance_version"] = VERSION

    for name, decisions in DECISIONS.items():
        path = FIXTURES / name
        raw = path.read_text(encoding="utf-8")
        document = json.loads(raw)
        document["conformance_version"] = VERSION
        # The decided items are placed right after the spec_refs, so that a reader sees them
        # before the cases. The key order of the document is preserved otherwise.
        rebuilt = {}
        for key, value in document.items():
            rebuilt[key] = value
            if key == "spec_refs":
                rebuilt["decided_items"] = {
                    "note": "The items of section 7 of docs/tower/conformance.md that this fixture "
                            "carries. They are decided, not provisional.",
                    "items": decisions,
                }
        path.write_text(
            json.dumps(rebuilt, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
        )
        print(f"updated {name}")

    for entry in manifest["files"]:
        path = FIXTURES / entry["name"]
        entry["sha256"] = hashlib.sha256(path.read_bytes()).hexdigest()
        print(f"digest {entry['name']}: {entry['sha256']}")

    manifest_path.write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    print(f"manifest version {VERSION}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
