#!/usr/bin/env python3
"""Adds the disclosure stages cases of TOWER-11-DISCLOSURE-STAGES to the conformance fixture.

The fixture set goes from 1.7.1 to 1.8.0. The change is a MINOR one: the expectations of the
anonymous cases change (the anonymous cap is the vitals now), and the new cases of the `vitals`
and the `stages` groups are added.

What this script does:

1. `front.levels.golden.json`: the expectations of the anonymous cases are rewritten to the vitals
   cap, and the `vitals` group (8 cases) and the `stages` group (12 cases) are added. The setup
   grows the domains the new cases observe.
2. `front.golden.json`: the expectations of the anonymous cases are rewritten to the vitals cap.
3. The decided items of design 9.2 are added to the files that carry them.

The boss ruling of 2026-12-16 (the instruction, line 6) overrides the D-4 recommendation of the
design: the account without a stage is capped at `full_closed` (the vitals), exactly as the
anonymous viewer is. The account of stage 1 therefore sees the vitals, not the lists.

Usage:
    python3 tools/add_tower11_disclosure_stages_fixture_cases.py
"""
import copy
import hashlib
import json
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "tests" / "conformance" / "v1"
VERSION = "1.8.0"

# The digest of an entry payload is the sha256 of the canonical form of the payload: the members
# are sorted by name in ascending Unicode code point order, there is no space between the tokens,
# the strings carry the minimal escape, and the numbers are integers.
def canonical(value):
    if isinstance(value, dict):
        members = sorted(value.items(), key=lambda pair: pair[0])
        return "{" + ",".join(
            canonical_string(name) + ":" + canonical(member) for name, member in members) + "}"
    if isinstance(value, list):
        return "[" + ",".join(canonical(member) for member in value) + "]"
    if value is True:
        return "true"
    if value is False:
        return "false"
    if value is None:
        return "null"
    if isinstance(value, int):
        return str(value)
    return canonical_string(value)


def canonical_string(value):
    out = ['"']
    for character in value:
        if character == '"':
            out.append('\\"')
        elif character == "\\":
            out.append("\\\\")
        elif character == "\b":
            out.append("\\b")
        elif character == "\f":
            out.append("\\f")
        elif character == "\n":
            out.append("\\n")
        elif character == "\r":
            out.append("\\r")
        elif character == "\t":
            out.append("\\t")
        elif ord(character) < 0x20:
            out.append("\\u%04x" % ord(character))
        else:
            out.append(character)
    out.append('"')
    return "".join(out)


def digest(payload):
    return hashlib.sha256(canonical(payload).encode("utf-8")).hexdigest()


# The decided items of section 9.2 of the design. The wording follows the design, and the stage 1
# cap is the one of the boss ruling (the vitals), not the D-4 recommendation of the design.
DECIDED_ITEMS = [
    {
        "id": "tower-front-anonymous-vitals-cap-v1",
        "item": "The cap of the anonymous viewer is `full_closed`: the anonymous projection carries the "
                "vitals only (`totals.total`, `totals.completed`, `totals.cancelled` and "
                "`totals.clear_rate`), `domains`, `milestones` and `items` are empty, and "
                "`totals.by_status`, `totals.by_milestone` and `totals.by_domain` are not carried. "
                "The rule of the node does not lift the cap: a node whose rule is `full_open` is not "
                "seen by the anonymous viewer beyond the vitals.",
        "decided_in": "conformance.md#第7章-714",
    },
    {
        "id": "tower-front-clear-rate-v1",
        "item": "The clear rate is the completed count divided by the total count minus the cancelled "
                "count (the definition of the house). Its type is a real number between 0 and 1, it is "
                "not rounded, and it is 0 when the denominator is 0. The percentage of the HTML is the "
                "existing one: `floor(completed * 100 / (total - cancelled))`.",
        "decided_in": "conformance.md#第7章-714",
    },
    {
        "id": "tower-front-account-stage-v1",
        "item": "The stage is an attribute of the front account (the column `stage` of "
                "`front_accounts`). Its values are '1' (the default, the same as `NULL`), '2' and '3'. "
                "The cap of the stage 2 is `progress_open`, the cap of the stage 3 is `full_open`, and "
                "the cap of the stage 1 is `full_closed` (the vitals, like the anonymous viewer). The "
                "cap is composed with the level of the rule and the more closed side wins. `private` is "
                "not exceeded by the stage 3. The authenticated account without a stage is the stage 1.",
        "decided_in": "conformance.md#第7章-714",
    },
    {
        "id": "tower-front-stage-role-exclusion-v1",
        "item": "The roles of the administrators (`boss` and `top-auditor`) are outside the stages. A "
                "stage is not a permission but an attribute of the way of seeing. Only an "
                "administrator may change a stage (the member `stage` of `POST /api/v1/users` and the "
                "member `stage` of `PATCH /api/v1/users/{user_name}`). A stage the tower does not know "
                "is refused with the status 400 and the reason `invalid_stage`.",
        "decided_in": "conformance.md#第7章-714",
    },
]


# ---------------------------------------------------------------------------------------------
# The setup entries of the new domains. The domains are added to the setup of the levels fixture.
# The identities of the new entries follow the shape of the ones already there.
# ---------------------------------------------------------------------------------------------
NEW_DOMAIN_IDS = {
    "vitals": "018f4c40-dddd-7a3e-9c55-2b8e1f0d3d61",
    "stages": "018f4c40-eeee-7a3e-9c55-2b8e1f0d3d61",
    "hidden": "018f4c40-ffff-7a3e-9c55-2b8e1f0d3d61",
}


def entry(entry_id, kind, payload, actor_id="actor:boss", created_at="2026-12-16T00:00:00.000Z",
          ticket_id=None):
    record = {
        "id": entry_id,
        "kind": kind,
        "actor_id": actor_id,
        "created_at": created_at,
        "payload": payload,
        "sha256": digest(payload),
    }
    if ticket_id is not None:
        record["ticket_id"] = ticket_id
    return record


def new_setup_entries():
    """The entries of the setup that the new groups observe."""
    entries = []

    # The domain of the vitals: the rules of the nodes of it are `full_open`, so the vitals of the
    # anonymous viewer are measured on a node that is open for the administrator.
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3d90",
        "domain",
        {
            "authority_repository": "levels.mewmew",
            "display_name": "Vitals",
            "domain_id": NEW_DOMAIN_IDS["vitals"],
            "parent_domain_id": "018f4c40-0000-7a3e-9c55-2b8e1f0d3d61",
            "slug": "vitals",
            "state": "active",
        }))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3d91",
        "visibility-rule",
        {
            "subject": {"type": "domain", "value": NEW_DOMAIN_IDS["vitals"]},
            "value": "full_open",
        }))

    # The vitals of the domain: four tickets, one of them accepted, one of them cancelled and two of
    # them new. The clear rate is therefore 1 / (4 - 1) = 0.3333333333333333.
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3d92",
        "ticket",
        {
            "domain_id": NEW_DOMAIN_IDS["vitals"],
            "instruction": "The instruction of the accepted ticket: FIXTURELEVELMARKER-4c1e7a",
            "kind": "implement",
            "labels": ["vitals"],
            "status": "accepted",
            "title": "The accepted ticket of the vitals domain",
        },
        actor_id="actor:operator:kk", ticket_id="LEVELS-0013"))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3d93",
        "ticket",
        {
            "domain_id": NEW_DOMAIN_IDS["vitals"],
            "instruction": "The instruction of the cancelled ticket: FIXTURELEVELMARKER-4c1e7a",
            "kind": "implement",
            "labels": ["vitals"],
            "status": "cancelled",
            "title": "The cancelled ticket of the vitals domain",
        },
        actor_id="actor:operator:kk", ticket_id="LEVELS-0014"))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3d94",
        "ticket",
        {
            "domain_id": NEW_DOMAIN_IDS["vitals"],
            "instruction": "The instruction of the new ticket: FIXTURELEVELMARKER-4c1e7a",
            "kind": "implement",
            "labels": ["vitals"],
            "status": "new",
            "title": "The new ticket of the vitals domain",
        },
        actor_id="actor:operator:kk", ticket_id="LEVELS-0015"))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3d95",
        "ticket",
        {
            "domain_id": NEW_DOMAIN_IDS["vitals"],
            "instruction": "The instruction of the other new ticket: FIXTURELEVELMARKER-4c1e7a",
            "kind": "implement",
            "labels": ["vitals"],
            "status": "new",
            "title": "The other new ticket of the vitals domain",
        },
        actor_id="actor:operator:kk", ticket_id="LEVELS-0016"))

    # The domain of the cancelled tickets: every ticket of it is cancelled, so the denominator of the
    # clear rate is zero and the rate is 0. It is a sibling of the domain of the vitals, so the
    # counts of the vitals are the counts of that domain alone.
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3d96",
        "domain",
        {
            "authority_repository": "levels.mewmew",
            "display_name": "Cancelled",
            "domain_id": "018f4c40-dddd-1111-7a3e-9c55-2b8e1f0d3d61",
            "parent_domain_id": "018f4c40-0000-7a3e-9c55-2b8e1f0d3d61",
            "slug": "cancelled",
            "state": "active",
        }))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3d97",
        "visibility-rule",
        {
            "subject": {"type": "domain", "value": "018f4c40-dddd-1111-7a3e-9c55-2b8e1f0d3d61"},
            "value": "full_open",
        }))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3d98",
        "ticket",
        {
            "domain_id": "018f4c40-dddd-1111-7a3e-9c55-2b8e1f0d3d61",
            "instruction": "The instruction of the only ticket: FIXTURELEVELMARKER-4c1e7a",
            "kind": "implement",
            "labels": ["cancelled"],
            "status": "cancelled",
            "title": "The only ticket of the cancelled domain",
        },
        actor_id="actor:operator:kk", ticket_id="LEVELS-0017"))

    # The domain of the stages: the rule of it is `full_open`, and it holds one milestone with two
    # tickets (one accepted and one new) and a ticket without a milestone.
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3da",
        "domain",
        {
            "authority_repository": "levels.mewmew",
            "display_name": "Stages",
            "domain_id": NEW_DOMAIN_IDS["stages"],
            "parent_domain_id": "018f4c40-0000-7a3e-9c55-2b8e1f0d3d61",
            "slug": "stages",
            "state": "active",
        }))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3db",
        "visibility-rule",
        {
            "subject": {"type": "domain", "value": NEW_DOMAIN_IDS["stages"]},
            "value": "full_open",
        }))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3dc",
        "milestone",
        {
            "display_name": "Stage milestone",
            "domain_id": NEW_DOMAIN_IDS["stages"],
            "note": "The note of the stage milestone: FIXTURELEVELMARKER-4c1e7a",
            "slug": "sg1",
            "title": "Stage milestone",
        }))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3dd",
        "ticket",
        {
            "domain_id": NEW_DOMAIN_IDS["stages"],
            "instruction": "The instruction of the stage ticket: FIXTURELEVELMARKER-4c1e7a",
            "kind": "implement",
            "labels": ["stages"],
            "milestone": "sg1",
            "status": "accepted",
            "title": "The accepted ticket of the stage milestone",
        },
        actor_id="actor:operator:kk", ticket_id="LEVELS-0018"))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3de",
        "ticket",
        {
            "domain_id": NEW_DOMAIN_IDS["stages"],
            "instruction": "The instruction of the other stage ticket: FIXTURELEVELMARKER-4c1e7a",
            "kind": "implement",
            "labels": ["stages"],
            "milestone": "sg1",
            "status": "new",
            "title": "The new ticket of the stage milestone",
        },
        actor_id="actor:operator:kk", ticket_id="LEVELS-0019"))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3df",
        "ticket",
        {
            "domain_id": NEW_DOMAIN_IDS["stages"],
            "instruction": "The instruction of the loose stage ticket: FIXTURELEVELMARKER-4c1e7a",
            "kind": "implement",
            "labels": ["stages"],
            "status": "new",
            "title": "The ticket of the stages domain that carries no milestone",
        },
        actor_id="actor:operator:kk", ticket_id="LEVELS-0020"))

    # The domain of the hidden node: its rule is `private`, so no stage reaches it.
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3e0",
        "domain",
        {
            "authority_repository": "levels.mewmew",
            "display_name": "Hidden",
            "domain_id": NEW_DOMAIN_IDS["hidden"],
            "parent_domain_id": "018f4c40-0000-7a3e-9c55-2b8e1f0d3d61",
            "slug": "hidden",
            "state": "active",
        }))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3e1",
        "visibility-rule",
        {
            "subject": {"type": "domain", "value": NEW_DOMAIN_IDS["hidden"]},
            "value": "private",
        }))
    # The milestone and the ticket of the hidden node: the page of a milestone is addressed with a
    # sigil, so the private cut of the visibility is observable on it.
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3e2",
        "milestone",
        {
            "display_name": "Hidden milestone",
            "domain_id": NEW_DOMAIN_IDS["hidden"],
            "slug": "hm1",
            "title": "Hidden milestone",
        }))
    entries.append(entry(
        "018f4c41-0000-7a3e-9c55-2b8e1f0d3e3",
        "ticket",
        {
            "domain_id": NEW_DOMAIN_IDS["hidden"],
            "instruction": "The instruction of the hidden ticket: FIXTURELEVELMARKER-4c1e7a",
            "kind": "implement",
            "labels": ["hidden"],
            "milestone": "hm1",
            "status": "new",
            "title": "The ticket of the hidden milestone",
        },
        actor_id="actor:operator:kk", ticket_id="LEVELS-0021"))

    return entries


# ---------------------------------------------------------------------------------------------
# The helpers of the cases.
# ---------------------------------------------------------------------------------------------
def assertion(path, op, value=None):
    record = {"path": path, "op": op}
    if value is not None:
        record["value"] = value
    return record


def case(case_id, case_type, note, path, assertions, status=200, headers=None):
    request = {"method": "GET", "path": path}
    if headers:
        request["headers"] = headers
    return {
        "case_id": case_id,
        "case_type": case_type,
        "note": note,
        "request": request,
        "expect": {"status": status, "assertions": assertions},
    }


BOSS = {"authorization": "Bearer front-session-boss"}
STAGE_ONE = {"authorization": "Bearer front-session-stage-one"}
STAGE_TWO = {"authorization": "Bearer front-session-stage-two"}
STAGE_THREE = {"authorization": "Bearer front-session-stage-three"}


def vitals_group():
    """The `vitals` group of the design 9.4.1: the anonymous viewer sees the vitals only."""
    return [
        case(
            "front.levels.vitals.the_anonymous_viewer_sees_the_vitals_only",
            "vitals",
            "The cap of the anonymous viewer is `full_closed`: the projection of the repository top "
            "carries the vitals only. The domains, the milestones and the items are empty.",
            "/levels.mewmew?format=json",
            [
                assertion("$.target.level", "equals", "full_closed"),
                assertion("$.domains", "array_length", 0),
                assertion("$.milestones", "array_length", 0),
                assertion("$.items", "array_length", 0),
                assertion("$.totals.total", "equals", "19"),
                assertion("$.totals.completed", "equals", "4"),
                assertion("$.totals.cancelled", "equals", "2"),
                assertion("$.totals.clear_rate", "present"),
            ]),
        case(
            "front.levels.vitals.the_vitals_carry_no_status_counts",
            "vitals",
            "The vitals carry no breakdown: the counts by status, the counts by milestone and the "
            "counts by domain are not carried at all. The keys are gone, not empty.",
            "/levels.mewmew?format=json",
            [
                assertion("$.totals.by_status", "absent"),
                assertion("$.totals.by_milestone", "absent"),
                assertion("$.totals.by_domain", "absent"),
            ]),
        case(
            "front.levels.vitals.the_clear_rate_follows_the_house_definition",
            "vitals",
            "The clear rate is the completed count divided by the total count minus the cancelled "
            "count: one accepted of three living tickets is 0.3333333333333333.",
            "/levels.mewmew/vitals?format=json",
            [
                assertion("$.totals.total", "equals", "4"),
                assertion("$.totals.completed", "equals", "1"),
                assertion("$.totals.cancelled", "equals", "1"),
                assertion("$.totals.clear_rate", "equals", "0.3333333333333333"),
            ]),
        case(
            "front.levels.vitals.the_clear_rate_is_zero_when_everything_is_cancelled",
            "vitals",
            "The denominator of the clear rate is zero when every ticket is cancelled. The rate is 0 "
            "then, and no exception is thrown.",
            "/levels.mewmew/cancelled?format=json",
            [
                assertion("$.totals.total", "equals", "1"),
                assertion("$.totals.completed", "equals", "0"),
                assertion("$.totals.cancelled", "equals", "1"),
                assertion("$.totals.clear_rate", "equals", "0.0"),
            ]),
        case(
            "front.levels.vitals.the_full_open_rule_does_not_lift_the_anonymous_cap",
            "vitals",
            "The rule of the node says `full_open`, but the cap of the anonymous viewer is the "
            "vitals: the level of the target is `full_closed` and the list of the tickets is empty.",
            "/levels.mewmew/full?format=json",
            [
                assertion("$.target.level", "equals", "full_closed"),
                assertion("$.items", "array_length", 0),
                assertion("$.items[0].instruction", "absent"),
            ]),
        case(
            "front.levels.vitals.the_anonymous_ticket_page_is_not_found",
            "vitals",
            "The ticket of a node whose rule is `summary_open` has no page for the anonymous viewer: "
            "the ticket is below the cap, so the answer is a 404.",
            "/levels.mewmew/summary!3?format=json",
            [assertion("$.code", "equals", "not_found")],
            status=404),
        case(
            "front.levels.vitals.the_anonymous_milestone_page_is_not_found",
            "vitals",
            "The milestone of a node whose rule is `summary_open` has no page for the anonymous "
            "viewer either.",
            "/levels.mewmew/summary@sm1?format=json",
            [assertion("$.code", "equals", "not_found")],
            status=404),
        case(
            "front.levels.vitals.the_repository_name_and_the_path_are_carried",
            "vitals",
            "The vitals cut the content of the node, not its name: the repository and the path of "
            "the target are carried, so that the reader knows which repository the vitals are of.",
            "/levels.mewmew?format=json",
            [
                assertion("$.repository", "present"),
                assertion("$.target.path", "present"),
            ]),
    ]


def stages_group():
    """The `stages` group of the design 9.4.2: the account of stage 1, 2 and 3."""
    return [
        case(
            "front.levels.stages.the_account_without_a_stage_sees_the_vitals",
            "stages",
            "The account without a stage is the stage 1, and the cap of the stage 1 is the vitals "
            "(the boss ruling of 2026-12-16). The account sees the same as the anonymous viewer.",
            "/levels.mewmew/full?format=json",
            [
                assertion("$.target.level", "equals", "full_closed"),
                assertion("$.items", "array_length", 0),
                assertion("$.totals.total", "present"),
            ],
            headers=STAGE_ONE),
        case(
            "front.levels.stages.the_stage_two_account_sees_the_rates_and_no_list",
            "stages",
            "The cap of the stage 2 is `progress_open`: the account sees the rates and the rate of "
            "every milestone, and no list of tickets.",
            "/levels.mewmew/stages?format=json",
            [
                assertion("$.target.level", "equals", "progress_open"),
                assertion("$.items", "array_length", 0),
                assertion("$.totals.clear_rate", "present"),
                assertion("$.totals.by_milestone", "present"),
            ],
            headers=STAGE_TWO),
        case(
            "front.levels.stages.the_stage_two_account_sees_no_ticket_state",
            "stages",
            "The stage 2 sees no ticket state and no ticket title: the list is empty, so there is "
            "no title and no state to read.",
            "/levels.mewmew/stages?format=json",
            [
                assertion("$.items", "array_length", 0),
                assertion("$.items[0].title", "absent"),
                assertion("$.items[0].state", "absent"),
            ],
            headers=STAGE_TWO),
        case(
            "front.levels.stages.the_stage_two_account_sees_the_rate_of_every_milestone",
            "stages",
            "The stage 2 sees the rate of every milestone: every group of `by_milestone` carries the "
            "total, the completed count, the cancelled count and the clear rate.",
            "/levels.mewmew/stages?format=json",
            [
                assertion("$.totals.by_milestone.sg1.total", "equals", "2"),
                assertion("$.totals.by_milestone.sg1.completed", "equals", "1"),
                assertion("$.totals.by_milestone.sg1.cancelled", "equals", "0"),
                assertion("$.totals.by_milestone.sg1.clear_rate", "equals", "0.5"),
            ],
            headers=STAGE_TWO),
        case(
            "front.levels.stages.the_stage_three_account_sees_the_instruction",
            "stages",
            "The cap of the stage 3 is `full_open`: the page of the ticket carries the instruction.",
            "/levels.mewmew/stages@sg1!18?format=json",
            [assertion("$.items[0].instruction", "present")],
            headers=STAGE_THREE),
        case(
            "front.levels.stages.the_stage_three_account_sees_the_note",
            "stages",
            "The cap of the stage 3 is `full_open`: the page of the milestone carries the note.",
            "/levels.mewmew/stages@sg1?format=json",
            [assertion("$.milestones[0].note", "present")],
            headers=STAGE_THREE),
        case(
            "front.levels.stages.the_stage_three_account_does_not_see_a_private_node",
            "stages",
            "`private` is not a level of the ladder: the stage 3 does not exceed it. The page of the "
            "milestone of the node whose rule is `private` answers a 404.",
            "/levels.mewmew/hidden@hm1?format=json",
            [assertion("$.code", "equals", "not_found")],
            status=404,
            headers=STAGE_THREE),
        case(
            "front.levels.stages.the_stage_one_account_does_not_see_the_instruction",
            "stages",
            "The cap of the stage 1 is the vitals: the page of the ticket is below the cap, so the "
            "answer is a 404 and the instruction is not carried.",
            "/levels.mewmew/stages@sg1!18?format=json",
            [assertion("$.code", "equals", "not_found")],
            status=404,
            headers=STAGE_ONE),
        case(
            "front.levels.stages.the_stage_two_account_does_not_see_the_instruction",
            "stages",
            "The cap of the stage 2 is `progress_open`: the page of the ticket is below the cap, so "
            "the answer is a 404 and the instruction is not carried.",
            "/levels.mewmew/stages@sg1!18?format=json",
            [assertion("$.code", "equals", "not_found")],
            status=404,
            headers=STAGE_TWO),
        case(
            "front.levels.stages.the_administrator_role_is_outside_the_stages",
            "stages",
            "The roles of the administrators are outside the stages: the boss sees the node at its own "
            "level, and the cap of the stage does not apply to it. The page of the ticket carries the "
            "instruction.",
            "/levels.mewmew/full@fm1!4?format=json",
            [
                assertion("$.target.level", "equals", "full_open"),
                assertion("$.items[0].instruction", "present"),
            ],
            headers=BOSS),
        case(
            "front.levels.stages.the_stage_does_not_lift_a_closed_rule",
            "stages",
            "The cap of the stage is composed with the level of the rule and the more closed side "
            "wins: the stage 3 does not lift a rule that says `full_closed`.",
            "/levels.mewmew/closed?format=json",
            [
                assertion("$.target.level", "equals", "full_closed"),
                assertion("$.items", "array_length", 0),
            ],
            headers=STAGE_THREE),
        case(
            "front.levels.stages.the_stage_does_not_open_a_private_rule",
            "stages",
            "The stage 3 does not open a rule that says `private` either: the ticket of the hidden "
            "milestone has no page.",
            "/levels.mewmew/hidden@hm1!21?format=json",
            [assertion("$.code", "equals", "not_found")],
            status=404,
            headers=STAGE_THREE),
    ]


# ---------------------------------------------------------------------------------------------
# The rewritings of the expectations of the anonymous cases.
# ---------------------------------------------------------------------------------------------
def rewrite_levels_cases(cases):
    """Rewrites the expectations of the anonymous cases of the levels fixture.

    The anonymous cap is the vitals now, so the level of the target is `full_closed` and the lists
    are empty. The cases of the authenticated viewer are left as they are.
    """
    by_id = {sample["case_id"]: sample for sample in cases}

    def expectations(case_id, assertions):
        by_id[case_id]["expect"]["assertions"] = assertions

    # The vitals of a node at `full_closed`: the milestone card is gone and the breakdown with it.
    expectations("front.levels.full_closed.shows_the_vitals_only", [
        assertion("$.target.level", "equals", "full_closed"),
        assertion("$.totals.total", "equals", "1"),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0001"),
        assertion("$.milestones", "array_excludes_slug", "cm1"),
        assertion("$.milestones", "array_length", 0),
        assertion("$.totals.by_status", "absent"),
        assertion("$.totals.by_milestone", "absent"),
        assertion("$.totals.by_domain", "absent"),
        assertion("$.totals.clear_rate", "present"),
        assertion("$.complete", "equals", "false"),
    ])
    by_id["front.levels.full_closed.shows_the_vitals_only"]["note"] = (
        "A node at `full_closed` shows the aggregates only: the total, the completed count and the "
        "cancelled count, and the clear rate. It shows no list of tickets, no card of a milestone, "
        "no breakdown and no text. The milestone card is gone: the vitals do not name the "
        "milestones."
    )

    # The page of a milestone carries the list of its tickets and its note, and the vitals carry
    # neither. The page of a milestone is therefore a 404 for the anonymous viewer.
    expectations("front.levels.full_closed.hides_the_ticket_of_the_milestone", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.full_closed.hides_the_ticket_of_the_milestone"]["expect"]["status"] = 404
    by_id["front.levels.full_closed.hides_the_ticket_of_the_milestone"]["note"] = (
        "The page of a milestone is below the cap of the vitals: the anonymous viewer answers a 404 "
        "and does not see the ticket of the milestone either."
    )

    # The progress of a node at `progress_open` is seen by the anonymous viewer as the vitals: the
    # cap is below the node, so the rate of the node is not carried either.
    expectations("front.levels.progress_open.shows_the_rates", [
        assertion("$.target.level", "equals", "full_closed"),
        assertion("$.totals.total", "equals", "1"),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0002"),
        assertion("$.items", "array_length", 0),
        assertion("$.complete", "equals", "false"),
    ])
    by_id["front.levels.progress_open.shows_the_rates"]["note"] = (
        "The rates are seen by the account of stage 2, whose cap is `progress_open`. The anonymous "
        "viewer is capped at the vitals, so it sees neither the rate of the node nor the list of "
        "the tickets."
    )

    # The lists of a node at `summary_open` are seen by the account of stage 1 in the old fixture.
    # The boss ruling caps the stage 1 at the vitals too, so the anonymous viewer sees no list.
    expectations("front.levels.summary_open.shows_the_lists", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.summary_open.shows_the_lists"]["expect"]["status"] = 404
    by_id["front.levels.summary_open.shows_the_lists"]["note"] = (
        "The lists of a node at `summary_open` are no longer carried by the anonymous viewer: the "
        "cap of the anonymous viewer is the vitals, and the page of the milestone that holds the "
        "list is below the cap. The account of stage 1 is capped the same way (the boss ruling of "
        "2026-12-16), so the lists are the privilege of the stage 2 and above."
    )
    expectations("front.levels.summary_open.is_the_legacy_public", [
        assertion("$.target.level", "equals", "full_closed"),
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0003"),
    ])

    # The node at `full_open` is capped for the anonymous viewer: the cap is the vitals now.
    expectations("front.levels.full_open.is_capped_for_the_anonymous_viewer", [
        assertion("$.target.level", "equals", "full_closed"),
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0004"),
        assertion("$.items[0].instruction", "absent"),
        assertion("$.complete", "equals", "false"),
    ])
    by_id["front.levels.full_open.is_capped_for_the_anonymous_viewer"]["note"] = (
        "The cap of the anonymous viewer is the vitals, whatever the rule of the node says: the "
        "node at `full_open` shows the aggregates only and no list at all."
    )

    # The ticket at `summary_open` answers a 404 for the anonymous viewer: the ticket is below the
    # cap, so the front does not tell that it exists.
    expectations("front.levels.ticket_at_summary_open_is_answered", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.ticket_at_summary_open_is_answered"]["expect"]["status"] = 404
    by_id["front.levels.ticket_at_summary_open_is_answered"]["note"] = (
        "A ticket at `summary_open` answers a 404 for the anonymous viewer: the ticket is below the "
        "cap of the vitals, so the front does not tell that it exists."
    )

    # The note of a milestone is not carried for the anonymous viewer, and the page of the
    # milestone is a 404 for it: the milestone is below the cap.
    expectations("front.levels.text.the_note_is_not_carried_for_the_anonymous_viewer", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.text.the_note_is_not_carried_for_the_anonymous_viewer"]["expect"]["status"] = 404
    by_id["front.levels.text.the_note_is_not_carried_for_the_anonymous_viewer"]["note"] = (
        "The anonymous viewer does not reach the page of the milestone at all: the milestone is "
        "below the cap of the vitals, so the answer is a 404. It therefore sees no note."
    )

    # The instruction of a ticket is not carried for the anonymous viewer, and the page of the
    # ticket is a 404 for it.
    expectations("front.levels.text.the_instruction_is_not_carried_for_the_anonymous_viewer", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.text.the_instruction_is_not_carried_for_the_anonymous_viewer"]["expect"]["status"] = 404
    by_id["front.levels.text.the_instruction_is_not_carried_for_the_anonymous_viewer"]["note"] = (
        "The anonymous viewer does not reach the page of the ticket at all: the ticket is below the "
        "cap of the vitals, so the answer is a 404. It therefore sees no instruction."
    )

    # The republished ticket: the same for the anonymous viewer.
    expectations("front.levels.text.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.text.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer"]["expect"]["status"] = 404

    # The identities: the lists are empty for the anonymous viewer.
    expectations("front.levels.identities.the_republished_ticket_is_listed_once", [
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0009"),
    ])
    by_id["front.levels.identities.the_republished_ticket_is_listed_once"]["note"] = (
        "The ticket is published in two entries, so the identity of it is one ticket. The anonymous "
        "viewer sees no list at all: the cap of the vitals cuts the lists."
    )
    expectations("front.levels.identities.the_republished_ticket_shows_the_newest_state", [
        assertion("$.items[0].state", "absent"),
    ])
    expectations("front.levels.identities.the_republished_milestone_is_listed_once", [
        assertion("$.milestones", "array_length", 0),
        assertion("$.milestones", "array_excludes_slug", "cm2"),
    ])
    expectations("front.levels.identities.the_republished_milestone_carries_no_note_for_the_anonymous_viewer", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.identities.the_republished_milestone_carries_no_note_for_the_anonymous_viewer"]["expect"]["status"] = 404
    expectations("front.levels.identities.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.identities.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer"]["expect"]["status"] = 404

    # The unassigned: the root address of a ticket is a list, so it is below the cap.
    expectations("front.levels.unassigned.the_ticket_resolves_at_the_root_address", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.unassigned.the_ticket_resolves_at_the_root_address"]["expect"]["status"] = 404
    expectations("front.levels.unassigned.the_root_carries_the_unassigned_array", [
        assertion("$.unassigned", "absent"),
    ])
    expectations("front.levels.unassigned.the_ticket_is_in_no_milestone_list", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.unassigned.the_ticket_is_in_no_milestone_list"]["expect"]["status"] = 404
    by_id["front.levels.unassigned.the_ticket_is_in_no_milestone_list"]["note"] = (
        "The page of the milestone is below the cap of the vitals, so the answer is a 404. The "
        "ticket that carries no milestone is in no milestone list either."
    )
    expectations("front.levels.unassigned.the_instruction_is_hidden_for_the_anonymous_viewer", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.unassigned.the_instruction_is_hidden_for_the_anonymous_viewer"]["expect"]["status"] = 404

    # The unassigned section is a list, so the anonymous viewer sees neither the section nor the
    # page of the ticket that carries no milestone.
    expectations("front.levels.unassigned.the_ticket_leaves_the_unassigned_array_after_the_binding", [
        assertion("$.unassigned", "absent"),
    ])
    by_id["front.levels.unassigned.the_ticket_leaves_the_unassigned_array_after_the_binding"]["note"] = (
        "The ticket is published again, and the second entry DOES carry a milestone. The binding of "
        "a ticket is the milestone of the newest entry that CARRIES one, so the ticket leaves the "
        "section of the unassigned tickets. The section itself is a list, so the anonymous viewer "
        "does not see it at all."
    )
    expectations("front.levels.unassigned.the_milestone_address_works_after_the_binding", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.unassigned.the_milestone_address_works_after_the_binding"]["expect"]["status"] = 404
    by_id["front.levels.unassigned.the_milestone_address_works_after_the_binding"]["note"] = (
        "Once the ticket carries a milestone, the milestone address of it answers the page of the "
        "ticket. The page is below the cap of the vitals, so the answer is a 404."
    )

    # The resetting: the level of the target drops for the anonymous viewer.
    expectations("front.levels.resetting.the_newest_rule_wins", [
        assertion("$.target.level", "equals", "full_closed"),
        assertion("$.totals.total", "equals", "1"),
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0005"),
    ])
    expectations("front.levels.resetting.a_newer_rule_raises_the_level", [
        assertion("$.target.level", "equals", "full_closed"),
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0006"),
        assertion("$.items[0].instruction", "absent"),
        assertion("$.complete", "equals", "false"),
    ])
    by_id["front.levels.resetting.a_newer_rule_raises_the_level"]["note"] = (
        "A later rule raises the level of its subject: the older rule says `public` and the newer "
        "rule says `full_open`. The anonymous viewer is capped at the vitals, so it sees the "
        "aggregates and no list."
    )

    # The deleted: the card is gone for the anonymous viewer too, and the list with it. The page of
    # a milestone is below the cap of the vitals, so it answers a 404.
    expectations("front.levels.deleted.a_milestone_without_the_mark_is_not_deleted", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.levels.deleted.a_milestone_without_the_mark_is_not_deleted"]["expect"]["status"] = 404
    by_id["front.levels.deleted.a_milestone_without_the_mark_is_not_deleted"]["note"] = (
        "A milestone whose payload carries no mark of the deletion is not deleted: the absence of "
        "the mark is the absence of the deletion (backward compatibility). The page of the "
        "milestone is below the cap of the vitals all the same, so the answer is a 404."
    )
    expectations("front.levels.deleted.the_deletion_is_reversible", [
        assertion("$.milestones", "array_excludes_slug", "dm1"),
        assertion("$.milestones", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0011"),
        assertion("$.totals.total", "equals", "2"),
    ])
    by_id["front.levels.deleted.the_deletion_is_reversible"]["note"] = (
        "The milestone is published again with `deleted: false` **explicitly**. The state of the "
        "deletion is the state of the newest entry that carries the mark, so everything comes back: "
        "the card, the ticket in the list, the count and the page. The anonymous viewer sees no card "
        "all the same, because the cap of the vitals cuts the cards; the count of the aggregates "
        "shows that the ticket is counted again."
    )
    expectations("front.levels.deleted.the_deleted_milestone_is_not_listed", [
        assertion("$.milestones", "array_length", 0),
        assertion("$.milestones", "array_excludes_slug", "dm1"),
        assertion("$.milestones", "array_excludes_slug", "dm2"),
    ])
    by_id["front.levels.deleted.the_deleted_milestone_is_not_listed"]["note"] = (
        "The anonymous viewer sees no card at all: the cap of the vitals cuts the cards of the "
        "milestones. The milestone whose payload carries `deleted: true` is not listed, and the "
        "milestone that is not deleted is not listed either, because the cap is below the cards."
    )
    expectations("front.levels.deleted.the_tickets_of_the_deleted_milestone_are_not_listed", [
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0011"),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0012"),
    ])
    expectations("front.levels.deleted.the_undeleted_milestone_is_listed", [
        assertion("$.milestones", "array_excludes_slug", "dm2"),
        assertion("$.items", "array_excludes_ticket", "LEVELS-0012"),
        assertion("$.totals.total", "equals", "1"),
    ])
    by_id["front.levels.deleted.the_undeleted_milestone_is_listed"]["note"] = (
        "The milestone that is not deleted is not listed for the anonymous viewer either: the cap "
        "of the vitals cuts the cards and the lists. Its ticket is counted in the aggregates, "
        "because the aggregates are the vitals."
    )
    return cases


def rewrite_front_cases(cases):
    """Rewrites the expectations of the anonymous cases of the front fixture.

    The anonymous cap is the vitals, so the lists of the tickets and the tree of the domains are
    empty for the anonymous viewer. The cases of the authenticated viewer are left as they are.
    """
    by_id = {sample["case_id"]: sample for sample in cases}

    def expectations(case_id, assertions):
        by_id[case_id]["expect"]["assertions"] = assertions

    # The page of a milestone carries the list of its tickets and its note, both of which the
    # vitals carry none of. The page of a milestone is therefore a 404 for the anonymous viewer.
    # The routing of the path is observed by the new cases of the authenticated viewer below.
    expectations("front.routing.milestone_is_the_final_segment", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.routing.milestone_is_the_final_segment"]["expect"]["status"] = 404
    by_id["front.routing.milestone_is_the_final_segment"]["note"] = (
        "A milestone resolves as the last segment of the path. The page of a milestone is below the "
        "cap of the vitals, so the anonymous viewer answers a 404. The routing itself is observed "
        "by the authenticated case of the same path."
    )
    expectations("front.routing.milestone_of_a_subdomain", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.routing.milestone_of_a_subdomain"]["expect"]["status"] = 404
    by_id["front.routing.milestone_of_a_subdomain"]["note"] = (
        "A milestone of a subdomain resolves as the last segment of the path of the subdomain. The "
        "page of a milestone is below the cap of the vitals, so the anonymous viewer answers a 404. "
        "The routing itself is observed by the authenticated case of the same path."
    )
    expectations("front.projection.milestone_view_holds_the_milestone", [
        assertion("$.code", "equals", "not_found"),
    ])
    by_id["front.projection.milestone_view_holds_the_milestone"]["expect"]["status"] = 404
    by_id["front.projection.milestone_view_holds_the_milestone"]["note"] = (
        "The card of a milestone and the list of the tickets are not carried by the vitals: the "
        "anonymous viewer is capped at the vitals, and the page of a milestone is below the cap, so "
        "the answer is a 404."
    )

    # The projection cases of the anonymous viewer: the public projection is the vitals now.
    expectations("front.projection.ticket_level_publishes", [
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "FRONT-0001"),
    ])
    by_id["front.projection.ticket_level_publishes"]["note"] = (
        "A rule of an individual ticket publishes that ticket, but the anonymous viewer is capped "
        "at the vitals, so the list of the tickets is empty. The ticket is counted in the "
        "aggregates, which are the vitals."
    )
    expectations("front.projection.label_level_publishes", [
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "FRONT-0002"),
    ])
    by_id["front.projection.label_level_publishes"]["note"] = (
        "A rule of a label publishes the ticket that carries the label. The anonymous viewer is "
        "capped at the vitals, so the list of the tickets is empty."
    )
    expectations("front.projection.milestone_level_publishes", [
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "FRONT-0003"),
    ])
    expectations("front.projection.domain_level_publishes", [
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "FRONT-0004"),
    ])
    expectations("front.projection.newest_rule_wins", [
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "FRONT-0006"),
    ])
    by_id["front.projection.newest_rule_wins"]["note"] = (
        "Two rules of the same subject are a setting change, not a conflict: the newest rule wins. "
        "FRONT-0006 carries an older `private` rule and a newer `public` rule of its own ticket, so "
        "it is published. The anonymous viewer is capped at the vitals, so the list of the tickets "
        "is empty all the same."
    )

    # The tree of the domains: the vitals carry no tree.
    expectations("front.projection.domain_view_holds_the_tree", [
        assertion("$.domains", "array_length", 0),
        assertion("$.domains", "array_excludes_slug", "sound"),
        assertion("$.domains", "array_excludes_slug", "emulator"),
        assertion("$.domains", "array_excludes_slug", "split-sound"),
    ])
    by_id["front.projection.domain_view_holds_the_tree"]["note"] = (
        "The tree of the domains is not carried by the vitals: the anonymous viewer is capped at "
        "the vitals, so the view of a domain holds no node of the tree."
    )
    expectations("front.projection.repository_view_holds_the_published_tree", [
        assertion("$.domains", "array_length", 0),
        assertion("$.domains", "array_excludes_slug", "sound"),
        assertion("$.domains", "array_excludes_slug", "emulator"),
        assertion("$.domains", "array_excludes_slug", "split-sound"),
    ])
    by_id["front.projection.repository_view_holds_the_published_tree"]["note"] = (
        "The tree of the domains is not carried by the vitals: the anonymous viewer is capped at "
        "the vitals, so the view of the repository holds no node of the tree."
    )
    # The authentication of the front: the public view is the vitals.
    expectations("front.authentication.anonymous_is_the_public_view", [
        assertion("$.complete", "equals", "false"),
        assertion("$.items", "array_length", 0),
        assertion("$.items", "array_excludes_ticket", "FRONT-0005"),
    ])
    by_id["front.authentication.anonymous_is_the_public_view"]["note"] = (
        "A request without a credential is the public view, whatever else it carries. The public "
        "view is the vitals now, so the list of the tickets is empty."
    )
    return cases


def front_routing_cases():
    """The new cases of the front fixture: the routing of the milestone, seen by the
    administrator.

    The page of a milestone is below the cap of the vitals, so the anonymous viewer answers a 404.
    The routing itself is still locked, and it is observed by the authenticated viewer, whose cap
    is the rule of the node.
    """
    return [
        {
            "case_id": "front.routing.the_milestone_resolves_for_the_authenticated_viewer",
            "case_type": "routing",
            "note": "A milestone resolves as the last segment of the path. The page of a milestone is "
                    "below the cap of the vitals, so the routing is observed by the authenticated "
                    "viewer, whose cap is the rule of the node.",
            "request": {
                "method": "GET",
                "path": "/front.mewmew/emulator/m6?format=json",
                "headers": {"authorization": "Bearer front-session-boss"},
            },
            "expect": {
                "status": 200,
                "assertions": [
                    assertion("$.target.kind", "equals", "milestone"),
                    assertion("$.target.path", "equals", "emulator/m6"),
                    assertion("$.target.milestone", "equals", "m6"),
                    assertion("$.target.domain_id", "equals", "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61"),
                ],
            },
        },
        {
            "case_id": "front.routing.the_milestone_of_a_subdomain_resolves_for_the_authenticated_viewer",
            "case_type": "routing",
            "note": "A milestone of a subdomain resolves as the last segment of the path of the "
                    "subdomain.",
            "request": {
                "method": "GET",
                "path": "/front.mewmew/emulator/sound/m18?format=json",
                "headers": {"authorization": "Bearer front-session-boss"},
            },
            "expect": {
                "status": 200,
                "assertions": [
                    assertion("$.target.kind", "equals", "milestone"),
                    assertion("$.target.path", "equals", "emulator/sound/m18"),
                    assertion("$.target.milestone", "equals", "m18"),
                    assertion("$.target.domain_id", "equals", "018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61"),
                ],
            },
        },
        {
            "case_id": "front.routing.the_milestone_is_not_a_parent_for_the_authenticated_viewer",
            "case_type": "routing",
            "note": "A milestone is only the last segment. A path that continues below a milestone "
                    "addresses nothing, because nothing hangs below a milestone. The anonymous "
                    "viewer answers a 404 for the page of a milestone all the same, so the routing "
                    "itself is observed by the authenticated viewer.",
            "request": {
                "method": "GET",
                "path": "/front.mewmew/emulator/m6/anything?format=json",
                "headers": {"authorization": "Bearer front-session-boss"},
            },
            "expect": {
                "status": 404,
                "assertions": [
                    assertion("$.code", "equals", "not_found"),
                ],
            },
        },
        {
            "case_id": "front.projection.the_milestone_view_holds_the_milestone_for_the_authenticated_viewer",
            "case_type": "projection",
            "note": "The view of a milestone holds the milestones of the milestone only, and the "
                    "list of the tickets of it.",
            "request": {
                "method": "GET",
                "path": "/front.mewmew/emulator/m6?format=json",
                "headers": {"authorization": "Bearer front-session-boss"},
            },
            "expect": {
                "status": 200,
                "assertions": [
                    assertion("$.milestones", "array_contains_slug", "m6"),
                    assertion("$.milestones", "array_excludes_slug", "m18"),
                    assertion("$.items", "array_contains_ticket", "FRONT-0001"),
                    assertion("$.items", "array_excludes_ticket", "FRONT-0004"),
                ],
            },
        },
    ]


def add_decided_items(document, items):
    """Adds the decided items to the `decided_items` block of a fixture document."""
    block = document.get("decided_items")
    if block is None:
        return
    existing = {item["id"] for item in block["items"]}
    for item in items:
        if item["id"] not in existing:
            block["items"].append(item)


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


def write(path, document):
    path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"updated {path.name}")


def bump_versions_and_manifest():
    """Puts every file of the fixture set at the version and recomputes the digests.

    The version is written into the manifest and into every file of the set, so that the two are
    always in step. The digest of every file is recomputed after the change, and the number of the
    cases of every file is counted from the file itself.
    """
    manifest_path = FIXTURES / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["conformance_version"] = VERSION

    for name, _ in MANIFEST_FILES:
        path = FIXTURES / name
        if not path.is_file():
            continue
        document = json.loads(path.read_text(encoding="utf-8"))
        document["conformance_version"] = VERSION
        path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    for entry in manifest["files"]:
        path = FIXTURES / entry["name"]
        entry["sha256"] = hashlib.sha256(path.read_bytes()).hexdigest()
        document = json.loads(path.read_text(encoding="utf-8"))
        entry["cases"] = len(document.get("cases", [])) + len(document.get("domain_frozen_cases", []))
        print(f"digest {entry['name']}: {entry['sha256']} ({entry['cases']} cases)")

    manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"manifest version {VERSION}")


def main() -> int:
    # The levels fixture.
    levels_path = FIXTURES / "front.levels.golden.json"
    levels = json.loads(levels_path.read_text(encoding="utf-8"))
    levels["conformance_version"] = VERSION
    levels["setup"]["body"]["entries"].extend(new_setup_entries())
    rewrite_levels_cases(levels["cases"])
    levels["cases"].extend(vitals_group())
    levels["cases"].extend(stages_group())
    levels["disclosure_levels_note"] = (
        "The ladder of the levels, from the most closed to the most open. Several rules for the "
        "same subject are a setting change: the newest rule wins. The anonymous viewer is capped "
        "at `full_closed` (the vitals), and the account without a stage is capped the same way "
        "(the boss ruling of 2026-12-16)."
    )
    add_decided_items(levels, DECIDED_ITEMS)
    write(levels_path, levels)

    # The front fixture.
    front_path = FIXTURES / "front.golden.json"
    front = json.loads(front_path.read_text(encoding="utf-8"))
    front["conformance_version"] = VERSION
    rewrite_front_cases(front["cases"])
    front["cases"].extend(front_routing_cases())
    add_decided_items(front, DECIDED_ITEMS)
    write(front_path, front)

    # The version of the whole set and the digests of the manifest.
    bump_versions_and_manifest()

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
