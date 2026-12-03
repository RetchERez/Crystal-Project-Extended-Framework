import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "prototype_v010" / "tools"))

from campaign_data import read_database
from campaign_item_archive import item_archive_coverage, item_archive_entity, item_archive_records
from world_preview import FLOOR, HALL, Overworld, reachable


BASELINE = ROOT / "work" / "game_baseline"
STEAM_GAME = Path(r"C:\Program Files (x86)\Steam\steamapps\common\Crystal Project")
STOCK_IDS = set(range(229)) | {252, 253, 254, 263}
ORIGINALS = {0, 1, 2, 8, 9, 10, 11, 14, 18, 20, 34, 35, 38, 47, 54, 102, 132, 142, 145, 152, 171, 263}
FINALE_WON = "THS_UNREMEMBERED_DEFEATED"


def actions_in(actions):
    for step in actions:
        yield step
        if step["ActionType"] == 3:
            yield from actions_in(step["Data"]["ConditionActionsTrue"])
            yield from actions_in(step["Data"]["ConditionActionsFalse"])


class ItemArchiveTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.game = BASELINE if BASELINE.is_dir() else STEAM_GAME
        cls.stock = read_database(cls.game, "item")
        cls.coverage = item_archive_coverage(cls.stock)
        cls.records = {record["ID"]: record for record in item_archive_records(cls.stock)}
        cls.npc = item_archive_entity(cls.stock)

    def test_every_named_stock_id_has_one_accessible_identity(self):
        self.assertEqual(set(self.stock), STOCK_IDS)
        self.assertEqual(set(self.coverage), STOCK_IDS)
        originals = {item for item, coverage in self.coverage.items() if coverage["mode"] == "original"}
        self.assertEqual(originals, ORIGINALS)
        for item_id, entry in self.coverage.items():
            self.assertEqual(entry["campaign_id"], item_id if item_id in ORIGINALS else 2900 + item_id)
        self.assertEqual(set(self.records), {2900 + item_id for item_id in STOCK_IDS - ORIGINALS})

    def test_replicas_preserve_what_players_recognize_and_disable_original_world_hooks(self):
        for item_id in STOCK_IDS - ORIGINALS:
            with self.subTest(stock_id=item_id):
                source = self.stock[item_id]
                copy = self.records[2900 + item_id]
                for field in ("Name", "TexturePath", "TextureIndex", "Flavor"):
                    self.assertEqual(copy[field], source[field])
                self.assertTrue(copy["Description"].startswith("Archive replica."))
                if source["Description"]:
                    self.assertIn(source["Description"], copy["Description"])
                for field in ("AbilityID", "MapForBiomeID", "IncreaseMaxCapacityForItemID", "IncreaseMaxCapacityBy"):
                    self.assertIsNone(copy[field])
                for field in ("IsCombat", "IsConsumable", "IsSellable", "AutoLostAndFound"):
                    self.assertFalse(copy[field])
                self.assertEqual((copy["Cost"], copy["MaxCapacity"], copy["SpecialBonus"]), (1, 1, 0))

    def test_native_job_reagents_use_the_ids_their_abilities_consume(self):
        abilities = read_database(self.game, "ability")
        reagents = {
            mod["Value1"] for ability in abilities.values()
            for mod in ability["AbilityMods"] if mod["Tag"] == 123
        }
        self.assertIn(263, reagents)
        for item_id in reagents:
            self.assertEqual(self.coverage[item_id]["campaign_id"], item_id)
        for item_id in ORIGINALS - {263}:
            ability = abilities[self.stock[item_id]["AbilityID"]]
            self.assertTrue(ability["FieldEnabled"])
            self.assertFalse(ability["BattleDisabled"])
            self.assertTrue({124, 127, 135, 140, 141, 200}.isdisjoint(
                mod["Tag"] for mod in ability["AbilityMods"]
            ))
        for item_id in (46, 129, 153, 193):
            self.assertEqual(self.coverage[item_id]["mode"], "replica")
            self.assertIn("utility", self.coverage[item_id]["reason"])

    def test_all_shop_entries_are_unique_and_have_positive_prices_without_resale_profit(self):
        steps = self.npc["NpcData"]["Pages"][0]["Actions"]
        gate = next(step for step in steps if step["ActionType"] == 3)
        condition = gate["Data"]["Condition"]
        self.assertEqual((condition["ConditionType"], condition["Data"]["Scope"],
                          condition["Data"]["VariableKey"], condition["Data"]["Flag"]),
                         (3, 2, FINALE_WON, True))
        self.assertFalse(any(step["ActionType"] == 5 for step in actions_in(gate["Data"]["ConditionActionsFalse"])))
        shops = [step["Data"]["Stock"] for step in actions_in(gate["Data"]["ConditionActionsTrue"])
                 if step["ActionType"] == 5]
        self.assertEqual(len(shops), 8)
        self.assertTrue(all(shops))
        offers = [entry for shop in shops for entry in shop]
        self.assertEqual(len(offers), len({entry["LootValue"] for entry in offers}))
        self.assertEqual({entry["LootValue"] for entry in offers},
                         {entry["campaign_id"] for entry in self.coverage.values()})
        for entry in offers:
            self.assertEqual(entry["LootType"], 1)
            item_id = entry["LootValue"]
            record = self.records.get(item_id) or self.stock[item_id]
            paid = record["Cost"] * entry["CostRate"] // 100
            self.assertGreater(paid, 0)
            if record["IsSellable"]:
                self.assertGreaterEqual(paid, record["Cost"] // 2)

    def test_archive_is_walkable_from_the_hall(self):
        world = Overworld()
        position = self.npc["Coord"]
        point = position["X"], position["Z"]
        walkable = {cell for cell, (top, material) in world.surface.items()
                    if top == FLOOR and material != 246
                    and all(not world.voxel(cell[0], y, cell[1]) & 255 for y in range(FLOOR + 1, FLOOR + 4))}
        self.assertEqual(position["Y"], FLOOR + 1)
        self.assertIn(point, reachable(HALL, walkable))


if __name__ == "__main__":
    unittest.main()
