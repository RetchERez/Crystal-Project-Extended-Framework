import json
import pathlib
import subprocess
import sys
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
GAME = pathlib.Path(r"C:\Program Files (x86)\Steam\steamapps\common\Crystal Project")


def walk(value):
    if isinstance(value, dict):
        yield value
        for child in value.values():
            yield from walk(child)
    elif isinstance(value, list):
        for child in value:
            yield from walk(child)


class OriginFlowTest(unittest.TestCase):
    def test_all_origins_use_one_room_and_two_fixed_companions(self):
        with tempfile.TemporaryDirectory() as folder:
            mod_path = pathlib.Path(folder) / "hall.json"
            subprocess.run(
                [sys.executable, str(ROOT / "prototype_v010/tools/build_v010.py"),
                 "--game-root", str(GAME), "--output", str(mod_path),
                 "--roster-output", str(pathlib.Path(folder) / "roster.json")],
                check=True, capture_output=True, text=True,
            )
            mod = json.loads(mod_path.read_text(encoding="utf-8"))
        entities = mod["Entities"]
        self.assertEqual(len(entities), 28)
        heroes = [e for e in entities if e["NpcData"]["Key"].startswith("HS_Hero_")]
        self.assertEqual(len(heroes), 24)
        self.assertEqual({e["NpcData"]["Outfits"][0]["Name"].split(" (")[0] for e in heroes},
                         {row["name"] for row in json.loads((ROOT / "canon/HERO_ROSTER_CANONICAL.json").read_text(encoding="utf-8"))})
        center = next(e for e in entities if e["NpcData"]["Key"] == "HS_Ledger")
        center_actions = list(walk(center["NpcData"]["Pages"]))
        teleports = [a for a in center_actions if a.get("ActionType") == 51]
        self.assertEqual(len(teleports), 24)
        self.assertEqual({tuple(offset[axis] for axis in ("X", "Y", "Z"))
                          for offset in (t["Data"]["Offset"] for t in teleports)}, {(0, 0, 35)})
        self.assertEqual({e["NpcData"]["Key"] for e in entities if e["ID"] >= 99300},
                         {"HS_SharedRecruit_00", "HS_SharedRecruit_01"})
        recruits = [e for e in entities if e["NpcData"]["Key"].startswith("HS_SharedRecruit_")]
        self.assertEqual({(e["Coord"]["X"], e["Coord"]["Y"], e["Coord"]["Z"]) for e in recruits},
                         {(12, 133, 44), (18, 133, 44)})
        for recruit in recruits:
            actions = list(walk(recruit["NpcData"]["Pages"]))
            self.assertTrue(any(a.get("ActionType") == 6 and
                                a["Data"]["VariableKey"].startswith("HS_Recruited_") for a in actions))
        guide = next(e for e in entities if e["NpcData"]["Key"] == "HS_SharedReturn")
        self.assertEqual(guide["Coord"], {"X": 15, "Y": 133, "Z": 55})
        self.assertFalse(any(e["NpcData"]["Key"].startswith("HS_OriginRecruit_") for e in entities))


if __name__ == "__main__":
    unittest.main()
