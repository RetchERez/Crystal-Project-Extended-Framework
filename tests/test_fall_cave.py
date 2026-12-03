"""Opening cave geometry contracts, independent of native event authoring."""
import json
from collections import deque
from pathlib import Path
import sys
import tempfile
import struct
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010' / 'tools'))
from seamless_world import FLOOR, LANTERN, SeamlessWorld


class FallCaveTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world = SeamlessWorld()

    def cave(self):
        self.assertTrue(hasattr(self.world, 'fall_cave'),
                        'The opening needs a physical tutorial cave and its authored anchors')
        return self.world.fall_cave

    def test_opening_spawn_preserves_safe_town_anchor(self):
        cave = self.cave()
        self.assertEqual(self.world.start, (LANTERN[0], FLOOR + 1, LANTERN[1]))
        self.assertEqual(self.world.anchors['Lantern Court']['town'], self.world.start)
        self.assertEqual(self.world.opening_spawn, cave['spawn'])
        self.assertLess(cave['spawn'][1], FLOOR - 8)
        for key in ('spawn', 'supply_chest', 'encounter1', 'recovery', 'encounter2', 'exit_gate', 'exit', 'greeting'):
            self.assertTrue(self.world.is_walkable(cave[key]), (key, cave[key]))
        self.assertNotEqual(cave['spawn'], cave['supply_chest'])

    def test_cave_walks_to_town_on_native_stairs(self):
        cave = self.cave()
        seen = self.world.reachable(cave['spawn'])
        for p in (*cave['waypoints'], self.world.start):
            self.assertIn(p, seen)
        self.assertEqual(len(cave['encounters']), 2)
        for x, y, z in cave['stairs']:
            self.assertIn((x, y, z), self.world.ramps)
            self.assertEqual(self.world.voxel(x, y, z) & 255, 112)
            self.assertEqual((self.world.voxel(x, y, z) >> 12) & 3, 1)

    def test_recovery_has_a_generous_supported_rest_alcove(self):
        self.assertEqual(self.cave()['recovery'], (324, 117, 575))
        # A full nine-by-seven bay beside the passage, rather than a tiny
        # oval containing barely enough space for the recovery actor.
        for x in range(323, 332):
            for z in range(572, 579):
                self.assertTrue(self.world.is_walkable((x, 117, z)), (x, z))
                self.assertEqual(self.world.voxel(x, 116, z) & 255, 29)

    def test_recovery_south_face_has_no_camera_side_walls(self):
        # South is increasing Z. Keep the spring's whole foreground open
        # through the far edge of the second room, not just its doorway.
        for x in range(323, 332):
            for z in range(576, 594):
                for y in range(117, 122):
                    self.assertEqual(self.world.voxel(x, y, z) & 255, 0,
                                     ('Wall south of healing spring', x, y, z))

    def test_recovery_cutaway_preserves_the_ground_above(self):
        # This is an interior cutaway below the town, not a daylight shaft.
        for x in range(323, 332):
            for z in range(572, 594):
                roof = self.world.voxel(x, 122, z)
                self.assertEqual(roof & 255, 9)
                self.assertEqual(roof & 0x300, 0x300)
                self.assertTrue(all(self.world.voxel(x, y, z) & 255
                                    for y in range(123, FLOOR + 1)))

    def test_wider_recovery_cannot_bypass_the_final_threshold(self):
        cave = self.cave()
        gate = cave['exit_gate']
        blocked=set(map(tuple,cave['exit_gate_cells']))
        start = cave['recovery']
        queue, seen = deque([start]), {start}
        # At cave-floor height there must be no side route around the gate
        # onto the first native stair, even through the widened foreground.
        while queue:
            x, y, z = queue.popleft()
            for dx, dz in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                p = (x + dx, y, z + dz)
                if p not in blocked and p not in seen and self.world.is_walkable(p):
                    seen.add(p)
                    queue.append(p)
        self.assertIn(cave['encounter2'], seen)
        self.assertNotIn((334, 117, 586), seen)

    def test_tutorial_is_covered_and_separate_from_existing_sites(self):
        cave = self.cave()
        for p in (cave['spawn'], *cave['encounters'], cave['recovery']):
            x, y, z = p
            self.assertEqual(self.world.voxel(x, y - 1, z) & 255, cave['floor_tile'])
            roof = self.world.voxel(x, cave['ceiling_y'], z)
            self.assertNotEqual(roof & 255, 0)
            self.assertEqual(roof & 0x300, 0x300)
            self.assertEqual(self.world.biome_at(*p), cave['biome'])
        self.assertEqual(cave['biome'], 186)
        self.assertEqual(self.world.local_map_ids['opening_cave'], 186)
        self.assertEqual(self.world.biome_at(*cave['greeting']), 183)
        for x, z in cave['footprint']:
            self.assertNotIn((x, z), self.world.building_footprint)
        for points in self.world.poi.values():
            for p in (points['inner_boss'], points['outer_boss']):
                self.assertNotIn((p[0], p[2]), cave['footprint'])
        x, y, z = cave['exit_gate']
        self.assertEqual(self.world.voxel(x, y, z) & 255, 0)
        self.assertEqual(self.world.voxel(x, y + 1, z) & 255, 0)
        self.assertNotEqual(self.world.voxel(x, y + 2, z) & 255, 0)
        self.assertEqual(cave['exit_gate_cells'],[(x,y,z-1),(x,y,z),(x,y,z+1)])
        for dz in (-2, 2):
            self.assertNotEqual(self.world.voxel(x, y, z + dz) & 255, 0)

    def test_metadata_exports_separately(self):
        cave = self.cave()
        with tempfile.TemporaryDirectory() as directory:
            self.world.export(directory)
            data = json.loads((Path(directory) / 'fall_cave_geometry.json').read_text(encoding='utf-8'))
        self.assertEqual(data['spawn'], list(cave['spawn']))
        self.assertEqual(data['encounter_policy'], 'scripted_only')
        self.assertEqual(data['connection'], 'continuous_native_stairs')

    def test_native_cave_chart_displays_opening_floor_and_exit(self):
        cave = self.cave()
        charts = self.world.atlas()
        prefix = f"map/map_biome{cave['biome']}"
        _, _, x0, z0, width, depth, _, _, _, _ = struct.unpack(
            '<B9i', charts[prefix + '/meta.dat'])
        for p in (cave['spawn'], *cave['encounters'], cave['exit']):
            x, y, z = p
            self.assertTrue(x0 <= x < x0 + width and z0 <= z < z0 + depth,
                            ('Opening cave is absent from native cave chart', p))
            rx, rz = (x - x0) // 32, (z - z0) // 32
            local_depth = min(32, depth - rz * 32)
            index = 1 + 3 * (((x - x0) % 32) * local_depth + (z - z0) % 32)
            data = charts[f'{prefix}/region_{rx}_{rz}.dat']
            self.assertEqual(tuple(data[index:index + 2]),
                             (self.world.voxel(x, y - 1, z) & 255, y))


if __name__ == '__main__':
    unittest.main()
