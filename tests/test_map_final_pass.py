"""Facade access regressions that room-center connectivity alone misses."""
import pathlib
import sys
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "prototype_v010/tools"))
from world_preview import FLOOR, Overworld, reachable


class FinalMapFacadeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world = Overworld()

    def assert_level_clear(self, point):
        x, z = point
        self.assertEqual(self.world.surface[point][0], FLOOR, point)
        self.assertNotIn(self.world.surface[point][1], (0, 246), point)
        for y in range(FLOOR + 1, FLOOR + 4):
            self.assertEqual(self.world.voxel(x, y, z) & 255, 0, (point, y))

    def test_every_authored_house_threshold_is_physically_open(self):
        for point, _, _ in self.world.house_fronts:
            with self.subTest(threshold=point):
                self.assert_level_clear(point)

    def test_corrected_facades_open_from_interiors_to_public_exterior(self):
        # Hand-checked lanes through the double doors, interior to exterior.
        lanes = (
            ((187, 54), (187, 55), (187, 56)),
            ((188, 54), (188, 55), (188, 56)),
            ((28, 141), (27, 141), (26, 141)),
            ((28, 142), (27, 142), (26, 142)),
        )
        walkable = {
            point for point, (_, tile) in self.world.surface.items()
            if tile != 246 and point not in self.world.props
            and all(self.world.voxel(point[0], y, point[1]) & 255 == 0
                    for y in range(FLOOR + 1, FLOOR + 4))
        }
        public = reachable((193, 62), walkable)
        for lane in lanes:
            with self.subTest(lane=lane):
                for point in lane:
                    self.assert_level_clear(point)
                    self.assertIn(point, public)
                self.assertIn(lane[1], {point for point, _, _ in self.world.house_fronts})

    def test_all_required_road_cells_stay_level_and_clear(self):
        for point in self.world.routes:
            self.assert_level_clear(point)


if __name__ == "__main__":
    unittest.main()
