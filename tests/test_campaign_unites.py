from pathlib import Path
import json
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "prototype_v010/tools"))
from campaign_unites import load_unites, unite_events, unite_journal
from test_campaign_reunion import NativePage, npc_actions
from world_preview import FLOOR, HEADQUARTERS, Overworld, reachable


class UniteStoryTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world = Overworld()
        cls.sites = {site["point"] for site in cls.world.sites}
        cls.occupied = cls.sites.copy()
        cls.events = unite_events(cls.world, cls.occupied)

    def test_ten_distinct_techniques_bind_every_permanent_hero(self):
        heroes = {row["name"]: row["job_id"] for row in json.loads((ROOT / "canon/HERO_ROSTER_CANONICAL.json").read_text())}
        techniques = load_unites()
        self.assertEqual(len(techniques), 10)
        self.assertEqual(sorted(len(row["heroes"]) for row in techniques), [2] * 6 + [3] * 4)
        self.assertEqual(sorted(name for row in techniques for name in row["heroes"]), sorted(heroes))
        self.assertEqual([row["ability_id"] for row in techniques], list(range(2300, 2310)))
        for i, row in enumerate(techniques):
            self.assertEqual(tuple(row["jobs"]), tuple(heroes[name] for name in row["heroes"]))
            jobs = ",".join(map(str, row["jobs"]))
            self.assertEqual(row["comments"], f"THS_UNITE|THS_UNITE_{i:02d}|{jobs}|PARTY")
            self.assertGreater(row["participant_mp"], 0)

    def test_bell_tutor_gives_party_instructions_before_the_bell_is_fixed(self):
        steps = npc_actions(next(row for row in self.events if row["NpcData"]["Key"] == "THS_UniteTutor_00"))
        page = NativePage({"HS_Recruited_09"})
        self.assertIn(("text", "Recruit Maris at the unheard chapel path in Bellsunder."), page.interact(steps))
        page.flags.add("HS_Recruited_04")
        trace = page.interact(steps)
        self.assertTrue(any("Cato and Maris in the active party" in line for kind, line in trace if kind == "text"))
        self.assertTrue(any("primary job abilities" in line for kind, line in trace if kind == "text"))
        self.assertFalse(any(line.startswith("Maris:") for kind, line in trace if kind == "text"))
        page.flags.add("THS_Activity_Bellsunder_Done")
        after_the_bell = page.interact(steps)
        self.assertEqual(after_the_bell[:-1], trace)
        self.assertTrue(after_the_bell[-1][1].startswith("Maris:"))

    def test_tutors_are_read_only_before_and_after_their_optional_story(self):
        events = {npc["NpcData"]["Key"]: npc_actions(npc) for npc in self.events}
        for data in load_unites():
            with self.subTest(technique=data["name"]):
                steps = events[data["tutor_key"]]
                recruits = {f"HS_Recruited_{job:02d}" for job in data["jobs"]}
                for available in (set(), recruits, *(recruits - {missing} for missing in recruits)):
                    for story in (set(), {data["requires"]}):
                        original = story | available
                        page = NativePage(original)
                        trace = page.interact(steps, response=1)
                        self.assertEqual(page.flags, original)
                        self.assertFalse(any(kind in ("choice", "flag") for kind, _ in trace))
                        self.assertTrue(any(data["effect"] in line for kind, line in trace if kind == "text"))
                        page.flags.add(data["flag"])
                        self.assertEqual(page.interact(steps, response=1), trace)

    def test_journal_lists_party_members_effect_and_which_ability_menu_to_open(self):
        page = NativePage()

        def journal():
            return "\n".join(line for kind, line in page.interact(unite_journal("Bellsunder")) if kind == "text")

        text = journal()
        self.assertIn("Accompanist Della in Hymnfall", text)
        self.assertIn("Heals all living allies and clears their negative statuses", text)
        self.assertIn("Recruit Cato", text)
        self.assertIn("Recruit Maris", text)
        page.flags.add("HS_Recruited_09")
        self.assertNotIn("Recruit Cato", journal())
        self.assertIn("Recruit Maris", journal())
        page.flags.add("HS_Recruited_04")
        text = journal()
        self.assertIn("Cato and Maris in the active party", text)
        self.assertIn("primary job abilities", text)
        page.flags.add("THS_Activity_Bellsunder_Done")
        self.assertEqual(journal(), text)
        page.flags.add("THS_UNITE_00")
        self.assertEqual(journal(), text)

    def test_tutors_and_journal_cover_each_local_settlement(self):
        world = self.world
        clean = {point for point in world.surface if world.surface[point][1] != 246
                 and all(world.voxel(point[0], y, point[1]) & 255 == 0 for y in range(FLOOR + 1, FLOOR + 4))}
        walked = reachable(HEADQUARTERS, clean)
        points = {(row["Coord"]["X"], row["Coord"]["Z"]) for row in self.events}
        self.assertEqual(len(points), 10)
        self.assertEqual(points, self.occupied - self.sites)
        self.assertTrue(points <= walked)
        self.assertTrue(all(world.safe_settlement(point, margin=0) for point in points))
        for realm in world.realm_centers:
            self.assertTrue(unite_journal(realm))


if __name__ == "__main__":
    unittest.main()
