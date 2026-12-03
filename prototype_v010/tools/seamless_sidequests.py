"""Optional everyday quests for the connected world, using native field actions.

Geometry owns placement: quest_points[realm] maps giver/site[/site2] to XYZ
tuples. No movement, combat, boss prerequisites or hero/job mutations occur here.
The caller may merge a giver's actions into the same named town resident.
"""
from __future__ import annotations

import json
from pathlib import Path

from campaign_data import SUPPLY_IDS
from entity_authoring import action, ask, branch, cond_flag, cond_number, entity, flag, say


CANON = Path(__file__).resolve().parents[2] / "canon"
QUESTS = json.loads((CANON / "SEAMLESS_SIDEQUESTS.json").read_text(encoding="utf-8"))
REALMS = tuple(QUESTS)
ANSWER = "THS_SideQuest_Response"
OUTFITS = {
    "giver": "Npc_WandererFemaleA", "worker": "Npc_WandererMaleC",
    "guard": "Npc_WandererMaleC", "scholar": "Npc_ShrineMan",
    "woman": "Npc_WandererFemaleA", "artisan": "Npc_WandererMaleC",
    "elder_woman": "Npc_WandererFemaleA", "sailor": "Npc_WandererMaleC",
}


def state(realm, name):
    return f"THS_SideQuest_{realm}_{name}"


def menu(prompt, options):
    """Answers are native NPC-local Scope 0 numbers, reset per conversation."""
    branches = []
    for answer, (_, steps) in reversed(list(enumerate(options, 1))):
        branches = [branch(cond_number(ANSWER, answer), steps, branches)]
    return [ask(prompt, [(label, n) for n, (label, _) in enumerate(options, 1)] + [("Leave", 0)], ANSWER),
            *branches]


def return_hint(realm):
    q = QUESTS[realm]
    return f"Return to {q['giver']} at {q['giver_building']} to report."


def all_flags(realm, names, yes, no):
    for name in reversed(names):
        yes = [branch(cond_flag(state(realm, name)), yes, no)]
    return yes


def reward(realm, alternate=False):
    q = QUESTS[realm]
    # Set Done before rewards so revisits cannot repeat either payout.
    return [flag(state(realm, "Done")), say(q.get("report2", q["report"]) if alternate else q["report"]),
            action(8, {"LootType": 3, "LootValue": q["gold"], "Count": 1, "Redirect": True}),
            action(8, {"LootType": 1, "LootValue": SUPPLY_IDS[q["supply"]], "Count": q["count"], "Redirect": True})]


def giver_steps(realm):
    q = QUESTS[realm]
    kind = q["kind"]
    if kind in ("survey", "comparison"):
        finish = menu(q["prompt"], [(q["choices"][0], reward(realm)),
                                     (q["choices"][1], [say(q["retry"])])])
    elif kind == "evidence_choice":
        finish = menu(q["prompt"], [(q["choices"][0], reward(realm)),
                                     (q["choices"][1], [flag(state(realm, "ChoiceB")), *reward(realm, True)])])
    elif kind == "visit_choice":
        finish = [branch(cond_flag(state(realm, "ChoiceB")), reward(realm, True), reward(realm))]
    else:
        finish = reward(realm)
    needed = (["Worked"] if kind in ("repair", "delivery_choice", "visit_choice") else
              ["Evidence", "Evidence2"] if "site2" in q else ["Evidence"])
    active = all_flags(realm, needed, finish, [say(q["accepted"])])
    offer = menu(q["offer"], [
        ("I'll help", [flag(state(realm, "Accepted")), say(q["accepted"])]),
        ("Maybe later", [say(q["declined"])])])
    return [branch(cond_flag(state(realm, "Done")), [say(q["completed"])],
                   [branch(cond_flag(state(realm, "Accepted")), active, offer)])]


def site_steps(realm, second=False):
    q = QUESTS[realm]
    kind = q["kind"]
    evidence_flag = "Evidence2" if second else "Evidence"
    text = q["evidence2"] if second else q["evidence"]
    if kind in ("repair", "delivery_choice", "visit_choice"):
        first = [flag(state(realm, "Worked")), say(q["work_done"])]
        if kind == "repair":
            other = [say(q["retry"])]
        else:
            other = [flag(state(realm, "ChoiceB")), flag(state(realm, "Worked")), say(q["work_done2"])]
        work = [say(text), *menu(q["prompt"], [(q["choices"][0], first), (q["choices"][1], other)])]
        active = [branch(cond_flag(state(realm, "Worked")), [say(return_hint(realm))], work)]
    else:
        active = [say(text), flag(state(realm, evidence_flag))]
    before = f"{q['site2_name'] if second else q['site_name']}: ask {q['giver']} at {q['giver_building']} about {q['title']} first."
    return [branch(cond_flag(state(realm, "Done")), [say(q["completed"])],
                   [branch(cond_flag(state(realm, "Accepted")), active, [say(before)])])]


def sidequest_entities(world):
    """Build actors in stable region order; missing placement fails explicitly."""
    records = []
    for index, realm in enumerate(REALMS):
        q = QUESTS[realm]
        roles = [("giver", q["giver"], "giver", giver_steps(realm)),
                 ("site", q["site_name"], q["site_role"], site_steps(realm))]
        if "site2" in q:
            roles.append(("site2", q["site2_name"], q["site2_role"], site_steps(realm, True)))
        for offset, (role, name, outfit, steps) in enumerate(roles):
            point = tuple(world.quest_points[realm][role])
            if len(point) != 3:
                raise ValueError(f"{realm}/{role} needs an XYZ placement")
            record = entity(107000 + index * 10 + offset, point, state(realm, role), name,
                            [action(0), *steps, action(2)], f"Actor/{OUTFITS[outfit]}", world.biome_at(*point))
            destination = q["giver_building"] if role == "giver" else q["site2"] if role == "site2" else q["site"]
            record["Comments"] = f"Optional side quest: {q['title']} / {destination} / {role}"
            records.append(record)
    return records


def add_sidequests(world, entities):
    """Append new actors, rejecting duplicate native IDs/keys; return additions."""
    additions = sidequest_entities(world)
    old_ids = {row["ID"] for row in entities}
    old_keys = {row["NpcData"]["Key"] for row in entities if row.get("NpcData")}
    if any(row["ID"] in old_ids or row["NpcData"]["Key"] in old_keys for row in additions):
        raise ValueError("Optional side quests already exist or their native IDs are occupied")
    entities.extend(additions)
    return additions


REPLAY = {}
for _realm, _q in QUESTS.items():
    _visits = [(state(_realm, "giver"), (1,))]
    _visits.append((state(_realm, "site"), (1,) if _q["kind"] in ("repair", "delivery_choice", "visit_choice") else ()))
    if "site2" in _q:
        _visits.append((state(_realm, "site2"), ()))
    _visits.append((state(_realm, "giver"), (1,) if _q["kind"] in ("survey", "comparison", "evidence_choice") else ()))
    REPLAY[_realm] = tuple(_visits)
