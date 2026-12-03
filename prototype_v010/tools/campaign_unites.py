"""Active-party Unite metadata and optional regional clues."""
from __future__ import annotations

import json
from collections import Counter

from campaign_data import CANON, lore, outer_flag, seal_flag
from campaign_region_quests import state as activity_state
from campaign_reunion import HERO_IDS, narration, recruit_flag
from entity_authoring import action, branch, cond_flag, entity, say
from terrain_art import SEA
from world_preview import FLOOR, REALMS, coord, neighbors


ABILITY_BASE = 2300
TUTOR_BASE = 104100
PROFILES = frozenset(("team_heal_cleanse", "physical_single", "physical_all", "magic_single",
                      "magic_all", "party_guard", "party_power", "physical_suppress"))
HUBS = {realm["name"]: realm["destinations"][0] for realm in REALMS}
HOMES = {row["job_id"]: row for row in json.loads((CANON / "HERO_ORIGIN_STARTS.json").read_text(encoding="utf-8"))}


def load_unites():
    """Bind stable native IDs and encode the party rule in ability Comments."""
    source = json.loads((CANON / "HERO_UNITES.json").read_text(encoding="utf-8"))
    slots = sorted(source, key=lambda row: row["slot"])
    if [row["slot"] for row in slots] != list(range(10)) or len({row["name"] for row in slots}) != 10:
        raise ValueError("Unites require ten distinct stable slots and ability names")
    if Counter(len(row["heroes"]) for row in slots) != {2: 6, 3: 4}:
        raise ValueError("Unites require six pairs and four trios")
    if Counter(hero for row in slots for hero in row["heroes"]) != Counter(HERO_IDS.keys()):
        raise ValueError("Every canonical hero must appear in exactly one Unite")

    realms = lore()["realms"]
    results = []
    for row in slots:
        slot = row["slot"]
        realm = row["realm"]
        states = (activity_state(realm, "Done"), outer_flag(realms[realm]), seal_flag(realm))
        if row["requires"] not in states or row["profile"] not in PROFILES or not 6 <= row["participant_mp"] <= 10:
            raise ValueError(f"Invalid ability profile, MP, or story state for {row['name']}")
        technique_key = f"THS_UNITE_{slot:02d}"
        jobs = tuple(HERO_IDS[name] for name in row["heroes"])
        comments = f"THS_UNITE|{technique_key}|{','.join(map(str, jobs))}|PARTY"
        results.append({**row, "flag": technique_key, "ability_id": ABILITY_BASE + slot,
                        "jobs": jobs, "comments": comments, "tutor_key": f"THS_UniteTutor_{slot:02d}"})
    return tuple(results)


def team_name(heroes):
    if len(heroes) == 2:
        return " and ".join(heroes)
    return f"{', '.join(heroes[:-1])}, and {heroes[-1]}"


def guide_location(row):
    return f"{row['tutor']} in {HUBS[row['realm']]}"


def guide_steps(row, *, at_tutor=False):
    team = team_name(row["heroes"])
    steps = [
        say(f"{row['name']}. {row['effect']} Each participant spends {row['participant_mp']} MP."),
        say(f"With {team} in the active party, look under any participant's primary job abilities in battle."),
        *(branch(cond_flag(recruit_flag(job), False),
                 [say(f"Recruit {hero} at {HOMES[job]['site']} in {HOMES[job]['realm']}.")])
          for hero, job in zip(row["heroes"], row["jobs"], strict=True)),
    ]
    if at_tutor:
        steps.append(branch(cond_flag(row["requires"]), [narration(row["scene"][-1])]))
    else:
        steps.append(say(f"For local stories, speak to {guide_location(row)}."))
    return steps


def unite_journal(realm):
    """Show each local Unite's participants, effect, and battle menu location."""
    return [step for row in load_unites() if row["realm"] == realm for step in guide_steps(row)]


def unite_events(world, occupied):
    """Keep local guides on their established tiles with read-only dialogue."""
    occupied.update(site["point"] for site in world.sites)
    scenes = []

    def clear(point):
        x, z = point
        return (point in world.surface and world.surface[point][1] != SEA and point not in world.props
                and all(world.voxel(x, y, z) & 255 == 0 for y in range(FLOOR + 1, FLOOR + 4)))

    for row in load_unites():
        realm = row["realm"]
        x, z = world.realm_centers[realm]
        candidates = [(x + dx, z + dz) for dx in range(-7, 8) for dz in range(-7, 8) if 3 <= abs(dx) + abs(dz) <= 8]
        candidates.sort(key=lambda point: (point in world.routes, (point[0] - x) ** 2 + (point[1] - z) ** 2, point))
        point = next((point for point in candidates if point not in occupied and clear(point)
                      and world.safe_settlement(point) and any(p not in occupied and clear(p) for p in neighbors(point))), None)
        if point is None:
            raise ValueError(f"No approachable settlement tile for {row['tutor']}")
        occupied.add(point)
        steps = [action(0), *guide_steps(row, at_tutor=True), action(2)]
        actor = entity(TUTOR_BASE + row["slot"], tuple(coord(point).values()), row["tutor_key"], row["tutor"],
                       steps, f"Actor/{row['outfit']}", world.biome_at(*point))
        actor["Comments"] = f"Optional Unite clue for {row['name']} in {HUBS[realm]}."
        scenes.append(actor)
    return scenes
