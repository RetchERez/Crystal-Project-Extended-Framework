import sys
import unittest
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "prototype_v010/tools"))

from terrain_art import SEA, decode_rgba, encode_rgba
from travel_encounters import encounter_grid, field_sprite
from world_preview import Overworld


class TravelEncounterTests(unittest.TestCase):
    def test_travel_grid_covers_all_realms_and_open_sea_with_safe_approaches(self):
        travel = Overworld().travel
        grid = encounter_grid(travel)

        def zone(point):
            return grid[point[1] * travel.size + point[0]] - ord("a")

        self.assertEqual(len(grid), 256 * 256)
        self.assertEqual(set(Counter(grid)), set(range(ord("a"), ord("j") + 1)))
        for entry in travel.entries:
            self.assertEqual(zone(entry.pin), 0)
            self.assertEqual(zone(travel.landing(entry.pin)), 0)
        for name, (pier, launch, _) in travel.docks.items():
            self.assertEqual(zone(pier), 0)
            self.assertEqual(zone(launch), 0)
            self.assertEqual(zone(travel.dock_landing(name)), 0)
        for position in travel.roosts:
            self.assertEqual(zone(position), 0)
        for point in travel.bridges | travel.props.keys():
            self.assertEqual(zone(point), 0)
        for point, tile in travel.surface.items():
            if tile == SEA:
                self.assertIn(zone(point), (0, 9))
            else:
                self.assertLess(zone(point), 9)
        self.assertEqual(zone((0, 0)), 9)

    def test_boss_sprite_has_a_halo_around_the_monster(self):
        source = encode_rgba(1, 1, bytes((170, 91, 37, 255)))
        _, _, patrol = decode_rgba(field_sprite(source))
        _, _, boss = decode_rgba(field_sprite(source, halo=(164, 100, 226)))
        self.assertNotEqual(patrol, boss)
        self.assertIn(bytes((164, 100, 226)), boss)

    def test_sprite_uses_all_twelve_actor_cells_and_keeps_transparency(self):
        source = encode_rgba(4, 4, bytes([0, 0, 0, 0] * 4 + [142, 77, 34, 255] * 8 + [0, 0, 0, 0] * 4))
        width, height, rgba = decode_rgba(field_sprite(source))
        self.assertEqual((width, height), (96, 128))
        for row in range(4):
            for column in range(3):
                alpha = [rgba[((row * 32 + y) * width + column * 32 + x) * 4 + 3]
                         for y in range(32) for x in range(32)]
                self.assertIn(255, alpha)
                self.assertIn(0, alpha)


if __name__ == "__main__":
    unittest.main()
