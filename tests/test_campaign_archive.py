from collections import Counter
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "prototype_v010/tools"))
from campaign_archive import archive_events, build_archive, remap_ability_conditions
from campaign_data import FINALE_WON, read_database
from world_preview import Overworld


GAME = Path("C:/Program Files (x86)/Steam/steamapps/common/Crystal Project")


def actions(value):
    if isinstance(value, dict):
        if "ActionType" in value:
            yield value
        for item in value.values():
            yield from actions(item)
    elif isinstance(value, list):
        for item in value:
            yield from actions(item)


class CampaignArchiveTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.source = read_database(GAME, "monster")
        cls.archive = build_archive(GAME)

    def test_covers_all_stock_bosses_and_rivals_with_explicit_exhibits(self):
        self.assertEqual(len(self.source), 323)
        self.assertEqual(set(self.archive.exhibits), {0, 16, *range(80, 86), *range(202, 207), *range(280, 283)})
        self.assertEqual(self.archive.covered_ids, set(self.source) - self.archive.exhibits.keys())
        self.assertEqual(sum(self.source[i]["IsBoss"] for i in self.archive.covered_ids), 62)
        self.assertEqual(sum(self.source[i]["IsPvp"] for i in self.archive.covered_ids), 37)
        ids = {row["ID"] for row in self.archive.monsters}
        self.assertEqual(ids, {4000 + i for i in self.archive.covered_ids})
        self.assertEqual(ids, {member["MonsterID"] for row in self.archive.troops for member in row["Members"]})
        self.assertEqual({item["Source ID"] for item in self.archive.coverage()}, set(self.source))

    def test_attainable_templates_keep_stock_appearances_and_award_nothing(self):
        for row in self.archive.monsters:
            source = self.source[row["ID"] - 4000]
            self.assertEqual(row["Name"], source["Name"])
            self.assertEqual(row["TexturePath"], source["TexturePath"])
            self.assertEqual(row["IsPvp"], source["IsPvp"])
            self.assertTrue(12 <= row["Level"] <= 20)
            self.assertTrue(1 <= row["HP"] <= 3000)
            self.assertTrue(row["Actions"])
            self.assertEqual([row["Exp"], row["JP"], row["Money"], row["ItemDrops"], row["ItemSteals"]], [0, 0, 0, [], []])
        self.assertGreater(sum(trial.stock_formation is not None for trial in self.archive.trials), 65)

    def test_transformation_and_ability_history_follow_the_scaled_monsters(self):
        moves = {row["ID"]: row for row in self.archive.abilities}
        by_id = {row["ID"]: row for row in self.archive.monsters}
        for ability, result in [(3842, 4196), (3885, 4150), (4190, 4072)]:
            self.assertIn(result, by_id)
            self.assertTrue(any(mod["Tag"] == 133 and mod["Value1"] == result for mod in moves[ability]["AbilityMods"]))
        puppetmaster = by_id[4148]
        self.assertIn(3885, {step["AbilityID"] for step in puppetmaster["Actions"]})
        self.assertTrue(any(step["AllyMonsterIDFilter"] == 4149 for step in puppetmaster["Actions"]))
        conditions = [{"CondVar": 97, "Data1": 85, "SubConds": [
            {"CondVar": 63, "Data1": 85, "SubConds": None},
        ]}]
        remap_ability_conditions(conditions, {85: 3885})
        self.assertEqual(conditions[0]["Data1"], 85)
        self.assertEqual(conditions[0]["SubConds"][0]["Data1"], 3885)

    def test_archive_battles_require_finale_and_explicit_start(self):
        world = Overworld()
        landings = {site["point"] for site in world.sites}
        occupied = set(landings)
        entities = archive_events(self.archive, world, occupied)
        self.assertEqual(len(entities), 9)
        self.assertEqual(len(occupied - landings), 9)
        referenced = Counter()
        for record in entities:
            section = record["NpcData"]["Pages"][0]["Actions"][1]["Data"]
            self.assertEqual(section["Condition"]["Data"]["VariableKey"], FINALE_WON)
            self.assertFalse(any(a["ActionType"] == 27 for a in actions(section["ConditionActionsFalse"])))
            for item in actions(section["ConditionActionsTrue"]):
                if item["ActionType"] == 27:
                    data = item["Data"]
                    self.assertTrue(data["NoLoot"] and data["IsTraining"])
                    referenced[data["TroopID"]] += 1
                elif item["ActionType"] == 14:
                    self.assertLessEqual(len(item["Data"]["Choices"]), 9)
        self.assertEqual(referenced, Counter({row["ID"]: 1 for row in self.archive.troops}))


if __name__ == "__main__":
    unittest.main()
