from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "prototype_v010/tools"))
from campaign_data import QUEST, lore, seal_flag
from campaign_events import dungeon_events
from campaign_region_quests import REPLAY, activity_events, journal_activity, required_activity
from simulate_rc5_playthrough import Replay, coords
from world_preview import FLOOR, HEADQUARTERS, SIZE, Overworld


class LiveLayoutReplay(Replay):
    def __init__(self, layout, entities):
        x, z = HEADQUARTERS
        mod = {
            "Entities": entities, "Items": [], "Equipment": [], "Monsters": [], "Troops": [],
            "System": {"TeleportPoints": [{"Coord": {"X": x, "Y": FLOOR + 1, "Z": z + 1}}], "StartingLoot": []},
        }
        self.layout = layout
        self.index = {(SIZE // 16 - 1, SIZE // 16 - 1): None}
        super().__init__(mod, self, [])

    def voxel(self, x, y, z):
        return self.layout.voxel(x, y, z) & 255


class RegionalQuestsTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.layout = Overworld()
        cls.canonical = {site["point"] for site in cls.layout.sites}
        cls.occupied = set(cls.canonical)
        cls.entities = activity_events(cls.layout, cls.occupied)

    def test_familiar_reports_follow_recruited_companions_once(self):
        companions = (
            ("Thornwake", "Mira", 23), ("Glasswind", "Elowen", 15),
            ("Astravale", "Lysandra", 3), ("Bellsunder", "Cato", 9),
            ("Sunchasm", "Zahra", 11), ("Emberfall", "Dara", 10),
            ("Gloamfen", "Selene", 6), ("Duskwater", "Finn", 2),
        )
        for realm, companion, job_id in companions:
            with self.subTest(realm=realm):
                replay = LiveLayoutReplay(self.layout, self.entities)
                key = f"THS_Activity_{realm}_Home"
                recognized = f"THS_Activity_{realm}_Recognized"
                answers = (0,) if realm == "Thornwake" else ()
                # A matching legacy origin or protagonist class is not a recruit.
                replay.variables[2, "HS_OriginChoice"] = job_id + 1
                replay.talk(key, *answers)
                self.assertFalse(replay.flags.get(recognized))
                replay.log.clear()
                replay.variables[2, "HS_OriginChoice"] = 0
                replay.flags[f"HS_Recruited_{job_id:02d}"] = True
                replay.talk(key, *answers)
                self.assertTrue(replay.flags.get(recognized))
                reports = [event["text"] for event in replay.log if event["event"] == "dialogue"]
                familiarity = next(text for text in reports if companion in text)
                self.assertFalse(familiarity.startswith(f"{companion},"))
                replay.talk(key, *answers)
                reports = [event["text"] for event in replay.log if event["event"] == "dialogue"]
                self.assertEqual(reports.count(familiarity), 1)

    def test_complete_all_activities_and_revisit_after_each_seal(self):
        replay = LiveLayoutReplay(self.layout, self.entities)
        for realm in ("Duskwater", "Bellsunder", "Sunchasm", "Thornwake", "Glasswind", "Emberfall", "Astravale", "Gloamfen"):
            with self.subTest(realm=realm):
                for key, choices in REPLAY[realm]:
                    replay.talk(key, *choices)
                self.assertTrue(replay.flags.get(f"THS_Activity_{realm}_Done"))
                self.assertTrue(replay.flags.get(f"THS_Activity_{realm}_Debrief"))
                reward_before = replay.gold, replay.loot.copy()
                replay.talk(f"THS_Activity_{realm}_Home")
                self.assertEqual((replay.gold, replay.loot), reward_before)
                replay.flags[seal_flag(realm)] = True
                replay.talk(f"THS_Activity_{realm}_Home")
                self.assertTrue(replay.flags.get(f"THS_Activity_{realm}_Restored"))
                restored_before = replay.gold, replay.loot.copy()
                replay.talk(f"THS_Activity_{realm}_Home")
                self.assertEqual((replay.gold, replay.loot), restored_before)

    def test_required_activities_recover_from_wrong_answers_or_early_arrival(self):
        replay = LiveLayoutReplay(self.layout, self.entities)
        replay.talk("THS_Activity_Duskwater_Home")
        replay.talk("THS_Activity_Duskwater_Marks")
        replay.talk("THS_Activity_Duskwater_Home")
        self.assertFalse(replay.flags.get("THS_Activity_Duskwater_Done"))
        replay.talk("THS_Activity_Duskwater_Wreck")
        replay.talk("THS_Activity_Duskwater_Home", 2)
        self.assertFalse(replay.flags.get("THS_Activity_Duskwater_Done"))
        replay.talk("THS_Activity_Duskwater_Home", 1)
        self.assertTrue(replay.flags.get("THS_Activity_Duskwater_Done"))

        replay.talk("THS_Activity_Bellsunder_Bell")
        replay.talk("THS_Activity_Bellsunder_Pin")
        replay.talk("THS_Activity_Bellsunder_Bell", 1, 0)
        replay.talk("THS_Activity_Bellsunder_Bell", 3)
        self.assertFalse(replay.flags.get("THS_Activity_Bellsunder_Done"))
        replay.talk("THS_Activity_Bellsunder_Bell", 1, 2, 3)
        self.assertTrue(replay.flags.get("THS_Activity_Bellsunder_Done"))

    def test_optional_choices_change_recovery_and_the_report_at_home(self):
        replay = LiveLayoutReplay(self.layout, self.entities)
        replay.talk("THS_Activity_Gloamfen_Lamp")
        replay.talk("THS_Activity_Gloamfen_Wake", 1)
        self.assertEqual(replay.inns, 1)
        replay.talk("THS_Activity_Gloamfen_Wake")
        self.assertEqual(replay.inns, 1)

        replay.talk("THS_Activity_Emberfall_Crew")
        replay.talk("THS_Activity_Emberfall_Forge", 2)
        replay.talk("THS_Activity_Emberfall_Home")
        reports = [event["text"] for event in replay.log if event["event"] == "dialogue"]
        self.assertIn("The nurse hoisted the first bucket herself. The patient in the next bed counted every turn.", reports)
        self.assertTrue(replay.flags.get("THS_Activity_Emberfall_ClinicRepair"))

    def test_archdemons_do_not_require_any_activity(self):
        story = lore()
        replay = LiveLayoutReplay(self.layout, [*self.entities, *dungeon_events(story, self.layout)])
        replay.flags[QUEST] = True
        order = list(story["realms"])
        for realm, clue in (("Bellsunder", "Underbell Passage"), ("Duskwater", "Weeping Wreck")):
            with self.subTest(realm=realm):
                guardian = f"THS_First_{order.index(realm)}"
                replay.talk(guardian, 0)
                self.assertFalse(replay.flags.get(f'THS_Activity_{realm}_Done'))
                for key, choices in REPLAY[realm]:
                    replay.talk(key, *choices)
                replay.talk(guardian, 0)
        replay.talk(f"THS_First_{order.index('Thornwake')}", 0)

    def test_placement_and_public_journal(self):
        points = [tuple(coords(row["Coord"])[axis] for axis in (0, 2)) for row in self.entities]
        self.assertEqual(len(set(points)), len(points))
        self.assertTrue(set(points).isdisjoint(self.canonical))
        for realm in REPLAY:
            action = journal_activity(realm)
            self.assertEqual(action["Data"]["Condition"]["Data"]["VariableKey"], f"THS_Activity_{realm}_Done")
            gate = required_activity(realm)
            self.assertIsNone(gate)


if __name__ == "__main__":
    unittest.main()
