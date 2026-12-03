"""Replay Nan's optional one-at-a-time requests using native action semantics."""
import importlib.util
import json
from pathlib import Path
import sys
import unittest

TOOLS = Path(__file__).resolve().parents[1] / "prototype_v010/tools"
sys.path.insert(0, str(TOOLS))
from entity_authoring import entity
from simulate_rc5_playthrough import Replay

SPEC = importlib.util.find_spec("campaign_radiant")
if SPEC:
    import campaign_radiant as radiant
else:
    radiant = None

DESTINATIONS = [{"name": f"Keeper {i + 1}", "site": f"Wayhouse {i + 1}", "region": f"Realm {i + 1}"}
                for i in range(8)]


class Placement:
    index = {(0, 0): None}


class FixedRoll:
    def __init__(self, job):
        self.job, self.calls = job, 0

    def randint(self, low, high):
        assert (low, high) == (1, 24)
        self.calls += 1
        return self.job


class NativeReplay(Replay):
    def __init__(self, entities, job=1):
        mod = {"Version": "1.0.1", "Entities": entities, "Items": [{"ID": 1800, "Name": "Field Tonic", "MaxCapacity": 999},
                {"ID": 1803, "Name": "Deepbrew Tonic", "MaxCapacity": 999}],
               "Equipment": [], "Monsters": [], "Troops": [], "System": {"StartingLoot": [],
               "TeleportPoints": [{"Coord": {"X": 1, "Y": 10, "Z": 2}}]}}
        super().__init__(mod, Placement(), [])
        self.random = FixedRoll(job)

    def voxel(self, x, y, z):
        return 17 if y == 9 else 0


def all_actions(steps):
    for step in steps:
        yield step
        if step["ActionType"] == 3:
            yield from all_actions(step["Data"]["ConditionActionsTrue"])
            yield from all_actions(step["Data"]["ConditionActionsFalse"])


class RadiantRequestTest(unittest.TestCase):
    def require_module(self):
        self.assertIsNotNone(radiant, "The requested campaign_radiant API is missing")

    def make(self, job=1):
        self.require_module()
        entities = [entity(1, (1, 10, 1), "Nan", "Nan", radiant.journal_steps(DESTINATIONS))]
        entities += [entity(i + 2, (i + 3, 10, 2), f"Site{i}", dest["name"], radiant.objective_steps(i))
                     for i, dest in enumerate(DESTINATIONS)]
        return NativeReplay(entities, job)

    def state(self, replay):
        return (replay.flags.get("THS_Radiant_Active", False), replay.flags.get("THS_Radiant_Done", False),
                replay.variables.get((2, "THS_Radiant_Job"), 0))

    def accept(self, replay):
        replay.talk("Nan", 1, 1)

    def claim(self, replay):
        replay.talk("Nan", 2, 1)

    def test_api_is_available(self):
        self.require_module()

    def test_all_24_jobs_require_correct_site_and_report_once(self):
        for job in range(1, 25):
            with self.subTest(job=job):
                replay = self.make(job)
                self.assertTrue(replay.native_flags)
                self.accept(replay)
                self.assertEqual(self.state(replay), (True, False, job))
                target = (job - 1) // 3
                for wrong in range(8):
                    if wrong != target:
                        replay.talk(f"Site{wrong}")
                        self.assertFalse(self.state(replay)[1])
                replay.talk("Nan", 2, 0)
                self.assertEqual((replay.gold, sum(replay.loot.values())), (0, 0))
                replay.talk(f"Site{target}")
                self.assertEqual(self.state(replay), (True, True, job))
                self.claim(replay)
                self.assertEqual(self.state(replay), (False, False, 0))
                self.assertEqual((replay.gold, replay.loot[1, 1800]), (25, 1))
                replay.talk("Nan", 2)
                replay.talk(f"Site{target}")
                self.assertEqual((replay.gold, replay.loot[1, 1800]), (25, 1))

    def test_active_request_cannot_reroll_or_overwrite_even_after_objective(self):
        replay = self.make(17)
        self.accept(replay)
        for done in (False, True):
            if done:
                replay.talk("Site5")
            before = self.state(replay)
            replay.talk("Nan", 1)
            replay.talk("Nan", 1)
            self.assertEqual(self.state(replay), before)
            self.assertEqual(replay.random.calls, 1)
            self.assertEqual(replay.gold, 0)

    def test_leaving_or_declining_never_accepts_or_rolls(self):
        for answers in ((0,), (1, 0), (2,)):
            with self.subTest(answers=answers):
                replay = self.make()
                replay.talk("Nan", *answers)
                self.assertEqual(self.state(replay), (False, False, 0))
                self.assertEqual(replay.random.calls, 0)
                self.assertEqual((replay.gold, sum(replay.loot.values())), (0, 0))

    def test_abandon_needs_confirmation_and_never_pays(self):
        for done in (False, True):
            replay = self.make(24)
            self.accept(replay)
            if done:
                replay.talk("Site7")
            before = self.state(replay)
            replay.talk("Nan", 2, 2, 0)
            self.assertEqual(self.state(replay), before)
            replay.talk("Nan", 2, 2, 1)
            self.assertEqual(self.state(replay), (False, False, 0))
            self.assertEqual((replay.gold, sum(replay.loot.values())), (0, 0))
            replay.talk("Site7")
            replay.talk("Nan", 2)
            self.assertEqual(self.state(replay), (False, False, 0))

    def test_repeating_same_request_requires_new_acceptance_and_visit(self):
        replay = self.make(3)
        for completed in range(1, 4):
            self.accept(replay)
            self.assertEqual(self.state(replay), (True, False, 3))
            replay.talk("Site0")
            replay.talk("Site0")
            self.claim(replay)
            self.assertEqual(self.state(replay), (False, False, 0))
            self.assertEqual((replay.gold, replay.loot[1, 1800]), (25 * completed, completed))
            self.assertEqual(replay.random.calls, completed)

    def test_reward_scales_with_current_company_level_and_claims_once(self):
        for level, gold, tonic in ((1, 25, 1800), (5, 35, 1803), (11, 50, 1803), (15, 65, 1803)):
            with self.subTest(level=level):
                replay = self.make(6)
                self.accept(replay)
                replay.talk("Site1")
                # Claim-time company progression determines the reward.
                replay.shop_level = level
                self.claim(replay)
                self.assertEqual((replay.gold, replay.loot[1, tonic]), (gold, 1))
                self.assertEqual(sum(replay.loot.values()), 1)
                replay.talk("Nan", 2)
                self.assertEqual((replay.gold, sum(replay.loot.values())), (gold, 1))

    def test_global_job_and_flags_survive_save_model_without_local_answers(self):
        for done in (False, True):
            replay = self.make(8)
            self.accept(replay)
            if done:
                replay.talk("Site2")
            encoded = json.dumps({"flags": replay.flags,
                                  "numbers": [[scope, key, value] for (scope, key), value in replay.variables.items() if scope == 2]})
            saved = json.loads(encoded)
            resumed = self.make(1)
            resumed.flags = saved["flags"]
            resumed.variables = {(scope, key): value for scope, key, value in saved["numbers"]}
            self.assertEqual(self.state(resumed), (True, done, 8))
            resumed.talk("Nan", 1)
            self.assertEqual(resumed.random.calls, 0)
            if not done:
                resumed.talk("Site2")
            self.claim(resumed)
            self.assertEqual((resumed.gold, resumed.loot[1, 1800]), (25, 1))

    def test_assignment_and_reminder_name_actual_target_site_and_region(self):
        for job in range(1, 25):
            replay = self.make(job)
            self.accept(replay)
            target = DESTINATIONS[(job - 1) // 3]
            assignment = " ".join(row["text"] for row in replay.log if row["event"] == "dialogue")
            for field in ("name", "site", "region"):
                self.assertIn(target[field], assignment)
            replay.log.clear()
            replay.talk("Nan", 1)
            reminder = " ".join(row["text"] for row in replay.log if row["event"] == "dialogue")
            for field in ("name", "site", "region"):
                self.assertIn(target[field], reminder)

    def test_optional_native_actions_do_not_consume_items_or_award_xp(self):
        self.require_module()
        steps = [*radiant.journal_steps(DESTINATIONS), *(s for index in range(8) for s in radiant.objective_steps(index))]
        rolls = []
        for step in all_actions(steps):
            kind, data = step["ActionType"], step["Data"]
            self.assertIn(kind, {1, 3, 6, 7, 8, 14})
            if kind == 6:
                self.assertEqual(data["Scope"], 2)
                self.assertTrue(data["VariableKey"].startswith("THS_Radiant_"))
            if kind == 7 and data["VariableType"] == 3:
                rolls.append(data)
                self.assertEqual((data["Scope"], data["VariableKey"], data["Number"]), (2, "THS_Radiant_Job", 24))
            if kind == 8:
                self.assertIn((data["LootType"], data["LootValue"], data["Count"]),
                              {(3, amount, 1) for amount in (25, 35, 50, 65)} | {(1, tonic, 1) for tonic in (1800, 1803)})
        self.assertEqual(len(rolls), 1)
        main = radiant.journal_steps(DESTINATIONS)[0]
        self.assertEqual([c["AnswerVariableValue"] for c in main["Data"]["Choices"]], [1, 2, 0])

    def test_invalid_destinations_and_objective_indices_are_rejected(self):
        self.require_module()
        for wrong in (DESTINATIONS[:7], DESTINATIONS + DESTINATIONS[:1], [{"name": "", "site": "X", "region": "Y"}] * 8):
            with self.assertRaises(ValueError):
                radiant.journal_steps(wrong)
        for wrong in (-1, 8, "1"):
            with self.assertRaises(ValueError):
                radiant.objective_steps(wrong)


if __name__ == "__main__":
    unittest.main()
