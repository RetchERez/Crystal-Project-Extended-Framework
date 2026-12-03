import json
import pathlib
import subprocess
import sys
import tempfile
import unittest


ROOT = pathlib.Path(__file__).resolve().parents[1]
GAME = pathlib.Path(r"C:\Program Files (x86)\Steam\steamapps\common\Crystal Project")


class CanonBuildTest(unittest.TestCase):
    def test_generated_heroes_match_canon_and_installed_job_ids(self):
        canonical = json.loads((ROOT / "canon/HERO_ROSTER_CANONICAL.json").read_text(encoding="utf-8"))
        with tempfile.TemporaryDirectory() as directory:
            output = pathlib.Path(directory) / "hall.json"
            roster_output = pathlib.Path(directory) / "roster.json"
            subprocess.run(
                [sys.executable, str(ROOT / "prototype_v010/tools/build_v010.py"),
                 "--game-root", str(GAME), "--output", str(output),
                 "--roster-output", str(roster_output)],
                check=True, capture_output=True, text=True,
            )
            mod = json.loads(output.read_text(encoding="utf-8"))
            heroes = json.loads(roster_output.read_text(encoding="utf-8"))
        self.assertEqual(len(heroes), 24)
        self.assertTrue(all(" " not in h["name"] for h in canonical))
        self.assertEqual({(h["id"], h["name"], h["job"], h["realm"]) for h in heroes},
                         {(h["job_id"], h["name"], h["job"], h["realm"]) for h in canonical})
        labels = [e["NpcData"]["Outfits"][0]["Name"] for e in mod["Entities"][:24]]
        self.assertEqual(set(labels), {f'{h["name"]} ({h["job"]})' for h in canonical})
        jobs_by_id = {job["ID"]: job for job in mod["Jobs"]}
        self.assertEqual({hero["gender_id"] for hero in canonical}, {0, 1})
        for hero, npc in zip(canonical, mod["Entities"][:24]):
            job = jobs_by_id[hero["job_id"]]
            actor_key = "ActorTexturePathF" if hero["gender_id"] == 1 else "ActorTexturePathM"
            self.assertEqual(npc["NpcData"]["Outfits"][0]["TextureKey"], job[actor_key])
        self.assertFalse(any(e["NpcData"]["Key"].startswith("HS_Origin_") for e in mod["Entities"]))
        self.assertEqual(len(mod["Entities"]), 28)
        def recruited_variables(value):
            if isinstance(value, dict):
                if str(value.get("VariableKey", "")).startswith("HS_Recruited_"):
                    yield value
                for child in value.values():
                    yield from recruited_variables(child)
            elif isinstance(value, list):
                for child in value:
                    yield from recruited_variables(child)
        recruitment_references = list(recruited_variables(mod["Entities"][:24]))
        self.assertGreaterEqual(len(recruitment_references), 48)
        self.assertTrue(all(value["Scope"] == 2 for value in recruitment_references))
        self.assertFalse(any("flag test only" in str(e["NpcData"]["Pages"]).lower() for e in mod["Entities"]))
        self.assertEqual({j["ID"] for j in mod["Jobs"]}, {h["job_id"] for h in canonical})
        portals = [e for e in mod["Entities"] if e["NpcData"]["Key"].startswith("HS_EntryPortal")]
        self.assertEqual(len(portals), 0)
        self.assertFalse(any(e["NpcData"]["Key"] == "HS_Exit" for e in mod["Entities"]))
        hero_positions = [(e["Coord"]["X"], e["Coord"]["Z"]) for e in mod["Entities"][:24]]
        self.assertEqual(len(set(hero_positions)), 24)
        self.assertGreaterEqual(len({z for _, z in hero_positions}), 5)
        self.assertFalse(any("testing hall" in str(p["NpcData"]["Pages"]).lower() for p in portals))
        original_system_data = (GAME / "Content/Database/system.dat").read_bytes()
        self.assertEqual(original_system_data[:2], b"\x0b\x00")
        original_system = json.loads(bytes(b ^ 255 for b in original_system_data[2:]))
        for point in original_system["TeleportPoints"]:
            if point is not None:
                point["Name"] = "Hall of Companions"
                point["Coord"] = {"X": 15, "Y": 133, "Z": 21}
        self.assertEqual(mod["System"], original_system)


if __name__ == "__main__":
    unittest.main()
