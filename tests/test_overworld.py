import csv
import json
import itertools
import pathlib
import random
import struct
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from functools import lru_cache

ROOT = pathlib.Path(__file__).resolve().parents[1]
TOOLS = ROOT / "prototype_v010/tools"
GAME = pathlib.Path("C:/Program Files (x86)/Steam/steamapps/common/Crystal Project")
sys.path.insert(0, str(TOOLS))

from voxel_world import WorldVoxelData
from travel_overworld import SEA, SKY_UNLOCKED, TRAVEL_FLOOR, travel_coord
from terrain_art import CLEAR_PLAIN, catalog, make_atlas, read_pack, ship_sprite
from world_preview import (
    BOARDWALKS, FLOOR, HEADQUARTERS, HALL, SIZE, TOWN_ARCHITECTURE, Overworld, area,
    build_world, coord, in_hall,
)


def walk_actions(value):
    if isinstance(value, dict):
        yield value
        for child in value.values():
            yield from walk_actions(child)
    elif isinstance(value, list):
        for child in value:
            yield from walk_actions(child)


class OverworldTest(unittest.TestCase):
    def test_level_world_and_native_content_agree(self):
        with tempfile.TemporaryDirectory() as directory:
            output = pathlib.Path(directory)
            world_path = output / "hollowstar.dat"
            build_world(GAME / "Content/Worlds/field.dat", world_path, output)
            world = WorldVoxelData(world_path)
            layout = Overworld()
            self.assertEqual(world.count, (SIZE // 16) ** 2)
            self.assertEqual(struct.unpack("<B9i", world.zip.read("map/map_world/meta.dat")),
                             (2, -1, 0, 0, SIZE, SIZE, 32, 32, 8, 8))
            self.assertIn("starting_town", layout.local_maps)
            self.assertEqual(len(layout.local_maps), 27)
            self.assertIn("Wrap=True", world.config)
            for z_cell in (0, 1):
                chart_tile = world.zip.read(f"map/map_world/region_0_{z_cell}.dat")
                self.assertTrue(all(tile == SEA for tile in chart_tile[1::3]))
            for key, id_value in layout.local_map_ids.items():
                _, x0, z0, x1, z1 = layout.local_maps[key]
                meta = world.zip.read(f"map/map_biome{id_value}/meta.dat")
                self.assertEqual(struct.unpack("<B9i", meta)[:6], (2, id_value, x0, z0, x1-x0+1, z1-z0+1))
            self.assertEqual({height for height, _ in layout.surface.values()}, {FLOOR})
            sea = {point for point, (_, material) in layout.surface.items() if material == 246}
            self.assertGreater(len(sea), 500)
            self.assertFalse(sea & layout.routes)

            @lru_cache(maxsize=None)
            def load_slice(x, z, y):
                return world.slice_values(x, z, y)[1]

            def voxel(x, y, z):
                return load_slice(x // 16, z // 16, y // 16)[((x % 16) * 16 + y % 16) * 16 + z % 16] & 255

            for coordinate in range(SIZE):
                for x, z in ((0, coordinate), (SIZE - 1, coordinate),
                             (coordinate, 0), (coordinate, SIZE - 1)):
                    self.assertEqual(voxel(x, TRAVEL_FLOOR, z), SEA)
                    self.assertEqual(voxel(x, TRAVEL_FLOOR + 1, z), 0)
            self.assertEqual(len(layout.travel.entries), 26)
            self.assertTrue(layout.travel.bridges)
            edges = {row["id"] for row in catalog()}
            self.assertGreater(len(edges & set(layout.travel.surface.values())), 4)
            self.assertGreater(len(edges & {material for _, material in layout.surface.values()}), 4)
            plains = {point for point, tile in layout.travel.surface.items() if tile == CLEAR_PLAIN}
            self.assertGreater(len(plains), 1000)
            self.assertFalse(plains & layout.travel.props.keys())
            self.assertFalse({layout.travel.region_at[point] for point in plains}
                             & {"Thornwake", "Glasswind", "Sunchasm", "Emberfall", "Gloamfen"})
            for x, z in plains:
                self.assertEqual(voxel(x, TRAVEL_FLOOR, z), CLEAR_PLAIN)
                self.assertEqual(voxel(x, TRAVEL_FLOOR + 1, z), 0)

            for x, z in layout.travel.bridges:
                self.assertEqual(voxel(x, TRAVEL_FLOOR, z), 119)
            self.assertGreater(len(layout.finale_floor), 600)
            self.assertEqual(layout.finale_point[0], HEADQUARTERS[0])
            for x, z in layout.finale_moat:
                self.assertEqual(voxel(x, FLOOR, z), SEA)
            self.assertNotEqual(voxel(128, FLOOR + 4, 108), 0)
            self.assertEqual(voxel(128, FLOOR + 9, 128), 0)

            to_check = layout.routes | layout.room_centers | {site["point"] for site in layout.sites}
            for x, z in to_check:
                if not in_hall(x, z):
                    self.assertNotEqual(voxel(x, FLOOR, z), 0, (x, z))
                    self.assertEqual([voxel(x, y, z) for y in range(FLOOR + 1, FLOOR + 4)], [0, 0, 0], (x, z))
            hx, hz = HEADQUARTERS
            self.assertEqual(voxel(hx + 6, FLOOR + 1, hz + 6), 49)
            self.assertIn(voxel(hx + 10, FLOOR + 9, hz), (50, 56))
            self.assertEqual(voxel(hx, FLOOR + 9, hz), 0)
            self.assertEqual([voxel(hx + 6, FLOOR + dy, hz + 3) for dy in (1, 2, 3)], [49, 154, 201])
            for center, (width, length), posts in BOARDWALKS:
                deck = layout.routes.intersection(area(center, width, length, "oval"))
                self.assertGreaterEqual(len(deck), 4)
                for x, z in deck:
                    self.assertEqual(voxel(x, FLOOR, z), 119)
                self.assertGreaterEqual(sum(voxel(x, FLOOR + 3, z) == 201 for x, z in posts), 2)
            for key, (_, x0, z0, x1, z1) in layout.local_maps.items():
                if not key.startswith("town_"):
                    continue
                _, window, eaves, crest, lamp = TOWN_ARCHITECTURE[key.removeprefix("town_").title()]
                town_voxels = {
                    voxel(x, FLOOR + dy, z)
                    for x in range(x0, x1 + 1) for z in range(z0, z1 + 1)
                    for dy in (2, 3, 5, 6)
                }
                self.assertTrue({window, eaves, crest, lamp} <= town_voxels, key)
            self.assertEqual(len(layout.crossings), 6)
            self.assertEqual(len(layout.relief), round(0.15 * (SIZE * SIZE - 32 * 64)))
            self.assertEqual({layout.props[point][1] for point in layout.relief}, {1, 2})
            self.assertEqual(len(layout.relief & layout.routes), 0)
            incline_types = set()
            for approach, ascent, deck, descent, exit_point in layout.crossings:
                incline = voxel(ascent[0], FLOOR + 1, ascent[1])
                incline_types.add(incline)
                self.assertEqual(incline, voxel(descent[0], FLOOR + 1, descent[1]))
                self.assertIn(voxel(deck[0], FLOOR + 1, deck[1]), (119, 122))
                for point, face in ((ascent, 1), (descent, 3)):
                    x, z = point
                    words = load_slice(x // 16, z // 16, (FLOOR + 1) // 16)
                    word = words[((x % 16) * 16 + (FLOOR + 1) % 16) * 16 + z % 16]
                    self.assertEqual((word >> 12) & 3, face)
                for x, z in (approach, exit_point):
                    self.assertEqual(voxel(x, FLOOR + 1, z), 0)
            self.assertEqual(incline_types, {62, 216, 217})

            mod_path = output / "mod.json"
            subprocess.run([sys.executable, str(TOOLS / "build_v010.py"), "--game-root", str(GAME),
                            "--world-preview", "--output", str(mod_path),
                            "--roster-output", str(output / "roster.json")], check=True, capture_output=True)
            mod = json.loads(mod_path.read_text(encoding="utf-8"))
            entities = mod["Entities"]
            self.assertEqual(sum(item["EntityType"] == 5 for item in entities), 43)
            self.assertEqual(len({tuple(item["Coord"].values()) for item in entities}), len(entities))
            npc_by_key = {item["NpcData"]["Key"]: item for item in entities if item["NpcData"]}
            self.assertEqual(sum(key.startswith("HS_TownHost_") for key in npc_by_key), 6)
            residents = {tuple(item["Coord"][axis] for axis in ("X", "Z")): item
                         for item in entities if 101000 <= item["ID"] < 101800}
            self.assertEqual(len(residents), 80)
            pets = [item for key, item in npc_by_key.items() if key.startswith("THS_Pet_")]
            self.assertEqual(len(pets), 8)
            self.assertTrue(all(item["NpcData"]["Outfits"][0]["TextureKey"].startswith("Actor/Animal_") for item in pets))
            actor_asset = (GAME / "Content/Textures/Actor.dat").read_bytes()
            for item in (*residents.values(), *pets):
                outfit = item["NpcData"]["Outfits"][0]["TextureKey"].split("/")[-1]
                self.assertIn(outfit.encode("ascii"), actor_asset)
            for realm, footprints in layout.settlement_rooms.items():
                self.assertEqual(len(footprints), 2 if realm in ("Glasswind", "Gloamfen") else 6)
                for footprint in footprints:
                    cast = sorted(residents[point]["Comments"] for point in footprint if point in residents)
                    self.assertEqual(len(cast), 2, (realm, footprint))
                    self.assertEqual(*cast)
            for item in entities:
                c = item["Coord"]
                self.assertNotIn(voxel(c["X"], c["Y"] - 1, c["Z"]), (0, 246), c)
                self.assertEqual(voxel(c["X"], c["Y"], c["Z"]), 0, c)

            def destinations(npc):
                return {tuple(npc["Coord"][axis] + item["Data"]["Offset"][axis] for axis in ("X", "Y", "Z"))
                        for item in walk_actions(npc["NpcData"]["Pages"]) if item.get("ActionType") == 51}

            origins = {tuple(coord(site["point"]).values()) for site in layout.sites if site["kind"] == "Origin"}
            self.assertEqual(len(origins), 24)
            self.assertFalse(destinations(npc_by_key["HS_Ledger"]))
            self.assertEqual(destinations(npc_by_key["HS_StartingTownGate"]), {tuple(travel_coord(layout.travel.landing(layout.travel.entries[0].pin)).values())})
            sparks = [item for item in entities if item["EntityType"] == 2]
            self.assertFalse([item for item in sparks
                              if layout.safe_settlement((item["Coord"]["X"], item["Coord"]["Z"]))])
            self.assertEqual(destinations(npc_by_key["THS_HeartDoor"]), {tuple(coord(layout.finale_arrival).values())})
            self.assertEqual(destinations(npc_by_key["THS_HeartReturn"]), {tuple(coord(layout.finale_return).values())})
            self.assertEqual(len([item for item in sparks if item["BiomeID"] == 184]), 2)
            self.assertIn('THS_CrownPassageKeeper',npc_by_key)
            self.assertFalse(any(item.get('ActionType')==27 for item in walk_actions(npc_by_key['THS_CrownPassageKeeper'])))
            for index, entry in enumerate(layout.travel.entries):
                entrance = npc_by_key[f"THS_TravelEntry_{index}"]
                self.assertEqual(entrance["Coord"], travel_coord(entry.pin))
                self.assertEqual(destinations(entrance), {tuple(coord(entry.local).values())})
                exit_guide = npc_by_key[f"THS_TravelExit_{index}"]
                self.assertEqual(destinations(exit_guide),
                                 {tuple(travel_coord(layout.travel.landing(entry.pin)).values())})
            for index, (name, (_, launch, opposite)) in enumerate(layout.travel.docks.items()):
                ferry = npc_by_key[f"THS_TravelPier_{index}"]
                self.assertEqual(destinations(ferry), {
                    tuple(travel_coord(point).values())
                    for point in (launch, layout.travel.dock_landing(name), layout.travel.dock_landing(opposite))
                })
                actions = list(walk_actions(ferry["NpcData"]["Pages"]))
                self.assertIn(5, [item["Data"]["MountType"] for item in actions if item.get("ActionType") == 26])
            for x, _, z in origins | {tuple(coord(HEADQUARTERS).values())}:
                for item in entities:
                    if item["EntityType"] == 2:
                        c = item["Coord"]
                        self.assertGreaterEqual((c["X"] - x) ** 2 + (c["Z"] - z) ** 2, 64)
            self.assertEqual(destinations(npc_by_key["HS_HeadquartersSteward"]), {tuple(coord(HALL).values())})
            with (output / "World_Locations.csv").open(encoding="utf-8-sig") as handle:
                rows = list(csv.DictReader(handle))
            self.assertEqual(sum(row["Type"] == "Town" for row in rows), 6)
            for index, perch in enumerate(layout.travel.roosts):
                station = npc_by_key[f"THS_OwlRoost_{index}"]
                self.assertEqual(station["Coord"], travel_coord(perch))
                recorded = list(walk_actions(station["NpcData"]["Pages"]))
                self.assertIn(SKY_UNLOCKED, [item["Data"].get("VariableKey") for item in recorded
                                             if item.get("ConditionType") == 3])
                self.assertIn(3, [item["Data"]["MountType"] for item in recorded if item.get("ActionType") == 26])
            atlas = ET.parse(output / "World_Atlas.svg")
            self.assertIn("Gaia's Spear", list(atlas.getroot().itertext()))
            self.assertIn("Hollow Crown Castle", list(atlas.getroot().itertext()))
            self.assertTrue((output / "World_Local_Maps.csv").is_file())

    def test_authored_transition_and_ship_textures(self):
        files = GAME / "Content/Textures"
        _, original_atlas = read_pack(files / "Voxel.dat")
        _, original_actor = read_pack(files / "Actor.dat")
        atlas = make_atlas(original_atlas["VoxelAtlas"])
        ship = ship_sprite()
        self.assertEqual(struct.unpack_from(">II", ship, 16), (96, 128))
        self.assertNotEqual(ship, original_actor["Animal_SalmonD_Mount"])
        self.assertNotEqual(atlas, original_atlas["VoxelAtlas"])
        self.assertEqual(len({(row["u"], row["v"]) for row in catalog()}), 73)

    def test_bosses_progression_and_economy(self):
        import campaign_data as campaign
        from campaign_events import CROWN_PASSAGE
        from campaign_region_quests import required_activity

        with tempfile.TemporaryDirectory() as directory:
            output = pathlib.Path(directory)
            mod_path = output / "campaign.json"
            subprocess.run([sys.executable, str(TOOLS / "build_v010.py"), "--game-root", str(GAME),
                            "--world-preview", "--output", str(mod_path),
                            "--roster-output", str(output / "roster.json")], check=True, capture_output=True)
            mod = json.loads(mod_path.read_text(encoding="utf-8"))
        story = campaign.lore()
        npcs = {item["NpcData"]["Key"]: item["NpcData"]["Pages"][0]["Actions"]
                for item in mod["Entities"] if item["NpcData"]}
        caretaker = next(item["NpcData"] for item in mod["Entities"]
                         if item["NpcData"] and item["NpcData"]["Key"] == "HS_HeadquartersSteward")
        self.assertEqual(caretaker["Outfits"][0]["Name"], "Nan")
        self.assertEqual(caretaker["Outfits"][0]["TextureKey"], "Actor/Npc_Nan")

        class CampaignState:
            def __init__(self):
                self.flags = set()
                self.numbers = {}
                self.battles = []
                self.teleports = []
                self.loot = []
                self.lines = []
                self.battle_won = False

            def interact(self, npc, answers=(), win=False, roll=1):
                choices = iter(answers)

                def condition(spec):
                    data = spec["Data"]
                    match spec["ConditionType"]:
                        case 3:
                            result = (data["VariableKey"] in self.flags) == data["Flag"]
                        case 4:
                            result = self.numbers.get(data["VariableKey"], 0) == data["Number"]
                        case 22:
                            result = self.battle_won
                        case _:
                            raise AssertionError(f"Unexpected campaign condition {spec['ConditionType']}")
                    return result != spec["IsNegation"]

                def process(steps):
                    for event in steps:
                        data = event["Data"]
                        match event["ActionType"]:
                            case 1:
                                self.lines.append(data["Message"])
                            case 3:
                                process(data["ConditionActionsTrue"] if condition(data["Condition"])
                                        else data["ConditionActionsFalse"])
                            case 6:
                                (self.flags.add if data["Flag"] else self.flags.discard)(data["VariableKey"])
                            case 7:
                                self.numbers[data["VariableKey"]] = roll if data["VariableType"] == 3 else data["Number"]
                            case 8:
                                self.loot.append(data["LootValue"])
                            case 14:
                                answer = next(choices, 0)
                                self.numbers[data["AnswerVariableKey"]] = answer
                            case 16:
                                self.numbers[data["VariableKey"]] += data["Number"]
                            case 27:
                                self.battles.append(data["TroopID"])
                                self.battle_won = win
                            case 51:
                                self.teleports.append(data["Offset"])
                process(npcs[npc])

        state = CampaignState()
        sayings = story["nan_quotes"]
        self.assertEqual(len(set(sayings)), 20)
        exact = "Sometimes what you think is unimportant is the most important thing. Life is like that."
        self.assertEqual(sayings[0], exact)
        chat = CampaignState()
        chat.interact("HS_HeadquartersSteward", (1,))
        self.assertFalse([line for line in chat.lines if line in sayings])
        chat.interact("HS_HeadquartersSteward", (7,))
        self.assertEqual([line for line in chat.lines if line in sayings], [exact])
        # The focused256-subset suite checks the expanding shuffle bag.
        state.interact("THS_HeartDoor", (1,))
        self.assertEqual(state.teleports, [])
        state.interact("THS_First_0", (1,), win=True)
        self.assertEqual(state.battles, [])
        state.interact("HS_HeadquartersSteward", (1,))
        self.assertIn(campaign.QUEST, state.flags)
        first_grant = tuple(state.loot)
        self.assertIn(campaign.STARTING_GOLD, first_grant)
        state.interact("HS_HeadquartersSteward", (1,))
        self.assertEqual(tuple(state.loot), first_grant)
        for index, (name, realm) in reversed(list(enumerate(story["realms"].items()))):
            outer, seal = campaign.outer_flag(realm), campaign.seal_flag(name)
            self.assertNotIn(f'THS_Inner_{index}',npcs)
            state.interact(f"THS_Threshold_{index}", (1,))
            self.assertEqual(state.teleports, [])
            self.assertIsNone(required_activity(name))
            loot_before_loss = list(state.loot)
            state.interact(f"THS_First_{index}", (1,), win=False)
            self.assertNotIn(outer, state.flags)
            self.assertNotIn(seal, state.flags)
            self.assertEqual(state.loot,loot_before_loss)
            state.interact(f"THS_First_{index}", (1,), win=True)
            self.assertIn(outer, state.flags)
            self.assertIn(seal, state.flags)
            state.interact(f"THS_Threshold_{index}", (1,))
            self.assertEqual(state.teleports, [])
            once_loot, once_battles = list(state.loot),list(state.battles)
            state.interact(f'THS_First_{index}',(1,),win=True)
            self.assertEqual(state.loot,once_loot)
            self.assertEqual(state.battles,once_battles)
            self.assertEqual(SKY_UNLOCKED in state.flags, index <= 4)
        state.interact("HS_HeadquartersSteward", (1,))
        self.assertIn(campaign.FINALE_OPEN, state.flags)
        state.interact("THS_HeartDoor", (1,))
        self.assertEqual(len(state.teleports), 1)
        before_keeper_battles = list(state.battles)
        state.interact('THS_CrownPassageKeeper')
        self.assertIn(CROWN_PASSAGE,state.flags)
        self.assertEqual(state.battles,before_keeper_battles)
        state.interact("THS_HeartBelow", (1,), win=False)
        self.assertNotIn(campaign.FINALE_WON, state.flags)
        state.interact("THS_HeartBelow", (1, 2), win=True)
        self.assertIn(campaign.FINALE_WON, state.flags)
        self.assertIn("THS_ENDING_NEW", state.flags)
        state.interact("THS_HeartBelow", (1, 2), win=True)
        relic_ids = [*range(2100,2116,2),2116]
        self.assertEqual(sorted(value for value in state.loot if 2100<=value<=2116), relic_ids)

        # Exercise independent region orders, checking the finale after every
        # win. No regional activity, other boss or keeper battle is injected.
        rng = random.Random(13471)
        for _ in range(128):
            mixed = CampaignState()
            mixed.interact("HS_HeadquartersSteward", (1,))
            options = list(range(8))
            for victories in range(1,9):
                index = options.pop(rng.randrange(len(options)))
                name = list(story["realms"])[index]
                mixed.interact(f"THS_First_{index}", (1,), win=True)
                self.assertIn(campaign.outer_flag(story['realms'][name]),mixed.flags)
                self.assertIn(campaign.seal_flag(name),mixed.flags)
                mixed.interact("HS_HeadquartersSteward", (1,))
                self.assertEqual(campaign.FINALE_OPEN in mixed.flags,victories==8)
                self.assertEqual(SKY_UNLOCKED in mixed.flags,victories>=4)
            self.assertEqual(mixed.teleports, [])
            self.assertEqual(len(set(mixed.battles)), 8)
            self.assertIn(campaign.FINALE_OPEN, mixed.flags)
            self.assertNotIn(CROWN_PASSAGE,mixed.flags)
            mixed.interact("THS_HeartBelow", (1, 1), win=True)
            self.assertIn("THS_ENDING_RECORD", mixed.flags)

        seals = [campaign.seal_flag(name) for name in story["realms"]]
        for possession in itertools.product((False, True), repeat=len(seals)):
            partial = CampaignState()
            partial.flags = {campaign.QUEST, *(seal for seal, has_seal in zip(seals, possession) if has_seal)}
            partial.interact("HS_HeadquartersSteward", (1,))
            self.assertEqual(campaign.FINALE_OPEN in partial.flags, all(possession))
            self.assertEqual(partial.numbers[campaign.SEAL_COUNT], sum(possession))

        actions = [item for steps in npcs.values() for item in walk_actions(steps) if "ActionType" in item]
        core_actions = [
            item for key, steps in npcs.items()
            if key not in ("THS_Armory", "THS_ItemArchive") and not key.startswith("THS_Archive_")
            for item in walk_actions(steps) if "ActionType" in item
        ]
        monsters = {item["ID"]: item for item in mod["Monsters"]}
        troops = {item["ID"]: item for item in mod["Troops"]}
        powers = {item["ID"]: item for item in mod["Abilities"]}
        self.assertEqual(sum(item["IsBoss"] for item in monsters.values() if item["ID"] < 4000), 25)
        for id_value in range(1950, 1966):
            self.assertEqual(powers[id_value]["APCost"], 0, powers[id_value]["Name"])
            self.assertGreater(powers[id_value]["CTCost"], 0, powers[id_value]["Name"])
        phases = [action for action in monsters[1990]["Actions"] if action["Priority"] > 0]
        self.assertEqual([powers[action["AbilityID"]]["Name"] for action in phases],
                         ["The Buried Names", "The Last Silence"])
        self.assertEqual([[(cond["CondVar"], cond["CondEval"], cond["Value"], cond["Data1"])
                           for cond in action["Conds"]] for action in phases],
                         [[(10, 1, 67, 0), (60, 2, 0, 0)],
                          [(10, 1, 32, 0), (60, 2, 0, 0), (66, 3, 1, 1988)]])
        for action in phases:
            power = powers[action["AbilityID"]]
            self.assertEqual(power["Scope"], 1)
            self.assertGreater(power["CTCost"], 0)
            self.assertTrue(action["Dialogue"])
        self.assertGreater(monsters[1990]["HP"], monsters[1991]["HP"])
        for side_patrol in (1992, 1993):
            self.assertLess(monsters[side_patrol]["HP"], monsters[1991]["HP"])
        reachable_bosses={item['Data']['TroopID'] for item in core_actions if item['ActionType']==27}
        self.assertEqual(reachable_bosses,{*(1902+10*i for i in range(8)),1990})
        self.assertTrue(all(any(monsters[m['MonsterID']]['IsBoss'] for m in troops[t]['Members']) for t in reachable_bosses))
        self.assertTrue(reachable_bosses.isdisjoint({*(1903+10*i for i in range(8)),*range(2200,2208)}))
        self.assertEqual(sum(item["ActionType"] == 5 for item in core_actions), 10)
        self.assertEqual(sum(item["ActionType"] == 15 for item in core_actions), 9)
        self.assertEqual(sum(item["ID"] < 6000 for item in mod["Equipment"]), 93)
        gear = {item["ID"]: item for item in mod["Equipment"]}
        accessible = {stock["LootValue"] for item in actions if item["ActionType"] == 5
                      for stock in item["Data"]["Stock"] if stock["LootType"] == 2}
        accessible.update(item["Data"]["LootValue"] for item in actions
                          if item["ActionType"] == 8 and item["Data"]["LootType"] == 2)
        accessible.update(item["TreasureData"]["LootValue"] for item in mod["Entities"]
                          if item["TreasureData"] and item["TreasureData"]["LootType"] == 2)
        # Retired inner-boss relic definitions remain harmless compatibility
        # data. Every other authored equipment record still has an acquisition.
        retired_relics=set(range(2101,2116,2))
        self.assertEqual(accessible,set(gear)-retired_relics)
        pre_quest_purchase = 4 * max(gear[campaign.gear_id(i)]["Cost"] for i in range(11))
        pre_quest_purchase += 3 * gear[campaign.gear_id(16)]["Cost"]
        self.assertLessEqual(pre_quest_purchase + 2 * 7, campaign.STARTING_GOLD)
        for index, (name, realm) in enumerate(story["realms"].items()):
            first, inner = (monsters[1900 + index * 10 + offset] for offset in (2, 3))
            self.assertGreater(inner["HP"], first["HP"])
            self.assertGreater(inner["PAtk"], first["PAtk"])
            self.assertGreater(inner["PDef"], first["PDef"])
            veteran = monsters[campaign.outer_veteran_id(index)]
            self.assertGreater(veteran["HP"], first["HP"])
            self.assertEqual((veteran["Name"], veteran["Money"], veteran["Exp"]),
                             (first["Name"], first["Money"], first["Exp"]))
            self.assertEqual(len(inner["Actions"]), 3)
            shop_key = f"HS_TownHost_{name}"
            if shop_key in npcs:
                player = CampaignState()
                player.interact(shop_key)
                before = player.lines[0]
                player.flags.update((campaign.outer_flag(realm),campaign.seal_flag(name)))
                player.interact(shop_key)
                after=player.lines[-1]
                self.assertNotEqual(before,after)
                player.interact(shop_key)
                self.assertEqual(player.lines[-1],after)
        for id_value, _, _, job_id, *_ in campaign.MAGIC:
            abilities = next(job["AbilityIDs"] for job in mod["Jobs"] if job["ID"] == job_id)
            self.assertIn(id_value, abilities)


if __name__ == "__main__":
    unittest.main()
