import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest

from test_overworld import FLOOR, GAME, HEADQUARTERS, ROOT, Overworld, coord, in_hall, walk_actions
from campaign_data import read_database
from travel_overworld import travel_coord
from world_preview import reachable


class Page:
    """Exercise the authored native branches and record their requests."""
    def __init__(self, flags=()):
        self.flags = set(flags)
        self.requests = []
        self.global_numbers = {}
        self.prompts = []
        self.warps = []
        self.messages = []
        self.grants = []
        self.stock = []

    def talk(self, record, *responses):
        answers = iter(responses)
        numbers = {}

        def run(actions):
            for action in actions:
                kind, data = action["ActionType"], action["Data"]
                if kind == 3:
                    condition = data["Condition"]
                    payload = condition["Data"]
                    key = payload["VariableKey"]
                    if condition["ConditionType"] == 3:
                        assert payload["Scope"] == 2
                        passed = key in self.flags
                    else:
                        assert condition["ConditionType"] == 4 and payload["Scope"] == 0
                        passed = numbers.get(key, 0) == payload["Number"]
                    passed = passed != condition["IsNegation"]
                    run(data["ConditionActionsTrue"] if passed else data["ConditionActionsFalse"])
                elif kind == 6:
                    assert data["Scope"] == 2
                    (self.flags.add if data["Flag"] else self.flags.discard)(data["VariableKey"])
                    self.requests.append(data["VariableKey"])
                elif kind == 7:
                    if data["Scope"] == 0:
                        numbers[data["VariableKey"]] = 1 if data["VariableType"] == 3 else data["Number"]
                    else:
                        assert data["Scope"] == 2
                        self.global_numbers[data["VariableKey"]] = data["Number"]
                        self.requests.append(data["VariableKey"])
                elif kind == 14:
                    response = next(answers, 0)
                    offered = {choice["AnswerVariableValue"]: choice["Text"] for choice in data["Choices"]}
                    if response not in offered:
                        raise AssertionError(f"{response} was not offered in {offered}")
                    numbers[data["AnswerVariableKey"]] = response
                    self.prompts.append(offered)
                elif kind in (1, 61):
                    self.messages.append(data["Message"])
                elif kind == 51:
                    self.warps.append({axis: record["Coord"][axis] + data["Offset"][axis] for axis in ("X", "Y", "Z")})
                elif kind == 5:
                    self.stock.extend(data["Stock"])
                elif kind == 8:
                    self.grants.append((data["LootType"], data["LootValue"], data["Count"]))
                elif kind not in (0, 2, 48):
                    raise AssertionError(f"Unexpected player page action {kind}")
        run(record["NpcData"]["Pages"][0]["Actions"])
        if remaining := next(answers, None):
            raise AssertionError(f"Unused answer {remaining}")
        return self


class CampaignPlayerTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world = Overworld()
        game = ROOT / "work/game_baseline"
        cls.game = game if game.is_dir() else GAME
        with TemporaryDirectory() as directory:
            output = Path(directory) / "mod.json"
            result = subprocess.run([sys.executable, str(ROOT / "prototype_v010/tools/build_v010.py"),
                                     "--game-root", str(cls.game),
                                     "--output", str(output), "--roster-output", str(output.with_name("roster.json")),
                                     "--world-preview"], capture_output=True, text=True)
            if result.returncode:
                raise AssertionError(result.stderr)
            cls.mod = json.loads(output.read_text(encoding="utf-8"))
        cls.npcs = {record["NpcData"]["Key"]: record for record in cls.mod["Entities"] if record["NpcData"]}

    def test_appearances_are_cosmetic_and_can_be_changed_at_gaia(self):
        genders = self.mod["Genders"]
        self.assertEqual([row["Name"] for row in genders], ["Hero", "Heroine"])
        self.assertTrue(all(not value for row in genders for key, value in row.items() if key.startswith("Boost")))
        stylist = self.npcs["HS_AppearanceKeeper"]
        position = stylist["Coord"]
        self.assertEqual(stylist["BiomeID"], self.world.local_map_ids["headquarters"])
        self.assertTrue(self.world.safe_settlement((position["X"], position["Z"])))
        for answer, flag in ((1, "HS_Appearance_0"), (2, "HS_Appearance_1")):
            visit = Page({"HS_OriginCommitted"}).talk(stylist, answer)
            self.assertIn(flag, visit.requests)
        self.assertEqual(Page({"HS_OriginCommitted"}).talk(stylist, 0).requests, [])
        choices = [choice for step in walk_actions(stylist) if step.get("ActionType") == 14
                   for choice in step["Data"]["Choices"]]
        self.assertTrue(all(choice["Cost"] == 0 for choice in choices))

    def test_court_names_a_new_player_before_requesting_a_class(self):
        guide = self.npcs["HS_Ledger"]
        self.assertEqual(self.mod["Version"], "1.0")
        self.assertTrue(self.mod["Title"].endswith("v1.0"))
        fresh = Page().talk(guide, 1)
        self.assertIn("HS_PlayerRequestName", fresh.requests)
        self.assertEqual(fresh.requests[-2:], ["HS_PlayerGender", "HS_PlayerRequestName"])
        self.assertEqual(fresh.global_numbers, {"HS_PlayerGender": 0})
        heroine = Page().talk(guide, 2)
        self.assertEqual(heroine.requests[-2:], ["HS_PlayerGender", "HS_PlayerRequestName"])
        self.assertEqual(heroine.global_numbers, {"HS_PlayerGender": 1})
        self.assertFalse(Page().talk(guide, 0).global_numbers)
        self.assertTrue(any("fell from Heaven" in line and "Lantern Court" in line for line in fresh.messages))
        self.assertFalse(any(key.startswith("HS_PlayerClass_") for key in fresh.requests))
        self.assertNotIn("HS_PlayerNamed", fresh.flags)
        self.assertNotIn("HS_OriginCommitted", fresh.flags)
        self.assertNotIn("HS_PlayerRequestName", Page().talk(guide, 0).flags)

    def test_compact_nan_opening_and_skyfall_finale_preserve_the_current_story(self):
        def messages(key):
            return [action["Data"]["Message"] for action in walk_actions(self.npcs[key])
                    if action.get("ActionType") in (1, 61)]
        opening = messages("HS_HeadquartersSteward")
        self.assertTrue(any("Gather three companions, then choose any road" in line for line in opening))
        # The fall is told by the prologue, not repeated as forced HQ exposition.
        prologue = json.loads((ROOT / "canon/PROLOGUE.json").read_text(encoding="utf-8"))
        self.assertTrue(any("Heaven forbade you to answer" in scene["text"] for scene in prologue["scenes"]))
        self.assertTrue(any("Heaven fell away" in line for line in messages("THS_HeartBelow")))
        self.assertTrue(any("sky opening beneath you" in line for line in messages("THS_HeartBelow")))

    def test_nan_grants_starter_scrolls_and_olin_restock_is_affordable_before_any_guardian(self):
        nan = self.npcs["HS_HeadquartersSteward"]
        fresh = Page()
        fresh.talk(nan, 1)
        self.assertIn((1, 1810, 4), fresh.grants)
        fresh.grants.clear()
        fresh.talk(nan, 2)
        self.assertNotIn((1, 1810, 4), fresh.grants)
        self.assertFalse(any(row.get("ActionType") == 5 for row in walk_actions(nan)))
        fresh.talk(self.npcs["HS_CourtResident_1"], 1)
        scroll = next(record for record in self.mod["Items"] if record["ID"] == 1810)
        offer = next(row for row in fresh.stock if (row["LootType"], row["LootValue"]) == (1, 1810))
        self.assertEqual(offer["Condition"]["ConditionType"], 12)
        self.assertEqual(offer["Condition"]["Data"]["Count"], 1)
        self.assertEqual(offer["CostRate"], 100)
        self.assertEqual(scroll["Cost"], 10)
        self.assertTrue(scroll["IsSellable"])

    def test_chemist_and_ninja_recipes_keep_native_costs_and_learn_nodes(self):
        stock_jobs = read_database(self.game, "job")
        stock_abilities = read_database(self.game, "ability")
        campaign_abilities = {row["ID"]: row for row in self.mod["Abilities"]}
        reagents = {18: 1800, 47: 1801, 2: 1802, 0: 1803, 1: 1804, 263: 1810}
        for job in (record for record in self.mod["Jobs"] if record["Name"] in ("Chemist", "Ninja")):
            native_job = stock_jobs[job["ID"]]
            references = {}
            for native_id, authored_id in zip(native_job["AbilityIDs"], job["AbilityIDs"], strict=True):
                native = stock_abilities[native_id]
                expected = [dict(mod, Value1=reagents.get(mod["Value1"], mod["Value1"])) if mod["Tag"] == 123 else mod
                            for mod in native["AbilityMods"]]
                with self.subTest(job=job["Name"], ability=native["Name"]):
                    if expected == native["AbilityMods"]:
                        self.assertEqual(authored_id, native_id)
                    else:
                        self.assertIn(authored_id, campaign_abilities.keys())
                        authored = campaign_abilities[authored_id]
                        self.assertEqual(authored["AbilityMods"], expected)
                        self.assertEqual({k: v for k, v in authored.items() if k not in {"ID", "Comments", "AbilityMods"}},
                                         {k: v for k, v in native.items() if k not in {"ID", "Comments", "AbilityMods"}})
                    references[native_id] = authored_id
            expected_tree = [[dict(node, DataID=references.get(node["DataID"], node["DataID"]))
                              if node["NodeType"] == 2 else node for node in column]
                             for column in native_job["LearnTree"]]
            self.assertEqual(job["LearnTree"], expected_tree)

    def test_recommended_and_full_class_menus_request_the_correct_native_ids(self):
        guide = self.npcs["HS_Ledger"]
        starting = {"HS_PlayerNamed"}
        recommended = {1: 0, 2: 4, 3: 3, 4: 1}
        for choice, job_id in recommended.items():
            selected = Page(starting).talk(guide, choice)
            self.assertIn(f"HS_PlayerClass_{job_id:02d}", selected.requests)
            self.assertNotIn("HS_OriginCommitted", selected.flags)
            self.assertFalse(selected.global_numbers)
        choices = [Page(starting).talk(guide, 5, group, course)
                   for group in (1, 2, 3) for course in range(1, 9)]
        flags = {key for page in choices for key in page.requests if key.startswith("HS_PlayerClass_")}
        self.assertEqual(flags, {f"HS_PlayerClass_{job_id:02d}" for job_id in range(24)})
        self.assertTrue(all(sum(key in flags for key in page.requests) == 1 for page in choices))

    def test_gate_waits_for_native_commit_and_has_one_world_map_destination(self):
        gate = self.npcs["HS_StartingTownGate"]
        self.assertEqual(Page({"HS_PlayerNamed"}).talk(gate).warps, [])
        status = Page({"HS_OriginCommitted"}).talk(gate, 1)
        expected = travel_coord(self.world.travel.landing(self.world.travel.entries[0].pin))
        self.assertEqual(status.warps, [expected])
        gaia = self.npcs["THS_TravelEntry_0"]["Coord"]
        self.assertEqual((expected["X"], expected["Y"], expected["Z"] - 2), (gaia["X"], gaia["Y"], gaia["Z"]))
        self.assertTrue(any("Find Nan inside Gaia's Spear" in line for line in status.messages))
        self.assertFalse(any(record["EntityType"] == 2 and record["Coord"]["Y"] == gaia["Y"]
                             and (record["Coord"]["X"] - gaia["X"]) ** 2 + (record["Coord"]["Z"] - gaia["Z"]) ** 2 <= 64
                             for record in self.mod["Entities"]))
        self.assertEqual(status.prompts, [{1: "World Map", 0: "Stay in Town"}])
        self.assertFalse(Page({"HS_OriginCommitted"}).talk(gate, 0).warps)

    def test_existing_player_can_switch_class_in_court_and_at_gaias_spear(self):
        guide, trainer = (self.npcs[key] for key in ("HS_Ledger", "HS_ClassTrainer"))
        committed = {"HS_OriginCommitted"}
        for record in (guide, trainer):
            with self.subTest(npc=record["NpcData"]["Key"]):
                switched = Page(committed).talk(record, 1, 2)
                self.assertIn("HS_PlayerClass_04", switched.requests)
                self.assertNotIn("HS_PlayerRequestName", switched.flags)
                self.assertFalse(switched.warps)
                position = record["Coord"]
                self.assertTrue(self.world.safe_settlement((position["X"], position["Z"])))
        self.assertEqual(Page().talk(trainer).requests, [])

    def test_quest_label_and_each_gaia_companion_line(self):
        nan = self.npcs["HS_HeadquartersSteward"]
        choices = [choice["Text"] for step in walk_actions(nan)
                   if step.get("ActionType") == 14 for choice in step["Data"]["Choices"]]
        self.assertIn("Begin the Quest", choices)
        self.assertIn("Route Journal", choices)
        destinations = [record for key, record in self.npcs.items() if key.startswith("HS_GaiaCompanion_")]
        self.assertEqual(len(destinations), 24)
        lines = [Page().talk(record).messages[0] for record in destinations]
        self.assertEqual(len(set(lines)), 24)

    def test_every_companion_recruits_at_their_distinct_safe_home_site(self):
        homes = {site["job_id"]: site for site in self.world.sites if site["kind"] == "Origin"}
        self.assertEqual(len(homes), 24)
        self.assertEqual({key for key in self.npcs if key.startswith("HS_Hero_")},
                         {f"HS_Hero_{job_id:02d}" for job_id in homes})
        occupied = {tuple(record["Coord"][axis] for axis in ("X", "Y", "Z")) for record in self.mod["Entities"]}
        self.assertEqual(len(occupied), len(self.mod["Entities"]))
        level_floor = {point for point, (top, material) in self.world.surface.items()
                       if top == FLOOR and material != 246
                       and all(not self.world.voxel(point[0], y, point[1]) & 255 for y in range(FLOOR + 1, FLOOR + 4))}
        outside = reachable(HEADQUARTERS, level_floor)
        for job_id, site in homes.items():
            with self.subTest(hero=site["name"]):
                key = f"HS_Recruited_{job_id:02d}"
                record = self.npcs[f"HS_Hero_{job_id:02d}"]
                self.assertEqual(record["Coord"], coord(site["point"]))
                self.assertIn(site["point"], outside)
                self.assertFalse(in_hall(*site["point"]))
                self.assertEqual(record["BiomeID"], self.world.biome_at(*site["point"]))
                committed = {"HS_OriginCommitted"}
                ready = committed | {"THS_CONCORD_BEGUN"}
                self.assertFalse(Page(committed).talk(record).prompts)
                self.assertFalse(Page({"THS_CONCORD_BEGUN"}).talk(record).prompts)
                self.assertEqual(Page(ready).talk(record, 0).requests, [])
                self.assertEqual(Page(ready).talk(record, 1).requests, [key])
                self.assertEqual(Page(ready | {key}).talk(record).requests, [])
                self.assertFalse(any(action.get("ActionType") in (51, 52) for action in walk_actions(record)))

                resident = self.npcs[f"HS_GaiaCompanion_{job_id:02d}"]
                rx, rz = (resident["Coord"][axis] for axis in ("X", "Z"))
                self.assertEqual(resident["BiomeID"], self.world.local_map_ids["headquarters"])
                self.assertIn((rx, rz), outside)
                self.assertNotIn((rx, rz), self.world.routes)
                for npc, expected in ((record, False), (resident, True)):
                    condition = npc["NpcData"]["Outfits"][0]["Condition"]
                    self.assertEqual((condition["ConditionType"], condition["Data"]["Scope"]), (3, 2))
                    self.assertEqual(condition["Data"]["VariableKey"], key)
                    self.assertTrue(condition["Data"]["Flag"])
                    self.assertIs(condition["IsNegation"], not expected)
                refreshes = [a["Data"] for a in walk_actions(record) if a.get("ActionType") == 48]
                self.assertEqual(refreshes, [{"NpcKey": f"HS_Hero_{job_id:02d}", "RefreshCurrentOutfit": True}])


if __name__ == "__main__":
    unittest.main()
