#!/usr/bin/env python3
"""Bumps the conformance fixture set to a version and recomputes the manifest digests.

The change is a version bump only: the cases and the assertions of the files are left as they
are, so the version follows the version rules of docs/tower/conformance.md 5.2.

Usage:
    python3 tools/bump_conformance_fixture_version.py [version]

The version defaults to the one the script was written for. The decided items of section 7 are
written into every file that carries them, so that the ID of a decided item and the file that
carries it stay in step.
"""
import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "tests" / "conformance" / "v1"
VERSION = "1.8.3"

DECIDED_REF = "conformance.md#第7章"

# The four items of the disclosure stages (TOWER-11-DISCLOSURE-STAGES, fixture 1.8.0). They are
# carried by the two front fixtures both.
STAGE_ITEMS = [
    {
        "id": "tower-front-anonymous-vitals-cap-v1",
        "item": "The cap of the anonymous viewer is `full_closed`: the anonymous projection carries "
                "the vitals only (`totals.total`, `totals.completed`, `totals.cancelled` and "
                "`totals.clear_rate`), `domains`, `milestones` and `items` are empty, and "
                "`totals.by_status`, `totals.by_milestone` and `totals.by_domain` are not carried. "
                "The rule of the node does not lift the cap: a node whose rule is `full_open` is "
                "not seen by the anonymous viewer beyond the vitals.",
        "decided_in": "conformance.md#第7章-714",
    },
    {
        "id": "tower-front-clear-rate-v1",
        "item": "The clear rate is the completed count divided by the total count minus the "
                "cancelled count (the definition of the house). Its type is a real number between "
                "0 and 1, it is not rounded, and it is 0 when the denominator is 0. The percentage "
                "of the HTML is the existing one: `floor(completed * 100 / (total - cancelled))`.",
        "decided_in": "conformance.md#第7章-714",
    },
    {
        "id": "tower-front-account-stage-v1",
        "item": "The stage is an attribute of the front account (the column `stage` of "
                "`front_accounts`). Its values are '1' (the default, the same as `NULL`), '2' and "
                "'3'. The cap of the stage 2 is `progress_open`, the cap of the stage 3 is "
                "`full_open`, and the cap of the stage 1 is `full_closed` (the vitals, like the "
                "anonymous viewer). The cap is composed with the level of the rule and the more "
                "closed side wins. `private` is not exceeded by the stage 3. The authenticated "
                "account without a stage is the stage 1.",
        "decided_in": "conformance.md#第7章-714",
    },
    {
        "id": "tower-front-stage-role-exclusion-v1",
        "item": "The roles of the administrators (`boss` and `top-auditor`) are outside the stages. "
                "A stage is not a permission but an attribute of the way of seeing. Only an "
                "administrator may change a stage (the member `stage` of `POST /api/v1/users` and "
                "the member `stage` of `PATCH /api/v1/users/{user_name}`). A stage the tower does "
                "not know is refused with the status 400 and the reason `invalid_stage`.",
        "decided_in": "conformance.md#第7章-714",
    },
]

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
        {
            "id": "tower-ticket-version-v1",
            "item": "The version of a ticket: it starts at 1 and moves forward by one for every "
                    "state transition the tower accepts.",
            "decided_in": "conformance.md#第7章-72",
        },
        {
            "id": "tower-expected-version-required-v1",
            "item": "A state transition entry must carry an expected version. An entry that does "
                    "not is rejected with the reason missing_expected_version.",
            "decided_in": "conformance.md#第7章-72",
        },
        {
            "id": "tower-invalid-entry-v1",
            "item": "A malformed entry is rejected per entry with the reason invalid_entry. It "
                    "does not fail the whole batch.",
            "decided_in": "conformance.md#第7章-72",
        },
        {
            "id": "tower-push-content-idempotency-v1",
            "item": "The content idempotency: a re-publish of the same kind, the same identity "
                    "key and the same content hash (the sha256 of the canonical form of the "
                    "payload) makes no new entry. The answer is `status: \"duplicate\"`, it "
                    "carries the watermark of the entry that carries the content, and it carries "
                    "the id of that entry in `duplicate_of`. The head watermark does not move. "
                    "The duplicate of the id carries no `duplicate_of`: the presence of the "
                    "member tells the two duplicates apart.",
            "decided_in": "conformance.md#第7章-712",
        },
        {
            "id": "tower-push-identity-key-v1",
            "item": "The identity key is defined per kind: a milestone is its domain id and its "
                    "slug, a ticket is its ticket id, and a domain is the domain id of its "
                    "payload. The keys of a milestone and of a ticket are the identities the "
                    "front counts with (TOWER-7-DISCLOSURE-4).",
            "decided_in": "conformance.md#第7章-712",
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
    "lease.golden.json": [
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
            "item": "The lease extension is fenced by the claim epoch: a request that carries no "
                    "epoch, or an epoch that is not the epoch of the lease, is rejected. The reason "
                    "codes are lease_epoch_required, lease_not_found, lease_not_held and "
                    "stale_claim_epoch, and the refusal is answered with the status 409.",
            "decided_in": "conformance.md#第7章-73",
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
    "front.golden.json": [
        {
            "id": "tower-front-projection-endpoint-v1",
            "item": "The endpoint of the projection: GET /{repository}.mewmew/{path}. The answer "
                    "is the JSON document when the query carries format=json, and the HTML "
                    "document otherwise.",
            "decided_in": "conformance.md#第7章-74",
        },
        {
            "id": "tower-front-sign-in-endpoint-v1",
            "item": "The endpoint of the sign in of a human front user: POST "
                    "{repository}.mewmew/sign-in. The answer carries the token of the session.",
            "decided_in": "conformance.md#第7章-74",
        },
        {
            "id": "tower-front-credential-v1",
            "item": "The credential of the front is the token of the session of the authentication "
                    "provider. It travels in the authorization header, and the front uses the "
                    "public view when the provider cannot resolve it.",
            "decided_in": "conformance.md#第7章-74",
        },
        {
            "id": "tower-visibility-permission-v1",
            "item": "Only the boss and the top audit may set the visibility. A visibility rule "
                    "entry of another actor is rejected with the reason permission_denied.",
            "decided_in": "conformance.md#第7章-74",
        },
        {
            "id": "tower-bootstrap-registration-v1",
            "item": "The endpoint of the registration of the first administrator: POST "
                    "{repository}.mewmew/api/v1/bootstrap/register. The request carries the "
                    "bootstrap credential as the members `bootstrap_user` and "
                    "`bootstrap_password`, beside the members `user_name`, `password` and the "
                    "optional `display_name` of the administrator to register. The answer carries "
                    "the identity, the role and the token of the session that was opened. The "
                    "reason codes are `bootstrap_unavailable` (the credential does not match, the "
                    "configuration file is missing or it is turned off) and `administrator_exists` "
                    "(an administrator is in the tower already).",
            "decided_in": "conformance.md#第7章-711",
        },
        {
            "id": "tower-user-registration-v1",
            "item": "The endpoint of the registration of a user: POST "
                    "{repository}.mewmew/api/v1/users. The request carries the members "
                    "`user_name` and `password`, and optionally `display_name`, `role` and "
                    "`domain_ids`. The role is one of `delegate-owner` (the default), `auditor`, "
                    "`operator`, `worker`, `viewer` and `top-auditor`; the `boss` role is not one "
                    "of them, because a registration never makes an administrator. The answer "
                    "carries the identity, the role and the display name of the user, and no "
                    "session token: the user signs in on its own. The reason codes are "
                    "`user_name_taken` (the user name is taken already), `invalid_role` (the "
                    "role is one the tower does not know) and `permission_denied` (the "
                    "credential went through, but the caller is not an administrator). The other "
                    "operations of the users are GET /api/v1/users (the list), "
                    "GET /api/v1/users/{user_name} (the detail), PATCH /api/v1/users/{user_name} "
                    "(the change) and DELETE /api/v1/users/{user_name} (the deletion). The reason "
                    "codes of the deletion are `self_delete_forbidden` (a user may not delete "
                    "itself) and `last_administrator` (the last administrator is never deleted). "
                    "The answer of the list and of the detail carries no hash of a password and "
                    "no session.",
            "decided_in": "conformance.md#第7章-713",
        },
        {
            "id": "tower-actor-namespace-v1",
            "item": "The identity of an actor is `actor:{namespace}:{actor_id}`. The namespace is "
                    "derived from the owner: the namespace of the actors a user owns is the part "
                    "of the user id behind the `user:` prefix (the user `user:delegate-1` owns "
                    "the namespace `delegate-1`), and the namespace of the actors an actor owns "
                    "is its own namespace with the name of the actor appended and a slash as the "
                    "separator. The same actor id under two owners is two different actors.",
            "decided_in": "conformance.md#第7章-713",
        },
        *STAGE_ITEMS,
        {
            "id": "tower-icon-upload-v1",
            "item": "The upload of the icon of a user: POST "
                    "{repository}.mewmew/api/v1/users/{user_name}/icon, and the same operation on "
                    "the front plane, POST {repository}.mewmew/me/icon. The request is a "
                    "multipart one and it carries one file in the field `icon`. Only a PNG and a "
                    "JPEG are accepted, the bytes are looked at and not the name of the file the "
                    "sender sent, the bytes are at most 512 KiB and the image is at most 512 by "
                    "512 pixels, and everything else is refused with the reason `invalid_icon` "
                    "(400). The identification of the icon is the first 16 hex digits of the "
                    "SHA-256 of the bytes, the file of the icon lives under "
                    "`data/icons/{icon_id}.{ext}` and the database holds the identification and "
                    "no path. The answer is `{\"status\":\"ok\",\"icon_id\":\"...\"}`. The "
                    "delivery of an icon is GET {repository}.mewmew/assets/icon/{icon_id}: the "
                    "bytes are the bytes of the file, the media type is `image/png` or "
                    "`image/jpeg`, the cache is `public, max-age=86400` and the ETag is the "
                    "SHA-256 of the bytes. The delivery needs no authentication, and an "
                    "identification that is not 16 hex digits is a 404 without a file being "
                    "opened.",
            "decided_in": "conformance.md#第7章-715",
        },
        {
            "id": "tower-actor-profile-entry-v1",
            "item": "The actor profile is a ledger entry of the kind `actor-profile`, and the "
                    "ledger is its canonical home. The entry belongs to no domain, so it is "
                    "delivered to every scope of the repository. Its payload carries the members "
                    "`namespace`, `actor_id`, `display_name`, `bio`, `icon_id`, `kind` and "
                    "`owner_user_id`. The identity of an actor profile is the pair of its "
                    "namespace and its actor id: the entries of one identity are merged on the "
                    "read side, and every field is taken from the newest entry that carries it, "
                    "so a change is append only and the old entry stays in the ledger. The "
                    "registration of an actor is POST {repository}.mewmew/api/v1/actors: the "
                    "request carries the members `actor_id`, `display_name` and optionally `bio`, "
                    "`kind` and `icon_id`, and the namespace is NOT named by the request, because "
                    "it comes from the owner (the part of the user id behind the `user:` prefix). "
                    "The answer is "
                    "`{\"status\":\"ok\",\"actor_id\":\"actor:{namespace}:{actor_id}\","
                    "\"namespace\":\"...\",\"display_name\":\"...\"}`. The actor id holds "
                    "lowercase letters, digits, hyphens and underscores, and it is 1 to 32 "
                    "characters long. A registration outside the namespace of the caller is "
                    "refused with the reason `permission_denied` (403), a request without a "
                    "credential is refused with the reason `unauthorized` (401), and an actor id "
                    "that breaks the grammar is refused with the reason `invalid_request` (400). "
                    "The change of an actor is PATCH "
                    "{repository}.mewmew/api/v1/actors/{namespace}/{actor_id}, and it adds a new "
                    "entry: the entries of the old profile are not removed. The upload of the "
                    "icon of an actor is POST "
                    "{repository}.mewmew/api/v1/actors/{namespace}/{actor_id}/icon, and it "
                    "answers `{\"status\":\"ok\",\"icon_id\":\"...\"}`.",
            "decided_in": "conformance.md#第7章-716",
        },
        {
            "id": "tower-ticket-badges-v1",
            "item": "The badges of a ticket: the projection of a ticket carries a `badges` array "
                    "of five badges, in the fixed order of the creator, the operator, the worker, "
                    "the auditor and the top auditor. Every badge carries the members `role`, "
                    "`actor_id`, `label`, `display_name` and `icon_url`. The creator is the actor "
                    "of the newest entry of the kind `ticket`; the operator is the `operator` of "
                    "the payload of that entry; the worker is the `actor` of the `report` object "
                    "of that payload; the auditor is the `actor` of the newest verdict of the "
                    "`verdicts` array of that payload whose stage is not `final_audit`; the top "
                    "auditor is the `actor` of the newest verdict of that array whose stage is "
                    "`final_audit` and whose decision is `accept`. A role nobody holds is a badge "
                    "too: it holds no actor and no icon, and it is drawn as the grey empty "
                    "circle. One actor that holds several roles has one badge per role, and the "
                    "badges are never merged. The `badges` key is carried ONLY for an "
                    "authenticated viewer: the key is left out entirely for the anonymous viewer, "
                    "and it is never an empty array. The `icon_url` is carried only when the "
                    "actor of the tower has an icon, and it is null otherwise.",
            "decided_in": "conformance.md#第7章-717",
        },
    ],
    "front.levels.golden.json": [
        {
            "id": "tower-front-disclosure-levels-v1",
            "item": "The disclosure levels of a node: `full_closed` (the aggregates only), "
                    "`progress_open` (the aggregates and the rates), `summary_open` (the "
                    "aggregates, the rates and the lists) and `full_open` (the instruction of "
                    "the ticket and the note of the milestone). An anonymous viewer never sees "
                    "more than `summary_open`.",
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
            "item": "The legacy values keep working: `public` means `summary_open` and `private` "
                    "means that the node does not appear at all, not even in the aggregates.",
            "decided_in": "conformance.md#第7章",
        },
        {
            "id": "tower-front-disclosure-text-v1",
            "item": "The instruction of a ticket and the note of a milestone are carried only at "
                    "`full_open` and only for an authenticated viewer. They appear in no other "
                    "projection, JSON or HTML, and they are never carried beside a count of "
                    "their length.",
            "decided_in": "conformance.md#第7章",
        },
        {
            "id": "tower-front-disclosure-instruction-source-v1",
            "item": "The instruction of a ticket is the one of the newest entry of the ticket that "
                    "carries one: the entries of the ticket are scanned in watermark order and the "
                    "newest entry that carries a non-empty instruction wins, the same way the "
                    "state is read. The entry that registered the ticket carries the identity of "
                    "the page, not the instruction. The instruction is published in the shape the "
                    "production ledger uses: the ticket is re-published in a second entry of the "
                    "kind `ticket`, whose payload carries the whole state of the ticket plus the "
                    "instruction (`domain_id`, `kind`, `status`, `title`, `labels`, `instruction`) "
                    "and no milestone key.",
            "decided_in": "conformance.md#第7章",
        },
        {
            "id": "tower-front-identity-collapse-v1",
            "item": "The front counts identities, not entries. The ledger is append only, so a "
                    "ticket that was published again holds several entries and a milestone that "
                    "was published again holds several entries: the ticket appears exactly once "
                    "by its ticket id and the milestone appears exactly once by its domain id and "
                    "its slug. Every field of a collapsed identity is taken from the newest entry "
                    "that carries it, the semantics of the state applied uniformly, and an entry "
                    "that omits a field does not erase it. The counts of the vitals and of the "
                    "milestones follow the identities.",
            "decided_in": "conformance.md#第7章",
        },
        {
            "id": "tower-front-unassigned-ticket-address-v1",
            "item": "The ROOT address of a ticket is `/{repository}.mewmew/!{number}`: it names no "
                    "domain and no milestone. It resolves the ticket of that number whose current "
                    "milestone binding is null, and renders its page like the milestone address "
                    "does. A ticket whose current binding is not null is addressed by the "
                    "milestone form alone, and the root address of it answers a 404.",
            "decided_in": "conformance.md#第7章-710",
        },
        {
            "id": "tower-front-unassigned-section-v1",
            "item": "The root of the repository and the root domain carry a section of the tickets "
                    "whose current milestone binding is null: the heading is "
                    "「マイルストーン未割当」, the rows have the same shape as the rows of a "
                    "milestone list and every row links to the root address of its ticket. The "
                    "section appears only when at least one visible milestone-less ticket exists. "
                    "The JSON projection carries an `unassigned` array of the same item objects, "
                    "whose `milestone` field is null, at the levels where the ticket lists are "
                    "present (`summary_open` and above).",
            "decided_in": "conformance.md#第7章-710",
        },
        {
            "id": "tower-front-milestone-binding-v1",
            "item": "The current milestone binding of a ticket is read through the identity "
                    "aggregation: it is the milestone of the newest entry of the ticket that "
                    "CARRIES a milestone, and an entry without the key does not clear an earlier "
                    "binding. A ticket that gains a milestone in a later entry leaves the "
                    "section of the unassigned tickets, and its root address answers a 404 while "
                    "the milestone address answers.",
            "decided_in": "conformance.md#第7章-710",
        },
        {
            "id": "tower-front-milestone-deleted-v1",
            "item": "The payload of a milestone carries the mark of the deletion: `deleted` "
                    "(boolean), at the top of the payload. The absence of the mark is the "
                    "absence of the deletion (backward compatibility). A milestone that is "
                    "deleted is hidden with the tickets below it: no card, no ticket of it in the "
                    "lists, no count in the aggregates, and the pages of the milestone and of "
                    "its tickets answer a 404. The deletion is a state, so a later entry that "
                    "says `deleted: false` **explicitly** brings everything back. The deletion "
                    "hides the tickets from the authenticated viewer too: it is a system of its "
                    "own and not a cut of the visibility.",
            "decided_in": "conformance.md#第7章-712",
        },
        {
            "id": "tower-milestone-deleted-mark-v1",
            "item": "The mark of the deletion is the boolean `deleted` at the top of the payload "
                    "of a milestone. The closed state of the client is not the ground of it (a "
                    "milestone that was completed and closed stays in the history): the ground "
                    "is the list of the slugs of the publisher of the CSCP "
                    "(`MewMew/tower-milestone-deleted.json`), and the first set of it is "
                    "M8〜M16・M18. The set belongs to the publisher: the tower reads the mark and "
                    "nothing else.",
            "decided_in": "conformance.md#第7章-712",
        },
        *STAGE_ITEMS,
    ],
}

# The files of the fixture set that the manifest records, in the order they appear in it.
MANIFEST_FILES = [
    ("entries.canonical.json", "entries.canonical"),
    ("push.golden.json", "push.golden"),
    ("pull.golden.json", "pull.golden"),
    ("queue.golden.json", "queue.golden"),
    ("dequeue.golden.json", "dequeue.golden"),
    ("rules.cases.json", "rules.cases"),
    ("lease.golden.json", "lease.golden"),
    ("front.golden.json", "front.golden"),
    ("front.levels.golden.json", "front.levels.golden"),
]


def main() -> int:
    version = sys.argv[1] if len(sys.argv) > 1 else VERSION

    manifest_path = FIXTURES / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["conformance_version"] = version

    for name, decisions in DECISIONS.items():
        path = FIXTURES / name
        raw = path.read_text(encoding="utf-8")
        document = json.loads(raw)
        document["conformance_version"] = version
        # The decided items are placed right after the spec_refs, so that a reader sees them
        # before the cases. The key order of the document is preserved otherwise. A block that is
        # already there is replaced, so that the items of the document and the items of the file
        # never drift apart.
        rebuilt = {}
        for key, value in document.items():
            if key == "decided_items":
                continue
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
        # The manifest records the number of the cases of the file as well, so that a reader sees
        # the size of the fixture without opening it. The number is counted from the file itself.
        document = json.loads(path.read_text(encoding="utf-8"))
        cases = len(document.get("cases", [])) + len(document.get("domain_frozen_cases", []))
        if entry.get("cases") != cases:
            print(f"cases {entry['name']}: {entry.get('cases')} -> {cases}")
        entry["cases"] = cases
        print(f"digest {entry['name']}: {entry['sha256']}")

    # The manifest records every file of the set. A file that is not recorded yet is added, so
    # that a new fixture file never stays outside the digest of the manifest.
    recorded = {entry["name"] for entry in manifest["files"]}
    for name, fixture_id in MANIFEST_FILES:
        if name in recorded:
            continue
        path = FIXTURES / name
        if not path.is_file():
            continue
        document = json.loads(path.read_text(encoding="utf-8"))
        cases = len(document.get("cases", [])) + len(document.get("domain_frozen_cases", []))
        manifest["files"].append({
            "name": name,
            "fixture_id": fixture_id,
            "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
            "cases": cases,
        })
        print(f"added {name} to the manifest")

    manifest_path.write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    print(f"manifest version {version}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
