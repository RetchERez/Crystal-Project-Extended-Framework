"""Check that Unite records use native action costs, targeting, and effects."""
import sys
import unittest
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "prototype_v010/tools"))
from campaign_data import read_database

GAME = Path("C:/Program Files (x86)/Steam/steamapps/common/Crystal Project")


class UniteAbilityTest(unittest.TestCase):
    def test_common_bell_is_a_party_heal_and_native_debuff_cleanse(self):
        self.assertTrue((ROOT / "prototype_v010/tools/unite_abilities.py").is_file(),
                        "The native Common Bell ability is missing")
        from unite_abilities import unite_ability_records

        data = read_database(GAME, "ability")
        common_bell = {
            "ability_id": 2300, "name": "Common Bell", "comments": "THS_UNITE|THS_UNITE_00|9,4",
            "profile": "team_heal_cleanse", "heroes": ("Cato", "Maris"), "participant_mp": 8,
            "effect": "Restores living allies and clears debuffs.",
        }
        row, = unite_ability_records(data, [common_bell])
        self.assertEqual(row["ID"], 2300)
        self.assertEqual(row["Comments"], common_bell["comments"])
        self.assertEqual((row["Scope"], row["Target"], row["MPCost"]), (1, 1, 8))
        self.assertEqual([row[cost] for cost in ("HPCost", "APCost", "CTCost", "CDCost")], [0] * 4)
        self.assertFalse(row["FieldEnabled"])
        self.assertFalse(row["IsSightLearned"])
        self.assertTrue(row["ScopeLocked"])
        self.assertLess(row["BasePower"], 0)
        self.assertLess(row["ScalingPower"], 0)
        self.assertEqual(row["AbilityMods"], [{"Tag": 75, "Value1": 2, "Value2": 0}])

    def test_every_story_unite_builds_a_native_ability(self):
        from campaign_unites import load_unites
        from unite_abilities import unite_ability_records

        catalog = load_unites()
        abilities = unite_ability_records(read_database(GAME, "ability"), catalog)
        self.assertEqual([row["ID"] for row in abilities], list(range(2300, 2310)))
        self.assertEqual(Counter(job for unite in catalog for job in unite["jobs"]), Counter(range(24)))
        statuses = read_database(GAME, "status")
        for info, ability in zip(catalog, abilities, strict=True):
            self.assertEqual(ability["Comments"], info["comments"])
            self.assertEqual(ability["MPCost"], info["participant_mp"])
            self.assertTrue(all(effect["StatusID"] in statuses for effect in ability["TargetStatuses"]))
            self.assertEqual(sum(ability[cost] for cost in ("HPCost", "APCost", "CTCost", "CDCost")), 0)
            self.assertFalse(ability["FieldEnabled"] or ability["BattleDisabled"] or ability["IsSightLearned"])
        self.assertEqual({row["StatusID"] for row in abilities[4]["TargetStatuses"]}, {32, 33})
        self.assertEqual({row["StatusID"] for row in abilities[8]["TargetStatuses"]}, {12, 14})
        self.assertEqual({row["Count"] for row in abilities[8]["TargetStatuses"]}, {3})
