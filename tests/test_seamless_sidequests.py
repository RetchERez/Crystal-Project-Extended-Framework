"""Native action/flag replay for optional content; geometry is tested separately."""
from pathlib import Path
import json
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "prototype_v010/tools"))
from campaign_data import SUPPLY_IDS
from seamless_sidequests import CANON, QUESTS, REALMS, REPLAY, add_sidequests, sidequest_entities, state
from simulate_rc5_playthrough import Replay


class Placement:
    index = {(7, 7): None}

    def __init__(self):
        self.quest_points = {
            realm: {role: (5 + 12 * index, 10, 10 + 6 * number)
                    for number, role in enumerate(("giver", "site", "site2"))}
            for index, realm in enumerate(REALMS)
        }

    def biome_at(self, x, y, z):
        return 1


class NativeReplay(Replay):
    """Reuse the campaign action evaluator on a flat fixture, with native flags."""
    def __init__(self, entities):
        world = Placement()
        mod = {"Version": "1.0.1", "Entities": entities, "Items": [], "Equipment": [],
               "Monsters": [], "Troops": [], "System": {"StartingLoot": [],
               "TeleportPoints": [{"Coord": {"X": 1, "Y": 10, "Z": 2}}]}}
        super().__init__(mod, world, [])

    def voxel(self, x, y, z):
        return 17 if y == 9 else 0


def actions_in(actions):
    for step in actions:
        yield step
        if step["ActionType"] == 3:
            yield from actions_in(step["Data"]["ConditionActionsTrue"])
            yield from actions_in(step["Data"]["ConditionActionsFalse"])


class SeamlessSideQuestsTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.entities = sidequest_entities(Placement())

    def replay(self, realm, alternate=False):
        replay = NativeReplay(self.entities)
        visits = list(REPLAY[realm])
        if alternate:
            # Equal-reward choices live at the site for visits/deliveries,
            # and at home for the wage-ledger report.
            index = 1 if QUESTS[realm]["kind"] in ("delivery_choice", "visit_choice") else len(visits) - 1
            visits[index] = visits[index][0], (2,)
        for key, answers in visits:
            replay.talk(key, *answers)
        return replay

    def test_all_eight_finish_independently_in_reverse_order_and_reward_once(self):
        replay = NativeReplay(self.entities)
        self.assertTrue(replay.native_flags)
        for realm in reversed(REALMS):
            before = replay.gold
            for key, answers in REPLAY[realm]:
                replay.talk(key, *answers)
            self.assertTrue(replay.flags[state(realm, "Done")])
            self.assertEqual(replay.gold - before, QUESTS[realm]["gold"])
            snapshot = replay.gold, replay.loot.copy()
            for role in ("giver", "site", "site2") if "site2" in QUESTS[realm] else ("giver", "site"):
                replay.talk(state(realm, role))
            self.assertEqual((replay.gold, replay.loot), snapshot)
        self.assertEqual(replay.gold, sum(q["gold"] for q in QUESTS.values()))
        self.assertEqual(sum(replay.loot.values()), sum(q["count"] for q in QUESTS.values()))

    def test_early_arrival_declining_and_leaving_never_commit_progress(self):
        for realm, q in QUESTS.items():
            with self.subTest(realm=realm):
                replay = NativeReplay(self.entities)
                replay.talk(state(realm, "site"))
                if "site2" in q:
                    replay.talk(state(realm, "site2"))
                self.assertFalse(replay.flags)
                replay.talk(state(realm, "giver"), 0)
                replay.talk(state(realm, "giver"), 2)
                self.assertFalse(replay.flags)
                self.assertEqual(replay.gold, 0)
                replay.talk(state(realm, "giver"), 1)
                self.assertTrue(replay.flags[state(realm, "Accepted")])
                replay.talk(state(realm, "giver"))
                self.assertFalse(replay.flags.get(state(realm, "Done")))

    def test_wrong_answers_recover_without_spending_or_destroying_items(self):
        for realm in ("Glasswind", "Astravale", "Bellsunder"):
            with self.subTest(realm=realm):
                replay = NativeReplay(self.entities)
                visits = REPLAY[realm]
                choice_index = 1 if realm == "Bellsunder" else len(visits) - 1
                for key, answers in visits[:choice_index]:
                    replay.talk(key, *answers)
                key = visits[choice_index][0]
                replay.talk(key, 0)
                replay.talk(key, 2)
                self.assertFalse(replay.flags.get(state(realm, "Done")))
                self.assertFalse(replay.flags.get(state(realm, "Worked")))
                self.assertEqual((replay.gold, sum(replay.loot.values())), (0, 0))
                replay.talk(key, 1)
                for key, answers in visits[choice_index + 1:]:
                    replay.talk(key, *answers)
                self.assertTrue(replay.flags[state(realm, "Done")])

    def test_both_personal_choices_have_identical_rewards(self):
        for realm in ("Sunchasm", "Emberfall", "Gloamfen"):
            with self.subTest(realm=realm):
                first = self.replay(realm)
                second = self.replay(realm, alternate=True)
                self.assertEqual((first.gold, first.loot), (second.gold, second.loot))
                self.assertTrue(second.flags[state(realm, "ChoiceB")])
                self.assertTrue(second.flags[state(realm, "Done")])

    def test_two_stops_require_both_and_support_either_order(self):
        for realm in ("Glasswind", "Astravale", "Duskwater"):
            with self.subTest(realm=realm):
                replay = NativeReplay(self.entities)
                replay.talk(state(realm, "giver"), 1)
                replay.talk(state(realm, "site2"))
                replay.talk(state(realm, "site2"))
                replay.talk(state(realm, "giver"))
                self.assertFalse(replay.flags.get(state(realm, "Done")))
                replay.talk(state(realm, "site"))
                replay.talk(state(realm, "giver"), *((1,) if realm != "Duskwater" else ()))
                self.assertTrue(replay.flags[state(realm, "Done")])

    def test_persistent_flags_survive_save_model_and_local_answers_do_not(self):
        replay = NativeReplay(self.entities)
        replay.talk(state("Bellsunder", "giver"), 1)
        replay.talk(state("Bellsunder", "site"), 1)
        resumed = NativeReplay(self.entities)
        resumed.flags = json.loads(json.dumps(replay.flags))
        resumed.talk(state("Bellsunder", "giver"))
        self.assertTrue(resumed.flags[state("Bellsunder", "Done")])
        # The earlier answer 1 must not silently accept a different quest.
        resumed.talk(state("Thornwake", "giver"), 0)
        self.assertFalse(resumed.flags.get(state("Thornwake", "Accepted")))
        self.assertEqual(resumed.gold, QUESTS["Bellsunder"]["gold"])

    def test_native_records_are_optional_and_have_no_campaign_mutations(self):
        self.assertEqual(len(self.entities), 19)
        self.assertEqual(len({row["ID"] for row in self.entities}), len(self.entities))
        self.assertEqual(len({tuple(row["Coord"].values()) for row in self.entities}), len(self.entities))
        allowed = {0, 1, 2, 3, 6, 8, 14}
        for row in self.entities:
            for step in actions_in(row["NpcData"]["Pages"][0]["Actions"]):
                self.assertIn(step["ActionType"], allowed)
                data = step["Data"]
                if step["ActionType"] == 6:
                    self.assertTrue(data["VariableKey"].startswith("THS_SideQuest_"))
                    self.assertEqual(data["Scope"], 2)
                if step["ActionType"] == 3 and data["Condition"]["ConditionType"] == 4:
                    self.assertEqual(data["Condition"]["Data"]["Scope"], 0)
                if step["ActionType"] == 8:
                    self.assertIn(data["LootType"], (1, 3))
                    if data["LootType"] == 1:
                        self.assertIn(data["LootValue"], SUPPLY_IDS)
                        self.assertIn(data["Count"], (1, 2))
                    else:
                        self.assertTrue(20 <= data["LootValue"] <= 50)
        rows = []
        self.assertEqual(add_sidequests(Placement(), rows), self.entities)
        with self.assertRaises(ValueError):
            add_sidequests(Placement(), rows)

    def test_extra_homes_preserve_existing_names_and_all_towns_reach_ten(self):
        existing = json.loads((CANON / "SETTLEMENTS.json").read_text(encoding="utf-8"))
        extras = json.loads((CANON / "SEAMLESS_SETTLEMENTS.json").read_text(encoding="utf-8"))
        names = {resident[0] for homes in existing.values() for home in homes for resident in home[2:]}
        new_names = set()
        for realm in REALMS:
            self.assertEqual(len(existing[realm]) + len(extras[realm]), 10)
            self.assertTrue({home[0] for home in existing[realm]}.isdisjoint(home["name"] for home in extras[realm]))
            for home in extras[realm]:
                self.assertEqual(len(home["residents"]), 2)
                for resident in home["residents"]:
                    self.assertNotIn(resident["name"], names | new_names)
                    new_names.add(resident["name"])
                    self.assertTrue(resident["role"])
                    self.assertTrue(1 <= len(resident["lines"]) <= 2)
                    self.assertTrue(all(resident["lines"]))
        self.assertEqual(len(new_names), 80)
        for realm in ("Glasswind", "Gloamfen"):
            self.assertTrue(any(home["kind"] == "shop" for home in extras[realm]))


if __name__ == "__main__":
    unittest.main()
