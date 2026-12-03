"""Regression checks for map art, route clearance and actual floor collision."""
import collections
import pathlib
import sys
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "prototype_v010/tools"))
from campaign_data import read_database
from terrain_art import catalog, decode_rgba, make_atlas, read_pack
from world_preview import FLOOR, REALMS, Overworld

GAME = pathlib.Path("C:/Program Files (x86)/Steam/steamapps/common/Crystal Project")


class MapPolishTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world = Overworld()
        cls.voxels = read_database(GAME, "voxel")

    def test_all_explorable_floors_have_full_native_collision(self):
        types = self.voxels.copy()
        for recipe in catalog():
            types[recipe["id"]] = types[recipe["base"]]
        types[218] = types[17]
        bad = collections.Counter(tile for point, (_, tile) in self.world.surface.items()
                                  if point not in self.world.props and tile != 246
                                  and (not types[tile]["Collides"] or types[tile]["PrimitiveBuilder"] != 1))
        self.assertFalse(bad, f"Partial or noncolliding walkable floors: {bad}")

    def test_each_dungeon_and_sanctum_has_native_light_fixtures(self):
        self.assertEqual(set(self.world.dungeon_lights), {realm["name"] for realm in REALMS})
        for realm, fixtures in self.world.dungeon_lights.items():
            self.assertGreaterEqual(len(fixtures), 8, realm)
            for x, y, z, material in fixtures:
                self.assertTrue(self.voxels[material]["LightSource"], (realm, material))
                self.assertEqual(self.world.voxel(x, y, z) & 255, material)
                self.assertGreater(y, FLOOR + 1)

    def test_regional_edges_and_natural_bank_materials(self):
        from map_polish import NATURAL_MATERIALS, TRANSITION_FAMILIES
        recipes = catalog()
        self.assertEqual({row["family"] for row in recipes} & set(TRANSITION_FAMILIES), set(TRANSITION_FAMILIES))
        for point in self.world.relief:
            material, _ = self.world.props[point]
            self.assertIn(material, NATURAL_MATERIALS)
        self.assertGreater(sum(tile >= 219 for _, tile in self.world.surface.values()), 100)

    def test_settlement_thresholds_and_opening_court_stay_at_ground_level(self):
        self.assertGreater(len(self.world.porches), 40)
        for point in self.world.porches:
            self.assertEqual(self.world.voxel(point[0], FLOOR + 1, point[1]) & 255, 0)
        self.assertEqual(self.world.surface[5, 10][1], 1)
        self.assertEqual(self.world.surface[128, 86][1], 134)

    def test_art_preserves_every_occupied_native_atlas_cell(self):
        _, images = read_pack(GAME / "Content/Textures/Voxel.dat")
        width, height, original = decode_rgba(images["VoxelAtlas"])
        _, _, modified = decode_rgba(make_atlas(images["VoxelAtlas"]))
        authored = {(row["u"], row["v"]) for row in catalog()}
        self.assertEqual(len(authored), len(catalog()))
        self.assertEqual(len({row["id"] for row in catalog()}), len(catalog()))
        for y in range(height):
            for x in range(width):
                if (x // 18, y // 18) not in authored:
                    offset = 4 * (y * width + x)
                    self.assertEqual(original[offset:offset + 4], modified[offset:offset + 4])


if __name__ == "__main__":
    unittest.main()
