#!/usr/bin/env python3
"""Builds the front conformance fixture of the tower (TOWER-4-PHP).

The fixture is a file of the conformance set: tests/conformance/v1/front.golden.json. It pins
the URL routing of the front, the public projection and the authenticated full view.

The script writes the fixture and the digest the manifest records. The canonical form of the
payloads is the one of docs/tower/conformance.md section 3.1, so that the digests the fixture
records are the digests the tower computes.

Usage:
    python3 tools/add_front_conformance_cases.py [--out <path>] [--print-only]
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import sys

# The domain tree of the front fixture. The identities follow the shape of the tree of the other
# fixtures, so that the tower recognizes the same shape of the data.
ROOT = "018f4c2a-0000-7a3e-9c55-2b8e1f0d3a61"
EMULATOR = "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61"
SOUND = "018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61"
MOUNTED = "018f4c2a-3333-7a3e-9c55-2b8e1f0d3a61"
FROZEN = "018f4c2a-4444-7a3e-9c55-2b8e1f0d3a61"

REPOSITORY = "front"

# The token of the session of the seeded boss. The conformance harness sends it as the front
# credential of the authenticated cases.
BOSS_CREDENTIAL = "front-session-boss"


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
        "created_at": "2026-12-14T00:00:00.000Z",
        "payload": payload,
        "sha256": digest(payload),
    }
    if ticket_id is not None:
        wire["ticket_id"] = ticket_id
    return wire


def build_setup() -> dict:
    """The state the front cases run against.

    The tree holds the root, the emulator domain, the sound domain under it, a mounted domain
    and a frozen domain. The milestones are m6 under the emulator and m18 under the sound
    domain, so that the routing cases can show that a milestone resolves as the last segment
    only.

    The tickets cover the four levels of the specificity ladder of the visibility rules:

    - FRONT-0001 is published by a rule of its own ticket,
    - FRONT-0002 is published by a rule of its label,
    - FRONT-0003 is published by a rule of its milestone,
    - FRONT-0004 is published by a rule of its domain,
    - FRONT-0005 has no rule at all, so the default of the repository keeps it private,
    - FRONT-0006 carries two rules of its own ticket: the older one says `private` and the
      newer one says `public`. Two rules of the same subject are a setting change, not a
      conflict, so the newest rule wins and the ticket is published.
    """
    entries = [
        entry("018f4c2d-0000-7a3e-9c55-2b8e1f0d3001", "domain", {
            "authority_repository": "cscp.mewmew",
            "display_name": "CSCP",
            "domain_id": ROOT,
            "parent_domain_id": None,
            "slug": "",
            "state": "active",
        }),
        entry("018f4c2d-0000-7a3e-9c55-2b8e1f0d3002", "domain", {
            "authority_repository": "cscp.mewmew",
            "display_name": "エミュレータ",
            "domain_id": EMULATOR,
            "parent_domain_id": ROOT,
            "slug": "emulator",
            "state": "active",
        }),
        entry("018f4c2d-0000-7a3e-9c55-2b8e1f0d3003", "domain", {
            "authority_repository": "cscp.mewmew",
            "display_name": "サウンド",
            "domain_id": SOUND,
            "parent_domain_id": EMULATOR,
            "slug": "sound",
            "state": "active",
        }),
        entry("018f4c2d-0000-7a3e-9c55-2b8e1f0d3004", "domain", {
            "authority_repository": "sound.mewmew",
            "display_name": "Sound (split repository)",
            "domain_id": MOUNTED,
            "parent_domain_id": ROOT,
            "slug": "split-sound",
            "state": "mounted",
        }),
        entry("018f4c2d-0000-7a3e-9c55-2b8e1f0d3005", "domain", {
            "authority_repository": "cscp.mewmew",
            "display_name": "Frozen domain",
            "domain_id": FROZEN,
            "parent_domain_id": EMULATOR,
            "slug": "frozen",
            "state": "frozen",
        }),
        entry("018f4c2d-0000-7a3e-9c55-2b8e1f0d3006", "milestone", {
            "display_name": "M6",
            "domain_id": EMULATOR,
            "slug": "m6",
            "title": "M6",
        }, actor_id="actor:auditor:tetra"),
        entry("018f4c2d-0000-7a3e-9c55-2b8e1f0d3007", "milestone", {
            "display_name": "M18",
            "domain_id": SOUND,
            "slug": "m18",
            "title": "M18",
        }, actor_id="actor:auditor:tetra"),
        entry("018f4c2d-0000-7a3e-9c55-2b8e1f0d3008", "milestone", {
            "display_name": "M19 (no rule)",
            "domain_id": EMULATOR,
            "slug": "m19",
            "title": "M19 (no rule)",
        }, actor_id="actor:auditor:tetra"),
    ]

    tickets = [
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3010", "FRONT-0001", EMULATOR, "m6", ["feature-a"],
         "Published by the rule of its own ticket"),
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3011", "FRONT-0002", EMULATOR, "m6", ["feature-b"],
         "Published by the rule of its label"),
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3012", "FRONT-0003", EMULATOR, "m6", ["feature-c"],
         "Published by the rule of its milestone"),
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3013", "FRONT-0004", SOUND, "m18", ["feature-d"],
         "Published by the rule of its domain"),
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3014", "FRONT-0005", EMULATOR, "m19", ["feature-e"],
         "Published by no rule at all, so the default of the repository keeps it private"),
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3015", "FRONT-0006", EMULATOR, "m6", ["feature-f"],
         "Two rules of its own ticket set it twice, so the newest rule wins and it is published"),
    ]
    for index, (entry_id, ticket_id, domain_id, milestone, labels, title) in enumerate(tickets):
        entries.append(entry(entry_id, "ticket", {
            "domain_id": domain_id,
            "kind": "implement",
            "labels": labels,
            "milestone": milestone,
            "status": "new",
            "title": title,
        }, ticket_id=ticket_id, actor_id="actor:operator:kk"))

    # The visibility rules. Only the boss and the top audit may set them (spec 4.2 and 9.3), so
    # every rule carries the actor of the boss.
    rules = [
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3020", {"type": "ticket", "value": "FRONT-0001"}, "public"),
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3021", {"type": "label", "value": "feature-b"}, "public"),
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3022", {"type": "milestone", "value": "m6"}, "public"),
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3023", {"type": "domain", "value": SOUND}, "public"),
        # The re-setting: two rules of the same ticket set it twice. The older one says
        # `private` and the newer one says `public`, so the newest rule wins and FRONT-0006 is
        # part of the unauthenticated view.
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3024", {"type": "ticket", "value": "FRONT-0006"}, "private"),
        ("018f4c2d-0000-7a3e-9c55-2b8e1f0d3025", {"type": "ticket", "value": "FRONT-0006"}, "public"),
    ]
    for entry_id, subject, value in rules:
        entries.append(entry(entry_id, "visibility-rule", {
            "subject": subject,
            "value": value,
        }))

    return {
        "note": "The state the front cases run against. The harness pushes the setup entries "
                "before the probes. The entries are the domain tree, the milestones, the tickets "
                "and the visibility rules the cases refer to. The setup is pushed by the boss, "
                "because only the boss and the top audit may set the visibility (spec 4.2).",
        "scope": "boss",
        "method": "POST",
        "path": f"/{REPOSITORY}.mewmew/api/v1/push",
        "body": {"entries": entries},
    }


def case(case_id, case_type, note, path, assertions, status=200, credential=None, headers=None):
    """A case of the front fixture."""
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


def build_cases() -> list:
    """The cases of the front fixture.

    The cases are in four groups:

    - routing: the resolution of a path into a target,
    - projection: the public view and the rules that cut it,
    - visibility: the specificity ladder of the rules,
    - authentication: the full view of the authenticated front.
    """
    cases = []

    # --- routing ---------------------------------------------------------------------

    cases.append(case(
        "front.routing.repository_top",
        "routing",
        "The path of the repository alone is the top of the repository.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.target.kind", "op": "equals", "value": "repository"},
            {"path": "$.target.path", "op": "equals", "value": ""},
            {"path": "$.complete", "op": "equals", "value": "false"},
        ],
    ))

    cases.append(case(
        "front.routing.domain",
        "routing",
        "One segment below the repository is a domain of the tree.",
        f"/{REPOSITORY}.mewmew/emulator?format=json",
        [
            {"path": "$.target.kind", "op": "equals", "value": "domain"},
            {"path": "$.target.path", "op": "equals", "value": "emulator"},
            {"path": "$.target.domain_id", "op": "equals", "value": EMULATOR},
        ],
    ))

    cases.append(case(
        "front.routing.greedy_domain_resolution",
        "routing",
        "The tree is walked greedily. The sound domain is a child of the emulator domain, so the "
        "path with both segments names the sound domain and not a milestone of the emulator.",
        f"/{REPOSITORY}.mewmew/emulator/sound?format=json",
        [
            {"path": "$.target.kind", "op": "equals", "value": "domain"},
            {"path": "$.target.path", "op": "equals", "value": "emulator/sound"},
            {"path": "$.target.domain_id", "op": "equals", "value": SOUND},
        ],
    ))

    cases.append(case(
        "front.routing.milestone_is_the_final_segment",
        "routing",
        "A milestone resolves as the last segment of the path.",
        f"/{REPOSITORY}.mewmew/emulator/m6?format=json",
        [
            {"path": "$.target.kind", "op": "equals", "value": "milestone"},
            {"path": "$.target.path", "op": "equals", "value": "emulator/m6"},
            {"path": "$.target.milestone", "op": "equals", "value": "m6"},
            {"path": "$.target.domain_id", "op": "equals", "value": EMULATOR},
        ],
    ))

    cases.append(case(
        "front.routing.milestone_of_a_subdomain",
        "routing",
        "A milestone of a subdomain resolves as the last segment of the path of the subdomain.",
        f"/{REPOSITORY}.mewmew/emulator/sound/m18?format=json",
        [
            {"path": "$.target.kind", "op": "equals", "value": "milestone"},
            {"path": "$.target.path", "op": "equals", "value": "emulator/sound/m18"},
            {"path": "$.target.milestone", "op": "equals", "value": "m18"},
            {"path": "$.target.domain_id", "op": "equals", "value": SOUND},
        ],
    ))

    cases.append(case(
        "front.routing.unknown_segment_is_not_found",
        "routing",
        "A segment that names neither a child domain nor a milestone addresses nothing.",
        f"/{REPOSITORY}.mewmew/emulator/nosuchthing?format=json",
        [
            {"path": "$.code", "op": "equals", "value": "not_found"},
            {"path": "$.status", "op": "equals", "value": "error"},
        ],
        status=404,
    ))

    cases.append(case(
        "front.routing.milestone_is_not_a_parent",
        "routing",
        "A milestone is only the last segment. A path that continues below a milestone addresses "
        "nothing, because nothing hangs below a milestone.",
        f"/{REPOSITORY}.mewmew/emulator/m6/anything?format=json",
        [
            {"path": "$.code", "op": "equals", "value": "not_found"},
        ],
        status=404,
    ))

    cases.append(case(
        "front.routing.api_is_not_a_domain",
        "routing",
        "The api segment is reserved. It is the API entry and not a domain of the tree, so the "
        "front does not answer it. The API answers it, and the API asks for a token.",
        f"/{REPOSITORY}.mewmew/api/v1/pull?since=0",
        [
            {"path": "$.code", "op": "equals", "value": "unauthorized"},
        ],
        status=401,
        credential="invalid-token",
    ))

    # --- projection ------------------------------------------------------------------

    cases.append(case(
        "front.projection.default_is_private",
        "projection",
        "The default of the repository is private. A ticket no rule names does not appear in the "
        "unauthenticated view.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.items", "op": "array_excludes_ticket", "value": "FRONT-0005"},
            {"path": "$.complete", "op": "equals", "value": "false"},
        ],
    ))

    cases.append(case(
        "front.projection.ticket_level_publishes",
        "projection",
        "A rule of an individual ticket publishes that ticket in the unauthenticated view.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.items", "op": "array_contains_ticket", "value": "FRONT-0001"},
        ],
    ))

    cases.append(case(
        "front.projection.label_level_publishes",
        "projection",
        "A rule of a label publishes the ticket that carries the label.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.items", "op": "array_contains_ticket", "value": "FRONT-0002"},
        ],
    ))

    cases.append(case(
        "front.projection.milestone_level_publishes",
        "projection",
        "A rule of a milestone publishes the ticket that belongs to the milestone.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.items", "op": "array_contains_ticket", "value": "FRONT-0003"},
        ],
    ))

    cases.append(case(
        "front.projection.domain_level_publishes",
        "projection",
        "A rule of a domain publishes the ticket that belongs to the domain.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.items", "op": "array_contains_ticket", "value": "FRONT-0004"},
        ],
    ))

    cases.append(case(
        "front.projection.newest_rule_wins",
        "projection",
        "Two rules of the same subject are a setting change, not a conflict: the newest rule "
        "wins. FRONT-0006 carries an older `private` rule and a newer `public` rule of its own "
        "ticket, so it appears in the unauthenticated view.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.items", "op": "array_contains_ticket", "value": "FRONT-0006"},
        ],
    ))

    cases.append(case(
        "front.projection.domain_view_holds_the_tree",
        "projection",
        "The view of a domain holds the nodes of the tree below it that the rules publish. The "
        "sound domain is published by the rule of its domain, and the emulator domain is not "
        "published at all, because no rule names it and no rule names its ancestors.",
        f"/{REPOSITORY}.mewmew/emulator?format=json",
        [
            {"path": "$.domains", "op": "array_contains_slug", "value": "sound"},
            {"path": "$.domains", "op": "array_excludes_slug", "value": "emulator"},
            {"path": "$.domains", "op": "array_excludes_slug", "value": "split-sound"},
        ],
    ))

    cases.append(case(
        "front.projection.repository_view_holds_the_published_tree",
        "projection",
        "The view of the repository holds the nodes of the tree that the rules publish. Only the "
        "sound domain is published, because only it has a rule of its own.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.domains", "op": "array_contains_slug", "value": "sound"},
            {"path": "$.domains", "op": "array_excludes_slug", "value": "emulator"},
            {"path": "$.domains", "op": "array_excludes_slug", "value": "split-sound"},
        ],
    ))

    cases.append(case(
        "front.projection.milestone_view_holds_the_milestone",
        "projection",
        "The view of a milestone holds the milestones of the milestone only.",
        f"/{REPOSITORY}.mewmew/emulator/m6?format=json",
        [
            {"path": "$.milestones", "op": "array_contains_slug", "value": "m6"},
            {"path": "$.milestones", "op": "array_excludes_slug", "value": "m18"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "FRONT-0001"},
            {"path": "$.items", "op": "array_excludes_ticket", "value": "FRONT-0004"},
        ],
    ))

    # --- mount -----------------------------------------------------------------------

    cases.append(case(
        "front.mount.shows_the_reference_only",
        "mount",
        "A domain that was delegated to another repository keeps a mount reference. The "
        "authenticated front shows the reference to the destination of the transfer and does not "
        "follow the mount: the destination holds its own content.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.domains", "op": "array_contains_slug", "value": "split-sound"},
            {"path": "$.domains[3].mount_repository", "op": "equals", "value": "sound.mewmew"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    # --- authentication ---------------------------------------------------------------

    cases.append(case(
        "front.authentication.full_view",
        "authentication",
        "The authenticated front shows the full view. The ticket the default keeps private is "
        "part of it.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.complete", "op": "equals", "value": "true"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "FRONT-0005"},
            {"path": "$.items", "op": "array_contains_ticket", "value": "FRONT-0006"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.authentication.full_view_of_a_domain",
        "authentication",
        "The authenticated front shows the full view of a domain too.",
        f"/{REPOSITORY}.mewmew/emulator?format=json",
        [
            {"path": "$.complete", "op": "equals", "value": "true"},
            {"path": "$.domains", "op": "array_contains_slug", "value": "frozen"},
        ],
        credential=BOSS_CREDENTIAL,
    ))

    cases.append(case(
        "front.authentication.anonymous_is_the_public_view",
        "authentication",
        "A request without a credential is the public view, whatever else it carries.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.complete", "op": "equals", "value": "false"},
            {"path": "$.items", "op": "array_excludes_ticket", "value": "FRONT-0005"},
        ],
    ))

    cases.append(case(
        "front.authentication.an_unknown_credential_is_the_public_view",
        "authentication",
        "A credential that the provider does not know is the public view. The front never shows "
        "the full view to a credential it could not resolve.",
        f"/{REPOSITORY}.mewmew?format=json",
        [
            {"path": "$.complete", "op": "equals", "value": "false"},
            {"path": "$.items", "op": "array_excludes_ticket", "value": "FRONT-0005"},
        ],
        credential="no-such-session",
    ))

    return cases


def build_fixture() -> dict:
    """The whole fixture file."""
    return {
        "conformance_version": "1.6.0",
        "fixture_id": "front.golden",
        "title": "Front routing, projection and authentication goldens",
        "spec_refs": [
            "TOWER_spec.md#第9章-91",
            "TOWER_spec.md#第9章-92",
            "TOWER_spec.md#第9章-93",
            "TOWER_spec.md#第5章-55",
            "TOWER_domain_design.md#第3章-32",
            "TOWER_domain_design.md#第5章",
        ],
        "decided_items": {
            "note": "The items of section 7 of docs/tower/conformance.md that this fixture "
                    "carries. They are decided, not provisional.",
            "items": [
                {
                    "id": "tower-front-projection-endpoint-v1",
                    "item": "The endpoint of the projection: GET /{repository}.mewmew/{path}. The "
                            "answer is the JSON document when the query carries format=json, and "
                            "the HTML document otherwise.",
                    "decided_in": "conformance.md#第7章-74",
                },
                {
                    "id": "tower-front-sign-in-endpoint-v1",
                    "item": "The endpoint of the sign in of a human front user: "
                            "POST {repository}.mewmew/sign-in. The answer carries the token of "
                            "the session.",
                    "decided_in": "conformance.md#第7章-74",
                },
                {
                    "id": "tower-front-credential-v1",
                    "item": "The credential of the front is the token of the session of the "
                            "authentication provider. It travels in the authorization header, and "
                            "the front uses the public view when the provider cannot resolve it.",
                    "decided_in": "conformance.md#第7章-74",
                },
                {
                    "id": "tower-visibility-permission-v1",
                    "item": "Only the boss and the top audit may set the visibility. A visibility "
                            "rule entry of another actor is rejected with the reason "
                            "permission_denied.",
                    "decided_in": "conformance.md#第7章-74",
                },
            ],
        },
        "purpose": "The routing of the URLs of the front, the public projection and the "
                   "authenticated full view. The security condition of the front is that nothing "
                   "private may appear in the unauthenticated view, at any level of the "
                   "specificity ladder.",
        "repository": REPOSITORY,
        "setup": build_setup(),
        "cases": build_cases(),
        "visibility_order": [
            "ticket",
            "label",
            "milestone",
            "domain",
            "repository_default",
        ],
        "visibility_order_note": "The first matching level wins. Several rules for the same "
                                 "subject at the winning level are a setting change, not a "
                                 "conflict: the newest rule wins. The repository default is "
                                 "private.",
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
        "tests", "conformance", "v1", "front.golden.json",
    )
    with open(out, "w", encoding="utf-8") as handle:
        handle.write(text)
    print(f"wrote {out}")
    print(f"cases: {len(fixture['cases'])}")
    print(f"sha256: {hashlib.sha256(text.encode('utf-8')).hexdigest()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
