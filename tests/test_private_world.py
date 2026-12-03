import json
import pathlib
import subprocess
import struct
import sys
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "prototype_v010/tools"))
from voxel_world import WorldVoxelData
from world_hall_patch import AIR_WORD, STONE_WORD, make_world

GAME_WORLD = pathlib.Path(r"C:\Program Files (x86)\Steam\steamapps\common\Crystal Project\Content\Worlds\field.dat")


def voxel(world, x, y, z):
    values = world.slice_values(x // 16, z // 16, y // 16)[1]
    return values[((x % 16) * 16 + y % 16) * 16 + z % 16]


class PrivateWorldTest(unittest.TestCase):
    def test_dedicated_hall_has_safe_floor_and_no_vanilla_world(self):
        with tempfile.TemporaryDirectory() as folder:
            output = pathlib.Path(folder) / "field.dat"
            result = make_world(GAME_WORLD, output)
            second = pathlib.Path(folder) / "second" / "field.dat"
            make_world(GAME_WORLD, second)
            self.assertEqual(output.read_bytes(), second.read_bytes())
            world = WorldVoxelData(output)
            self.assertEqual(world.zip.infolist()[0].date_time, (2026, 11, 12, 0, 0, 0))
            with world.chunk_zip(0, 0) as chunk:
                self.assertTrue(all(entry.date_time == (2026, 11, 12, 0, 0, 0) for entry in chunk.infolist()))
            self.assertEqual(set(world.zip.namelist()), {
                "field.dat", "map/map_world/meta.dat",
                *(f"map/map_world/region_{x}_{z}.dat" for x in range(3) for z in range(3)),
            })
            meta = world.zip.read("map/map_world/meta.dat")
            self.assertEqual(struct.unpack("<B9i", meta), (2, -1, 0, 0, 96, 96, 32, 32, 3, 3))
            region = world.zip.read("map/map_world/region_0_0.dat")
            self.assertEqual(len(region), 1 + 32 * 32 * 3)
            self.assertEqual(region[0], 2)
            self.assertIn(bytes((9, 133, 0)), region)
            self.assertEqual(set(world.index), {(x, z) for x in range(6) for z in range(6)})
            self.assertEqual(world.index_text, b"")
            self.assertIn("DatGenID=Empty", world.config)
            self.assertIn("Wrap=True", world.config)
            self.assertIn("Bounds.Left=0", world.config)
            self.assertIn("Bounds.Right=5", world.config)
            self.assertEqual(voxel(world, 15, 132, 20), STONE_WORD)
            self.assertEqual(voxel(world, 15, 133, 20), AIR_WORD)
            self.assertEqual(voxel(world, 15, 134, 20), AIR_WORD)
            self.assertEqual(voxel(world, 0, 133, 20), STONE_WORD)
            self.assertEqual(voxel(world, 31, 133, 20), STONE_WORD)
            for x, z in ((15, 50), (12, 44), (18, 44), (15, 55)):
                self.assertNotEqual(voxel(world, x, 132, z), AIR_WORD)
                self.assertEqual(voxel(world, x, 133, z), AIR_WORD)
            for x, z in ((3, 45), (28, 45), (15, 36), (15, 60)):
                self.assertEqual(voxel(world, x, 133, z), STONE_WORD)
            for x, z in ((15, 46), (15, 48), (15, 52)):
                self.assertEqual(voxel(world, x, 133, z), AIR_WORD)
            mod_path = pathlib.Path(folder) / "hall.json"
            subprocess.run(
                [sys.executable, str(ROOT / "prototype_v010/tools/build_v010.py"),
                 "--game-root", str(GAME_WORLD.parents[2]), "--output", str(mod_path),
                 "--roster-output", str(pathlib.Path(folder) / "roster.json")],
                check=True, capture_output=True, text=True,
            )
            mod = json.loads(mod_path.read_text(encoding="utf-8"))
            for entity in mod["Entities"]:
                coord = entity["Coord"]
                if coord["Y"] != 133:
                    continue
                x, z = coord["X"], coord["Z"]
                self.assertNotEqual(voxel(world, x, 132, z), AIR_WORD, entity["NpcData"]["Key"])
                self.assertEqual(voxel(world, x, 133, z), AIR_WORD, entity["NpcData"]["Key"])
            self.assertEqual(result["changed_voxel_count"], 0)  # new world, no inherited voxel edits
            alternate = pathlib.Path(folder) / "hollowstar.dat"
            make_world(GAME_WORLD, alternate)
            self.assertIn("hollowstar.dat", WorldVoxelData(alternate).zip.namelist())


if __name__ == "__main__":
    unittest.main()
