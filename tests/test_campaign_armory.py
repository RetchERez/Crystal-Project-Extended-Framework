"""Check the optional stock equipment against the official local database."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "prototype_v010/tools"))
from campaign_data import FINALE_WON, read_database

GAME = Path("C:/Program Files (x86)/Steam/steamapps/common/Crystal Project")


def descendants(node):
    if isinstance(node, list):
        for child in node:
            yield from descendants(child)
    elif isinstance(node, dict):
        yield node
        for child in node.values():
            yield from descendants(child)


class ArmoryTest(unittest.TestCase):
    def test_complete_usable_stock_is_only_offered_after_the_finale(self):
        module = Path(__file__).resolve().parents[1] / "prototype_v010/tools/campaign_armory.py"
        self.assertTrue(module.is_file(), "Missing postgame equipment catalog")
        from campaign_armory import armory_entity, armory_records

        stock = read_database(GAME, "equipment")
        records = armory_records(stock)
        self.assertEqual(len(records), 582)
        for record in records:
            original = stock[record["ID"] - 6000]
            self.assertEqual((record["Name"], record["EquipmentType"], record["TexturePath"]),
                             (original["Name"], original["EquipmentType"], original["TexturePath"]))
            self.assertLessEqual(record["Cost"], 300)
            self.assertFalse(record["Name"].startswith("Test "))
        page = armory_entity(records)["NpcData"]["Pages"][0]["Actions"]
        gate = page[1]["Data"]
        self.assertEqual(gate["Condition"]["Data"]["VariableKey"], FINALE_WON)
        self.assertFalse(any(row.get("ActionType") == 5 for row in descendants(gate["ConditionActionsFalse"])))
        offered = [
            inventory["LootValue"]
            for row in descendants(gate["ConditionActionsTrue"]) if row.get("ActionType") == 5
            for inventory in row["Data"]["Stock"]
        ]
        self.assertCountEqual(offered, [row["ID"] for row in records])
