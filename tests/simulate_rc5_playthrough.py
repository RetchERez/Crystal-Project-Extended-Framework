"""Replay Hollow Star quest actions and flat routes using a native combat trace."""
import argparse
from collections import Counter, deque
import csv
from functools import cache
import hashlib
import json
from pathlib import Path
from random import Random
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "prototype_v010/tools"))
from campaign_data import (
    FINALE_OPEN, FINALE_WON, QUEST, SCROLL_ID, SEAL_COUNT, STARTING_GOLD,
    chart_id, lore, outer_veteran_id, read_database, relic_id,
)
from campaign_events import REINFORCED_OUTER
from campaign_headquarters import UPGRADES
from campaign_player import CLASS_GROUPS, PLAYER_COMMITTED, PLAYER_GENDER, PLAYER_NAMED, REQUEST_NAME
from campaign_region_quests import REPLAY as ACTIVITIES, required_activity, state as activity_state
from campaign_unites import load_unites
from travel_overworld import CLEAR_PLAIN, SEA, SKY_UNLOCKED, TRAVEL_FLOOR
from voxel_world import WorldVoxelData


def coords(row):
    return tuple(row[axis] for axis in "XYZ")


def require(condition, message):
    if not condition:
        raise ValueError(message)


class Replay:
    def __init__(self, mod, world, battles, *, stock_items=None, active_jobs=(), growth=()):
        self.world = world
        self.native_flags = mod.get("Version") in ("1.0", "1.0.0", "1.0.1")
        self.width = (max(x for x, _ in world.index) + 1) * 16
        self.npcs = {
            row["NpcData"]["Key"]: row for row in mod["Entities"]
            if row.get("NpcData") and row["NpcData"].get("Key")
        }
        self.sparks = [row for row in mod["Entities"] if row.get("SparkData")]
        self.caches = [row for row in mod["Entities"] if row.get("TreasureData")]
        self.items = {**(stock_items or {}), **{row["ID"]: row for row in mod["Items"]}}
        self.equipment = {row["ID"]: row for row in mod["Equipment"]}
        monsters = {row["ID"]: row for row in mod["Monsters"]}
        self.troop_gold = {
            row["ID"]: sum(monsters[member["MonsterID"]]["Money"] for member in row["Members"])
            for row in mod["Troops"]
        }
        self.flags = {}
        self.variables = {}
        self.loot = Counter()
        self.shop = {}
        self.stock_seen = set()
        self.caches_opened = set()
        self.gold = 0
        self.inns = 0
        self.steps = Counter()
        self.mount = 0
        self.music_override = None
        self.last_battle = False
        self.battles = iter(battles)
        self.growth = iter(growth)
        self.shop_level = 1
        self.active_jobs = set(active_jobs)
        self.party_unite_mode = False
        self.party_unites = []
        for ability in mod.get("Abilities", ()):
            marker = (ability.get("Comments") or "").split("|")
            if len(marker) == 4 and marker[0] == "THS_UNITE" and marker[3] == "PARTY":
                self.party_unite_mode = True
                if set(map(int, marker[2].split(","))) <= self.active_jobs:
                    self.party_unites.append(ability["Name"].removeprefix("Unite - "))
        self.random = Random(13471)
        self.log = []
        x, y, z = coords(mod["System"]["TeleportPoints"][0]["Coord"])
        self.pos = (x, y, z - 1)
        for row in mod["System"]["StartingLoot"]:
            self.reward(row["LootType"], row["LootID"], row["LootQuantity"])
        self.record("new_game", arrival=self.pos)

    def record(self, event, **fields):
        self.log.append(dict(event=event, **fields))

    @cache
    def layer(self, x, y, z):
        try:
            return self.world.slice_values(x, z, y)[1]
        except KeyError:
            return (0,) * 4096

    def voxel(self, x, y, z):
        index = ((x % 16) * 16 + y % 16) * 16 + z % 16
        return self.layer(x // 16, y // 16, z // 16)[index] & 255

    @cache
    def open_tile(self, position, ship):
        x, y, z = position
        floor = self.voxel(x, y - 1, z)
        ground = floor == SEA if ship else floor not in (SEA, 0)
        return ground and all(not self.voxel(x, y + dy, z) for dy in range(3))

    def neighbors(self, position):
        x, y, z = position
        for dx, dz in ((0, -1), (-1, 0), (1, 0), (0, 1)):
            yield (x + dx) % self.width, y, (z + dz) % self.width

    def route(self, destination, near=False, avoid=frozenset()):
        ship = self.mount == 5
        require(self.mount in (0, 5), "Walking or sailing requires a ground or ship position")
        require(destination[1] == self.pos[1] and self.open_tile(self.pos, ship),
                f"Cannot start route from {self.pos} to {destination} on mount {self.mount}")
        goals = set(self.neighbors(destination)) if near else {destination}
        previous = {self.pos: None}
        queue = deque([self.pos])
        while queue:
            point = queue.popleft()
            if point in goals:
                route = [point]
                while previous[point] is not None:
                    point = previous[point]
                    route.append(point)
                route.reverse()
                return route
            for neighbor in self.neighbors(point):
                if neighbor not in previous and neighbor not in avoid and self.open_tile(neighbor, ship):
                    previous[neighbor] = point
                    queue.append(neighbor)
        return []

    def walk(self, destination, near=False):
        route = self.route(destination, near=near)
        require(route, f"No flat route from {self.pos} to {destination} (mount {self.mount})")
        self.pos = route[-1]
        self.steps["ship" if self.mount == 5 else "walk"] += len(route) - 1
        for a, b in zip(route, route[1:]):
            if abs(b[0] - a[0]) > 1 or abs(b[2] - a[2]) > 1:
                self.steps["wrap_x" if abs(b[0] - a[0]) > 1 else "wrap_z"] += 1

    def condition(self, rule):
        kind, data = rule["ConditionType"], rule["Data"]
        if kind == 0:
            value = True
        elif kind == 22:
            value = self.last_battle
        elif kind == 3:
            value = self.flags.get(data["VariableKey"], False)
            if not self.native_flags:
                value = value == data["Flag"]
        elif kind == 4:
            value = self.variables.get((data["Scope"], data["VariableKey"]), 0) == data["Number"]
        elif kind == 12:
            value = self.shop_level >= data['Count']
        else:
            raise ValueError(f"Unsupported condition {rule}")
        return value != rule["IsNegation"]

    def reward(self, kind, identifier, count):
        if kind == 3:
            self.gold += count
        else:
            item = self.items.get(identifier, {}) if kind == 1 else self.equipment[identifier]
            cap = item.get("MaxCapacity") or 999
            cap = 1 if item.get("IsOneOnly") else cap
            self.loot[kind, identifier] = min(cap, self.loot[kind, identifier] + count)

    def buy(self, kind, identifier):
        before = self.loot[kind, identifier]
        price = self.shop[kind, identifier]
        if price > self.gold:
            return False
        self.reward(kind, identifier, 1)
        if self.loot[kind, identifier] == before:
            return False
        self.gold -= price
        self.record("purchase", name=(self.items if kind == 1 else self.equipment)[identifier]["Name"],
                    price=price, remaining_gold=self.gold)
        return True

    def fight(self, troop):
        slot, level, attempt, won, turns, combat_gold, name = next(self.battles)
        expected = 1902 + 10 * (slot // 2) + slot % 2 if slot < 16 else 1990 + slot - 16
        if slot < 16 and slot % 2 == 0 and self.flags.get(REINFORCED_OUTER):
            expected = outer_veteran_id(slot // 2)
        require(troop == expected, f"Combat sequence expected troop {expected} for {name}, received {troop}")
        self.last_battle = won
        if won:
            self.gold += self.troop_gold[troop]
            self.shop_level = max(self.shop_level, next(self.growth, level))
        self.record("battle", name=name, troop=troop, slot=slot, level=level, attempt=attempt, won=won,
                    enemy_turns=turns - int(won), combat_model_gold=combat_gold)

    def fight_spark(self, spark):
        self.walk(coords(spark["Coord"]))
        data = spark["SparkData"]
        self.fight(data["TroopPages"][0]["TroopID"])
        key = data["SetGlobalFlagOnVictory"]
        if self.last_battle and key:
            self.flags[key] = data["GlobalFlagOnVictoryIsTrue"]

    def npc_visible(self, key):
        return any(self.condition(outfit["Condition"]) for outfit in self.npcs[key]["NpcData"]["Outfits"])

    def talk(self, key, *answers):
        row = self.npcs[key]
        position = coords(row["Coord"])
        self.walk(position, near=True)
        npc = row["NpcData"]
        require(self.npc_visible(key), f"Hidden NPC {key}")
        page = next(page for page in npc["Pages"] if self.condition(page["Condition"]))
        self.shop = {}
        self.last_battle = False
        self.variables = {key: value for key, value in self.variables.items() if key[0] != 0}
        self.record("talk", key=key, position=position, answers=answers)
        choices = deque(answers)

        def run(actions):
            for action in actions:
                kind, data = action["ActionType"], action["Data"]
                if kind == 3:
                    branch = "True" if self.condition(data["Condition"]) else "False"
                    run(data[f"ConditionActions{branch}"])
                elif kind in (1, 61, 65):
                    self.record("dialogue", text=data["Message"])
                elif kind == 5:
                    for stock in data["Stock"]:
                        if self.condition(stock["Condition"]):
                            pair = (stock["LootType"], stock["LootValue"])
                            record = (self.items if pair[0] == 1 else self.equipment)[pair[1]]
                            self.shop[pair] = record["Cost"] * stock["CostRate"] // 100
                    self.stock_seen |= self.shop.keys()
                elif kind == 6:
                    self.flags[data["VariableKey"]] = data["Flag"]
                elif kind in (7, 16):
                    name = (data["Scope"], data["VariableKey"])
                    value = data["Number"]
                    if data["VariableType"] == 3:
                        value = self.random.randint(1, value)
                    self.variables[name] = value if kind == 7 else self.variables.get(name, 0) + value
                elif kind == 8:
                    count = data["LootValue"] * data["Count"] if data["LootType"] == 3 else data["Count"]
                    self.reward(data["LootType"], data["LootValue"], count)
                elif kind == 14:
                    values = [
                        item["AnswerVariableValue"] for item in data["Choices"]
                        if self.condition(item["Condition"])
                    ]
                    require(bool(choices) and choices[0] in values, f"{key} offers {values}; queued {list(choices)}")
                    answer = choices.popleft()
                    picked = next(choice for choice in data["Choices"] if choice["AnswerVariableValue"] == answer)
                    require(not picked["IsCostOfItem"] and self.gold >= picked["Cost"],
                            f"{key} cannot afford this choice")
                    self.gold -= picked["Cost"]
                    self.variables[0, data["AnswerVariableKey"]] = answer
                elif kind == 15:
                    self.inns += 1
                elif kind == 26:
                    self.mount = data["MountType"]
                elif kind == 27:
                    self.fight(data["TroopID"])
                elif kind in (38, 40):
                    self.music_override = data['TrackCue'] if kind == 38 else None
                    self.record("music_override" if kind == 38 else "music_revert", cue=data.get("TrackCue") if data else None)
                elif kind == 51:
                    self.pos = tuple(a + b for a, b in zip(position, coords(data["Offset"])))
                    self.record("transition", arrival=self.pos)
                elif kind == 48:
                    require(data["NpcKey"] == key and data["RefreshCurrentOutfit"] and not self.npc_visible(key),
                            f"Departure refresh left {key} visible")
                    self.record("companion_departed" if key.startswith('HS_Hero_') else "npc_departed", key=key)
                elif kind not in (0, 2, 52):
                    raise ValueError(f"Unhandled NPC action {kind} on {key}")

        run(page["Actions"])
        require(self.music_override is None, f"{key} left a battle music override active")
        require(not choices, f"{key} did not offer {list(choices)}")

    def collect(self, treasure):
        identifier = treasure["ID"]
        require(identifier not in self.caches_opened, f"Repeated cache {identifier}")
        self.walk(coords(treasure["Coord"]), near=True)
        data = treasure["TreasureData"]
        count = data["LootValue"] if data["LootType"] == 3 else 1
        self.reward(data["LootType"], data["LootValue"], count)
        self.caches_opened.add(identifier)
        self.record("cache", name=treasure["Comments"], coord=coords(treasure["Coord"]))

    def land(self, x, z):
        y = TRAVEL_FLOOR + 1
        require(self.mount == 3, "Owl must be mounted")
        self.steps["flight"] += abs(self.pos[0] - x) + abs(self.pos[2] - z)
        self.pos = (x, y, z)
        allowed = self.voxel(x, y - 1, z) == CLEAR_PLAIN and self.open_tile(self.pos, False)
        self.record("owl_landing", position=self.pos, tile=self.voxel(x, y - 1, z), accepted=allowed)
        if allowed:
            self.mount = 0
        return allowed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path)
    parser.add_argument("battle_trace", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--ending", choices=("record", "new"), default="record")
    parser.add_argument("--recruitment", choices=("party", "all", "late"), default="party")
    parser.add_argument("--mod-json", type=Path, help="Replay a staged candidate with the installed world")
    parser.add_argument("--world-path", type=Path, help="Replay a staged candidate world")
    parser.add_argument("--player-appearance", type=int, choices=(0, 1), default=0,
                        help="Modeled protagonist appearance for RC10, with 0 for Hero or 1 for Heroine")
    parser.add_argument("--player-class", type=int, choices=range(24),
                        help="Class of the RC10 protagonist when TRACE_PARTY begins with hero ID 24")
    args = parser.parse_args()
    content = args.game / "Content"
    default_mod = content / "Mods/The Hollow Star v1.0.json"
    if not default_mod.is_file():
        default_mod = content / "Mods/The Hollow Star v0.10.json"
    mod_path = args.mod_json or default_mod
    mod = json.loads(mod_path.read_text(encoding="utf-8-sig"))
    release_v10 = mod.get("Version") == "1.0"
    upgraded_headquarters = mod.get("Version") in ("1.0", "1.0.1")
    world = WorldVoxelData(args.world_path or content / "Worlds/hollowstar.dat")
    rows = list(csv.reader(args.battle_trace.read_text(encoding="utf-8-sig").splitlines()))
    party = [int(value) for row in rows if row and row[0] == "TRACE_PARTY" for value in row[1:]]
    battles = [
        (int(slot), int(level), int(attempt), won == "True", int(turns), int(gold), ",".join(name))
        for marker, slot, level, attempt, won, turns, gold, *name in (r for r in rows if r and r[0] == "TRACE_BATTLE")
    ]
    require(len(party) == 4 and len(set(party)) == 4 and len(battles) >= 20, "Incomplete combat trace")
    named_opening = any((row["NpcData"] or {}).get("Key") == "HS_ClassTrainer" for row in mod["Entities"])
    companions = party[1:] if named_opening else party
    player_job = party[0] if args.player_class is None else args.player_class
    require(not named_opening or 0 <= player_job < 24, "Pass --player-class when TRACE_PARTY begins with hero ID 24")
    growth = [int(row[1]) for row in rows if row and row[0] == 'TRACE_GROWTH']
    replay = Replay(mod, world, battles, stock_items=read_database(args.game, "item"), active_jobs=companions, growth=growth)
    story = lore()
    realms = list(story["realms"])
    talk = replay.talk
    safe_biomes = {158, 183, *range(167, 175)}
    require(not any(row["BiomeID"] in safe_biomes for row in replay.sparks), "Encounter in a safe settlement")
    require(all(replay.open_tile(coords(spark["Coord"]), False) for spark in replay.sparks),
            "A released roaming encounter stands on blocked terrain")
    talk("HS_StartingTownGate")
    reserve = [job for job in range(24) if job not in companions]
    if upgraded_headquarters:
        replay.flags.update({PLAYER_NAMED: True, PLAYER_COMMITTED: True, "HS_TitleArrival": True})
        replay.variables[2, PLAYER_GENDER] = args.player_appearance
        replay.record("modeled_title_creation", hero_id=24, appearance=args.player_appearance, job=player_job)
        talk("HS_Ledger")
        require(not replay.flags["HS_TitleArrival"], "The Lantern Court arrival greeting did not play")
    elif named_opening:
        talk("HS_Ledger", 1 + args.player_appearance)
        require(replay.variables.get((2, PLAYER_GENDER)) == args.player_appearance, "Wrong appearance before name entry")
        require(replay.flags.get(REQUEST_NAME) and not replay.flags.get(PLAYER_COMMITTED),
                "Lantern Court must request the native name entry before class selection")
        # This replay executes authored dialogue and walks field voxels. Native name entry
        # and class creation have separate executable probes, so represent their callbacks here.
        replay.flags[REQUEST_NAME] = False
        replay.flags[PLAYER_NAMED] = True
        replay.record("modeled_player_name_confirmation", hero_id=24, appearance=args.player_appearance)
        player_class = next(job["Name"] for job in mod["Jobs"] if job["ID"] == player_job)
        group, course = next((group, names.index(player_class) + 1)
                             for group, (_, names) in enumerate(CLASS_GROUPS, 1) if player_class in names)
        talk("HS_Ledger", 5, group, course)
        class_flag = f"HS_PlayerClass_{player_job:02d}"
        require(replay.flags.get(class_flag), f"Origin Guide did not request class {player_class}")
        replay.flags[class_flag] = False
        replay.flags[PLAYER_COMMITTED] = True
        replay.record("modeled_player_class_assigned", hero_id=24, slot=0, job=player_job)
        require(not any(replay.flags.get(f"HS_Recruited_{job:02d}") for job in range(24)),
                "Creating the protagonist must not recruit any of the 24 named companions")
    else:
        talk("HS_Ledger")
        talk(f"HS_Hero_{party[0]:02d}", 1)
        talk("HS_Ledger", 1)
        for job in party[1:]:
            talk(f"HS_Hero_{job:02d}", 1)
        require(all(replay.flags[f"HS_Recruited_{job:02d}"] for job in party), "Four distinct recruits did not join")
        if args.recruitment != "party":
            count = len(reserve) if args.recruitment == "all" else len(reserve) - 1
            for job in reserve[:count]:
                talk(f"HS_Hero_{job:02d}", 1)
    for resident in range(4):
        if resident == 0:
            talk("HS_CourtResident_0", 1)
        elif resident == 1 and release_v10:
            talk("HS_CourtResident_1", 0)
        else:
            talk(f"HS_CourtResident_{resident}")
    archive = "THS_ItemArchive" in replay.npcs
    if archive:
        for key in ("THS_ItemArchive", "THS_Armory"):
            talk(key)
            require(not replay.shop, f"{key} opens before the finale")
    talk("HS_StartingTownGate", 1)
    talk("THS_TravelEntry_0", 1)
    moving_companions = "HS_GaiaCompanion_00" in replay.npcs
    if moving_companions:
        require(not any(replay.npc_visible(f"HS_GaiaCompanion_{job:02d}") for job in range(24)),
                "An unrecruited companion appears at headquarters")
        talk(f"HS_Hero_{companions[0]:02d}")
        require(not replay.flags.get(f"HS_Recruited_{companions[0]:02d}"), "Recruitment opened before Nan's charge")
    talk("HS_HeadquartersSteward", 1)
    if archive:
        talk("THS_Archive_Index")
    provisions = STARTING_GOLD if upgraded_headquarters else 142
    require(replay.flags[QUEST] and replay.gold == 10 + provisions, "Quest provisions differ from combat setup")
    def recruit(job):
        talk(f"HS_Hero_{job:02d}", 1)
        if moving_companions:
            require(not replay.npc_visible(f"HS_Hero_{job:02d}") and replay.npc_visible(f"HS_GaiaCompanion_{job:02d}"),
                    f"Companion {job} did not move to Gaia's Spear")

    if named_opening:
        for slot, job in enumerate(companions, 1):
            recruit(job)
            require(replay.flags.get(f"HS_Recruited_{job:02d}"), f"Regional companion {job} did not join")
            replay.record("modeled_active_companion", hero_id=job, slot=slot)
        if args.recruitment != "party":
            count = len(reserve) if args.recruitment == "all" else len(reserve) - 1
            for job in reserve[:count]:
                recruit(job)
        if moving_companions:
            for job in companions:
                talk(f"HS_GaiaCompanion_{job:02d}")
    talk("HS_HeadquartersSteward", 2)
    if release_v10:
        require(not replay.shop, "Nan should refer players to an outfitter")
        talk("HS_HeadquartersSteward", 4)
        talk("HS_CourtResident_1", 1)
    require(replay.buy(1, 1800), "The opening outfitter could not sell a Field Tonic")
    require(replay.buy(2, min(key[1] for key in replay.shop if key[0] == 2)), "Could not buy starter equipment")
    regional_activities = "THS_KeepersLedger" in replay.npcs
    has_scrolls = SCROLL_ID in replay.items
    catalog = load_unites() if "THS_UniteTutor_00" in replay.npcs else ()
    if regional_activities:
        require(len(replay.shop) == 23 and (1, 1803) not in replay.shop,
                "The opening outfitter is missing standard gear or includes advanced supplies")
        if has_scrolls:
            require(replay.loot[1, SCROLL_ID] == 4 and replay.shop[1, SCROLL_ID] == 10,
                    "The starter Ninja scrolls are missing or unaffordable")
    if release_v10:
        talk("HS_StartingTownGate", 1)
        talk("THS_TravelEntry_0", 1)
    if replay.party_unite_mode:
        replay.record("party_unites_at_start", party=party, unites=replay.party_unites)
        first = len(replay.log)
        talk("HS_HeadquartersSteward", 6, realms.index("Bellsunder") + 1)
        require(any("Accompanist Della in Hymnfall" in row.get("text", "") for row in replay.log[first:]),
                "The opening Unite journal did not identify the first lesson and its location")
    talk("HS_HeadquartersSteward", 3)
    talk("THS_TravelExit_0", 1)
    talk("THS_OwlRoost_0")
    require(replay.mount == 0, "Owl is available before four seals")
    talk("THS_TravelEntry_1", 1)
    talk("THS_HeartDoor")
    talk("THS_TravelExit_1", 1)

    # A continuous voyage crosses both seams, then boards and moors at every harbor.
    talk("THS_TravelPier_0", 1)
    height = TRAVEL_FLOOR + 1
    for x, z in ((0, 0), (255, 0), (255, 255)):
        replay.walk((x, height, z))
    for dock in (1, 2, 3, 0):
        talk(f"THS_TravelPier_{dock}", 3)
        require(replay.mount == 0 and replay.open_tile(replay.pos, False), f"Dock {dock} leaves the party stranded")
        if dock:
            talk(f"THS_TravelPier_{dock}", 1)
    require(replay.steps["wrap_x"] and replay.steps["wrap_z"], "Ship did not cross both world seams")

    files = args.game / "HollowStarPatch"
    with (files / "Travel_Destinations.csv").open(encoding="utf-8-sig", newline="") as source:
        destinations = {
            (row["Realm"], row["Type"]): index for index, row in enumerate(csv.DictReader(source))
            if row["Realm"]
        }
    visited_dungeons = set()
    landed = False
    with (files / "World_Local_Maps.csv").open(encoding="utf-8-sig", newline="") as source:
        charts = {row["Key"]: int(row["Biome ID"]) for row in csv.DictReader(source)}

    def visit_caches(biome):
        for cache in replay.caches:
            if cache["BiomeID"] == biome and cache["ID"] not in replay.caches_opened:
                replay.collect(cache)

    def teach_unites(realm):
        if replay.party_unite_mode:
            return
        for unite in catalog:
            if unite["realm"] != realm or replay.flags.get(unite["flag"]) or not replay.flags.get(unite["requires"]):
                continue
            if not all(replay.flags.get(f"HS_Recruited_{job:02d}") for job in unite["jobs"]):
                continue
            talk(unite["tutor_key"], 1)
            require(replay.flags.get(unite["flag"]), f"{unite['name']} did not unlock")
            replay.record("unite_learned", name=unite["name"], heroes=unite["heroes"], realm=realm)
            talk(unite["tutor_key"])

    def visit_hub(realm, advanced):
        index = destinations.get((realm, "Town"), destinations.get((realm, "Waystation")))
        talk(f"THS_TravelEntry_{index}", 1)
        host = f"HS_TownHost_{realm}"
        for key in sorted(replay.npcs):
            if key.startswith(f"THS_Resident_{realm}_"):
                rest = any(
                    choice["Text"] == "Rest"
                    for action in replay.npcs[key]["NpcData"]["Pages"][0]["Actions"] if action["ActionType"] == 14
                    for choice in action["Data"]["Choices"]
                )
                talk(key, *([1] if rest else []))
        talk(f"THS_Pet_{realm}")
        if host in replay.npcs:
            talk(host, 1)
            unlocked = replay.shop_level >= 5
            require(((1, 1803) in replay.shop) == unlocked, f"{realm} shop progression is wrong")
            if unlocked:
                has_space = replay.loot[1, 1803] < replay.items[1803]["MaxCapacity"]
                require(replay.buy(1, 1803) == has_space, f"Deepbrew purchase or capacity check failed in {realm}")
        teach_unites(realm)
        talk(f"THS_TravelExit_{index}", 1)

    fight_groups = []
    for battle in battles:
        if not fight_groups or fight_groups[-1][-1][0] != battle[0]:
            fight_groups.append([])
        fight_groups[-1].append(battle)
    for attempts in fight_groups:
        slot = attempts[0][0]
        if slot >= 16:
            break
        index, inner = divmod(slot, 2)
        realm = realms[index]
        replay.record("region", realm=realm, stage="inner" if inner else "outer")
        visit_hub(realm, bool(inner))
        if not inner:
            field = destinations[realm, "Field"]
            talk(f"THS_TravelEntry_{field}", 1)
            first_cache = 102100 + 10 * index
            for cache in replay.caches:
                if first_cache <= cache["ID"] < first_cache + 3:
                    replay.collect(cache)
            if regional_activities:
                for key, choices in ACTIVITIES[realm]:
                    talk(key, *choices)
                require(replay.flags.get(activity_state(realm, "Done")), f"{realm} activity did not resolve")
                replay.record("regional_activity", realm=realm, required=bool(required_activity(realm)))
                teach_unites(realm)
            talk(f"THS_TravelExit_{field}", 1)
        dungeon = destinations[realm, "Dungeon"]
        talk(f"THS_TravelEntry_{dungeon}", 1)
        visited_dungeons.add(dungeon)
        if inner:
            talk(f"THS_Threshold_{index}", 2)
            talk(f"THS_Threshold_{index}", 1)
            visit_caches(charts[f"inner_{realm.lower()}"])
        else:
            talk(f"THS_Threshold_{index}")
            visit_caches(charts[f"dungeon_{realm.lower()}"])
        guardian = f"THS_{'Inner' if inner else 'First'}_{index}"
        for _ in attempts:
            talk(guardian, 1)
        relic = (2, relic_id(index, inner=bool(inner)))
        require(replay.loot[relic] == 1, f"Missing relic from {realm} stage {inner}")
        talk(guardian)
        require(replay.loot[relic] == 1, f"Repeated relic for {realm} stage {inner}")
        if inner:
            talk(f"THS_Return_{index}", 1)
            if regional_activities:
                talk(activity_state(realm, "Home"))
                require(replay.flags.get(activity_state(realm, "Restored")), f"{realm} did not recognize its recovery")
        teach_unites(realm)
        talk(f"THS_TravelExit_{dungeon}", 1)
        seals = replay.variables.get((2, SEAL_COUNT), 0)
        require(replay.flags.get(SKY_UNLOCKED, False) == (seals >= 4), "Owl unlock threshold mismatch")
        if seals == 4 and not landed:
            talk("THS_OwlRoost_0", 1)
            require(replay.mount == 3, "Owl boarding failed after four seals")
            require(not replay.land(0, 0), "Owl landed at sea")
            for terrain_realm in ("Thornwake", "Glasswind", "Sunchasm"):
                terrain = destinations[terrain_realm, "Field"]
                x, _, z = coords(replay.npcs[f"THS_TravelEntry_{terrain}"]["Coord"])
                require(not replay.land(x, z), f"Owl landed at {terrain_realm}'s field destination")
            start = replay.pos
            plains = (
                (x, z) for x in range(replay.width) for z in range(replay.width)
                if replay.voxel(x, height - 1, z) == CLEAR_PLAIN and replay.open_tile((x, height, z), False)
            )
            x, z = min(plains, key=lambda point: abs(point[0] - start[0]) + abs(point[1] - start[2]))
            landed = replay.land(x, z)
            require(landed, "Owl failed to land on open plains")
    require(len(visited_dungeons) == 8 and replay.variables[2, SEAL_COUNT] == 8 and landed,
            "The route did not cover every region and unlock flight")
    talk("THS_TravelEntry_1", 1)
    talk("THS_HeartDoor")
    require(not replay.flags.get(FINALE_OPEN), "The castle opened before reporting to Nan")
    talk("THS_TravelExit_1", 1)
    talk("THS_TravelEntry_0", 1)
    if upgraded_headquarters:
        upgrades = [(service, price) for service, _, price, *_ in UPGRADES]
        first = {"party": 0, "all": 2, "late": 3}[args.recruitment]
        for service, price in upgrades[first:] + upgrades[:first]:
            key = "THS_GaiaUpgrade_" + service
            before = replay.gold
            talk(key, 1)
            require(replay.gold == before - price and replay.flags["THS_GAIA_" + service.upper()],
                    f"The {service} upgrade did not complete with its one-time price")
            talk(key, 2)
            require(replay.gold == before - price, f"The {service} upgrade charged again")
            if release_v10 and service != "Inn":
                require(replay.shop and all(
                    (replay.items if kind == 1 else replay.equipment)[item]["Cost"] == charge
                    for (kind, item), charge in replay.shop.items()),
                    f"The {service} shop did not charge standard prices")
    talk("HS_HeadquartersSteward", 1)
    require(replay.flags[FINALE_OPEN], "Nan did not open the castle after eight seals")
    talk("THS_TravelExit_0", 1)
    talk("THS_TravelEntry_1", 1)
    talk("THS_HeartDoor", 1)
    patrols = sorted((row for row in replay.sparks if row["ID"] in range(100303, 100306)), key=lambda row: row["ID"])
    require(len(patrols) == 3, "Expected three castle patrols")
    boss = coords(replay.npcs["THS_HeartBelow"]["Coord"])
    patrol_positions = [coords(row["Coord"]) for row in patrols]
    avoid = {(x + dx, y, z + dz) for x, y, z in patrol_positions
             for dx in range(-3, 4) for dz in range(-3, 4)}
    detour = replay.route(boss, near=True, avoid=avoid)
    replay.record("castle_patrol_detour", steps=len(detour) - 1 if detour else None, route=detour)
    if regional_activities:
        talk("THS_HeartBelow")
        require(not replay.flags.get("THS_CROWN_PASSAGE_CLEARED"), "The throne opens before the sentry is defeated")
    for patrol in patrols:
        replay.fight_spark(patrol)
        require(replay.last_battle, "Castle patrol defeated the party")
    visit_caches(184)
    if regional_activities:
        talk("THS_KeepersLedger")
        require(replay.flags.get("THS_KEEPERS_LEDGER_READ"), "The castle archive did not register evidence")
    ending_choice = 1 if args.ending == "record" else 2
    talk("THS_HeartBelow", 1, ending_choice)
    require(replay.flags[FINALE_WON] and replay.flags[f"THS_ENDING_{args.ending.upper()}"],
            "The ending did not complete")
    require(all(replay.loot[2, item] == 1 for item in range(2100, 2117)), "The campaign missed one or more relics")
    require(next(replay.battles, None) is None, "The playthrough skipped combat results")
    talk("THS_HeartBelow")
    talk("THS_HeartReturn", 1)
    talk("THS_TravelExit_1", 1)
    talk("THS_TravelEntry_0", 1)
    talk("HS_HeadquartersSteward", 1)
    if archive:
        talk("THS_Archive_Index", 1)
        talk("THS_TravelExit_0", 1)
        for realm in realms:
            hub = destinations.get((realm, "Town"), destinations.get((realm, "Waystation")))
            talk(f"THS_TravelEntry_{hub}", 1)
            talk(f"THS_Archive_{realm}", 0)
            talk(f"THS_TravelExit_{hub}", 1)
        talk("THS_TravelEntry_0", 1)
    if regional_activities:
        talk("HS_HeadquartersSteward", 2)
        if release_v10:
            require(not replay.shop, "Nan should leave late-game stock with the shopkeepers")
            talk("HS_HeadquartersSteward", 4)
            talk("HS_CourtResident_1", 1)
        require(len(replay.shop) == 82 and replay.shop[1, 1803] == replay.items[1803]["Cost"],
                "The outfitter's advanced stock is incomplete")
        if not release_v10:
            talk("HS_HeadquartersSteward", 4)
        if archive:
            talk("THS_ItemArchive", 1)
            require(len(replay.shop) == 22 and replay.buy(1, 0), "Native provisions aren't available after the finale")
            talk("THS_ItemArchive", 2)
            chart = min(identifier for kind, identifier in replay.shop if kind == 1)
            require(replay.buy(1, chart) and not replay.buy(1, chart), "Archive chart can be acquired more than once")
            talk("THS_Armory", 1, 1)
            sword = min(identifier for kind, identifier in replay.shop if kind == 2)
            require(replay.buy(2, sword), "Archive weapon can't be purchased after the finale")
        if args.recruitment != "all":
            talk("THS_ConcordReunion")
            require(not replay.flags.get("THS_REUNION_SEEN"), "Partial roster unlocked the reunion")
        if args.recruitment == "late":
            if named_opening:
                talk("HS_StartingTownGate", 1)
                talk("THS_TravelEntry_0", 1)
            recruit(reserve[-1])
            if named_opening:
                talk("HS_HeadquartersSteward", 4)
            if catalog and not replay.party_unite_mode:
                pending = [row for row in catalog if not replay.flags.get(row["flag"])]
                require(len(pending) == 1, "Only the late companion's Unite should remain")
                realm = pending[0]["realm"]
                hub = destinations.get((realm, "Town"), destinations.get((realm, "Waystation")))
                talk("HS_StartingTownGate", 1)
                talk(f"THS_TravelEntry_{hub}", 1)
                teach_unites(realm)
                talk(f"THS_TravelExit_{hub}", 1)
                talk("THS_TravelEntry_0", 1)
                talk("HS_HeadquartersSteward", 4)
        if args.recruitment != "party":
            talk("THS_ConcordReunion", 0)
            require(not replay.flags.get("THS_REUNION_SEEN"), "Postponing consumed the reunion")
            talk("THS_ConcordReunion", 1)
            require(replay.flags.get("THS_REUNION_SEEN"), "Full roster did not unlock the reunion")
            talk("THS_ConcordReunion")
    require(len(replay.caches_opened) == len(replay.caches), "The route missed an authored cache")
    require(all(replay.loot[1, chart_id(biome)] for biome in charts.values()), "The route missed an authored chart")
    unites_learned = sum(replay.flags.get(row["flag"], False) for row in catalog)
    if replay.party_unite_mode:
        expected = {row["name"] for row in catalog if set(row["jobs"]) <= replay.active_jobs}
        require(set(replay.party_unites) == expected and not unites_learned,
                "The Unite commands did not match the active combat lineup at the start")
        require(not any(row.get("key", "").startswith("THS_UniteTutor_") for row in replay.log),
                "The party-based Unite replay depended on talking to a guide")
    elif catalog and args.recruitment != "party":
        require(unites_learned == len(catalog), "The route missed a Unite")
    if moving_companions:
        for job in range(24):
            joined = replay.flags.get(f"HS_Recruited_{job:02d}", False)
            require(replay.npc_visible(f"HS_Hero_{job:02d}") != joined
                    and replay.npc_visible(f"HS_GaiaCompanion_{job:02d}") == joined,
                    f"Companion {job} occupies the wrong location after completing the campaign")
    replay.record("completed", ending=args.ending, party=party, steps=replay.steps, inns=replay.inns,
                  **({"modeled_active_hero_ids": [24, *companions], "player_class": player_job} if named_opening else {}),
                  recruited=sum(replay.flags.get(f"HS_Recruited_{job:02d}", False) for job in range(24)),
                  reunion=replay.flags.get("THS_REUNION_SEEN", False),
                  **({"gaia_companions": sum(replay.npc_visible(f"HS_GaiaCompanion_{job:02d}") for job in range(24))}
                     if moving_companions else {}),
                  unites_learned=unites_learned,
                  party_unites=replay.party_unites,
                  activities=sum(replay.flags.get(activity_state(realm, "Done"), False) for realm in realms),
                  event_gold=replay.gold,
                  relics=17, charts=sum(replay.loot[1, chart_id(biome)] > 0 for biome in charts.values()),
                  caches=len(replay.caches_opened), total_caches=len(replay.caches), distinct_stock=len(replay.stock_seen),
                  mod_sha256=hashlib.sha256(mod_path.read_bytes()).hexdigest(),
                  world_sha256=hashlib.sha256(world.full).hexdigest())
    args.output.write_text("\n".join(json.dumps(row, ensure_ascii=False) for row in replay.log) + "\n", encoding="utf-8")
    print(json.dumps(replay.log[-1], indent=2))


if __name__ == "__main__":
    main()
