import json
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "prototype_v010" / "tools"))

from campaign_reunion import castle_evidence_entity, finale_witness_steps, reunion_entity
from world_preview import FLOOR, HALL, Overworld, reachable


VICTORY = "THS_UNREMEMBERED_DEFEATED"
REUNION = "THS_REUNION_SEEN"
LEDGER = "THS_KEEPERS_LEDGER_READ"
ROSTER = {f"HS_Recruited_{job_id:02d}" for job_id in range(24)}
HEROES = {
    hero["name"] for hero in
    json.loads((ROOT / "canon" / "HERO_ROSTER_CANONICAL.json").read_text(encoding="utf-8"))
}


class NativePage:
    """Evaluate the limited event instructions these NPC pages use."""
    def __init__(self, flags=()):
        self.flags = set(flags)
        self.numbers = {}
        self.trace = []

    def interact(self, actions, response=0):
        self.trace = []

        def visit(steps):
            for step in steps:
                data = step["Data"]
                match step["ActionType"]:
                    case 0 | 2:
                        pass
                    case 1 | 61:
                        self.trace.append(("text", data["Message"]))
                    case 3:
                        condition = data["Condition"]
                        subject = condition["Data"]
                        key = subject["VariableKey"]
                        match condition["ConditionType"]:
                            case 3:
                                assert subject["Scope"] == 2
                                passed = (key in self.flags) == subject["Flag"]
                            case 4:
                                assert subject["Scope"] == 0
                                passed = self.numbers[key] == subject["Number"]
                            case unexpected:
                                raise AssertionError(f"Unexpected condition {unexpected}")
                        visit(data["ConditionActionsTrue"] if passed != condition["IsNegation"]
                              else data["ConditionActionsFalse"])
                    case 6:
                        assert data["Scope"] == 2 and data["Flag"]
                        self.flags.add(data["VariableKey"])
                        self.trace.append(("flag", data["VariableKey"]))
                    case 7:
                        assert data["Scope"] == 0
                        self.numbers[data["VariableKey"]] = data["Number"]
                    case 14:
                        self.numbers[data["AnswerVariableKey"]] = response
                        self.trace.append(("choice", data["Message"]))
                    case 16:
                        assert data["Scope"] == 0
                        self.numbers[data["VariableKey"]] += data["Number"]
                    case unexpected:
                        raise AssertionError(f"Unexpected action {unexpected}")

        visit(actions)
        return self.trace


def npc_actions(entity):
    return entity["NpcData"]["Pages"][0]["Actions"]


class CampaignReunionTest(unittest.TestCase):
    def test_victory_alone_does_not_allow_the_ensemble_scene(self):
        actions = npc_actions(reunion_entity())
        for missing in ROSTER:
            with self.subTest(missing=missing):
                page = NativePage({VICTORY, *(ROSTER - {missing})})
                trace = page.interact(actions, response=1)
                self.assertFalse(any(kind == "choice" for kind, _ in trace))
                self.assertNotIn(REUNION, page.flags)

    def test_full_roster_alone_does_not_allow_the_ensemble_scene(self):
        page = NativePage(ROSTER)
        self.assertFalse(any(kind == "choice" for kind, _ in page.interact(npc_actions(reunion_entity()))))
        self.assertNotIn(REUNION, page.flags)

    def test_late_recruit_can_complete_the_reunion_once_after_either_ending(self):
        actions = npc_actions(reunion_entity())
        for ending in (set(), {"THS_ENDING_RECORD"}, {"THS_ENDING_NEW"}):
            with self.subTest(ending=ending):
                missing = "HS_Recruited_23"
                page = NativePage({VICTORY, *ending, *(ROSTER - {missing})})
                page.interact(actions, response=1)
                self.assertNotIn(REUNION, page.flags)

                page = NativePage({*page.flags, missing})
                declined = page.interact(actions)
                self.assertEqual(sum(kind == "choice" for kind, _ in declined), 1)
                self.assertNotIn(REUNION, page.flags)

                trace = page.interact(actions, response=1)
                speakers = [line.split(": ", 1)[0] for kind, line in trace
                            if kind == "text" and line.split(": ", 1)[0] in HEROES]
                self.assertEqual(set(speakers), HEROES)
                self.assertEqual(len(speakers), 24)
                self.assertEqual(trace[-1], ("flag", REUNION))
                self.assertTrue(ending <= page.flags)
                self.assertEqual(len(page.interact(actions, response=1)), 1)

    def test_ledger_can_be_revisited_without_rewriting_the_flag(self):
        actions = npc_actions(castle_evidence_entity())
        page = NativePage({"THS_TREE_HEART_OPEN"})
        self.assertEqual(page.interact(finale_witness_steps()), [])
        evidence = page.interact(actions)
        self.assertIn(("flag", LEDGER), evidence)
        self.assertTrue(page.interact(finale_witness_steps()))

        page.flags.add(VICTORY)
        rereading = page.interact(actions)
        self.assertFalse(any(kind == "flag" for kind, _ in rereading))
        self.assertFalse(any("Before you go to the throne" in text for _, text in rereading))
        self.assertEqual(page.interact(finale_witness_steps()), [])

    def test_recruited_companions_add_optional_archive_notes(self):
        actions = npc_actions(castle_evidence_entity())
        page = NativePage({"THS_TREE_HEART_OPEN"})
        self.assertFalse(any(text.startswith("Finn: ") for kind, text in page.interact(actions) if kind == "text"))
        page.flags.add("HS_Recruited_02")
        self.assertTrue(any(text.startswith("Finn: ") for kind, text in page.interact(actions) if kind == "text"))

    def test_both_scenes_are_on_connected_level_floor(self):
        world = Overworld()
        walkable = {point for point, (top, material) in world.surface.items()
                    if top == FLOOR and material != 246
                    and all(not world.voxel(point[0], y, point[1]) & 255 for y in range(FLOOR + 1, FLOOR + 4))}
        for record, start in ((reunion_entity(), HALL), (castle_evidence_entity(), world.finale_arrival)):
            position = record["Coord"]
            point = position["X"], position["Z"]
            self.assertEqual(position["Y"], FLOOR + 1)
            self.assertIn(point, reachable(start, walkable))
            self.assertNotEqual(point, start)


if __name__ == "__main__":
    unittest.main()
