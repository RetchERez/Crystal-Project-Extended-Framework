"""Placement contracts for native save/home crystals and three chosen bookmarks."""
import copy
from collections import Counter
import importlib.util
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "prototype_v010/tools"))
if importlib.util.find_spec("seamless_checkpoints"):
    import seamless_checkpoints as checkpoints
else:
    checkpoints = None

REALMS = ("Thornwake", "Glasswind", "Astravale", "Bellsunder", "Sunchasm", "Emberfall", "Gloamfen", "Duskwater")


class FlatWorld:
    start = (400, 10, 580)
    anchors = {"Gaia's Spear": {"town": (487, 10, 527)}}
    ramps = set()
    buildings = [{"door": (404, 10, 587)}]

    def __init__(self):
        self.poi = {name: {"town": (100 + i * 90, 10, 80), "dungeon_gate": (100 + i * 90, 10, 220),
                          "inner_gate": (110 + i * 90, 10, 180), "inner_arrival": (124 + i * 90, 10, 180)}
                    for i, name in enumerate(REALMS)}
        self.castle = {"entrance": (527, 10, 415), "gate": (539, 10, 384), "arrival": (551, 10, 384)}
        self.blocked = set()

    def voxel(self, x, y, z):
        return 17 if y == 9 else 9 if (x, y, z) in self.blocked else 0

    def biome_at(self, x, y, z):
        return 1

    def clear_spot(self, point, occupied=(), radius=10):
        if point in occupied or point in self.ramps or any(self.voxel(point[0], point[1] + dy, point[2]) for dy in (0, 1, 2)):
            raise ValueError("Blocked fixture point")
        return point


def mod_fixture():
    return {"Entities": [], "System": {"TeleportPoints": [{"Name": "Lantern Court", "Coord": {"X": 400, "Y": 10, "Z": 581}}]},
            "GameplayFlags": {"InnHomePoint": False, "MultiHomePoint": False}}


class CheckpointPlacementTest(unittest.TestCase):
    def require_module(self):
        self.assertIsNotNone(checkpoints, "Native checkpoint placement module is missing")

    def build(self, mod=None, world=None):
        self.require_module()
        mod = mod if mod is not None else mod_fixture()
        world = world or FlatWorld()
        return mod, world, checkpoints.add_checkpoints(mod, world)

    def test_native_checkpoint_api_exists(self):
        self.require_module()

    def test_gaia_crystal_is_beyond_the_departure_scene(self):
        for door_z in (545, 549, 561):
            with self.subTest(door_z=door_z):
                world = FlatWorld()
                outside = door_z + 3
                world.gaia_design = {'door': (487, 10, door_z), 'quintar_gift': {'exit_bounds': {'ZPos': outside}}}
                _, _, manifest = self.build(world=world)
                crystal = next(m for m in manifest if m['region'] == "Gaia's Spear")
                self.assertGreater(crystal['coord'][2], outside)
                self.assertGreater(crystal['landing'][2], outside)
                self.assertEqual(crystal['coord'][1], 10)

    def test_only_11_native_crystals_cover_town_hubs_and_final_threshold(self):
        mod, world, manifest = self.build()
        self.assertEqual(len(manifest), 11)
        self.assertEqual(Counter(m["kind"] for m in manifest), {"town": 10, "castle_inner": 1})
        self.assertEqual(len({m["name"] for m in manifest}), 11)
        self.assertEqual(len({m["entity_id"] for m in manifest}), 11)
        self.assertEqual([e["ID"] for e in mod["Entities"]], list(range(113000, 113011)))
        for row in mod["Entities"]:
            self.assertEqual(row["EntityType"], 4)
            self.assertEqual(set(row["HomePointData"]), {"Name"})
            self.assertTrue(row["HomePointData"]["Name"])
            for field in ("NpcData", "SignData", "SparkData", "DoorData", "TreasureData", "CrystalData", "MarkerData"):
                self.assertIsNone(row[field])

    def test_native_plus_z_warp_landing_and_headroom_are_reserved(self):
        mod, world, manifest = self.build()
        reserved = set()
        for entry in manifest:
            point, landing = tuple(entry["coord"]), tuple(entry["landing"])
            self.assertEqual(landing, (point[0], point[1], point[2] + 1))
            self.assertNotIn(point, reserved)
            self.assertNotIn(landing, reserved)
            reserved.update((point, landing))
            for x, y, z in (point, landing):
                self.assertTrue(world.voxel(x, y - 1, z))
                self.assertTrue(all(world.voxel(x, y + dy, z) == 0 for dy in (0, 1, 2)))

    def test_existing_actors_and_spark_safety_radius_are_respected(self):
        mod = mod_fixture()
        mod["Entities"] = [{"ID": 1, "Coord": {"X": 404, "Y": 10, "Z": 588}, "SparkData": {}},
                           {"ID": 2, "Coord": {"X": 406, "Y": 10, "Z": 589}, "SparkData": None}]
        _, _, manifest = self.build(mod)
        for entry in manifest:
            for p in (entry["coord"], entry["landing"]):
                self.assertNotIn(tuple(p), {(404, 10, 588), (406, 10, 589)})
                self.assertGreaterEqual(sum((a - b) ** 2 for a, b in zip(p, (404, 10, 588))), 64)

    def test_inner_bookmarks_are_physically_behind_progression_doors(self):
        _, world, manifest = self.build()
        for entry in manifest:
            if entry["kind"] == "inner":
                gate, arrival = world.poi[entry["region"]]["inner_gate"], world.poi[entry["region"]]["inner_arrival"]
            elif entry["kind"] == "castle_inner":
                gate, arrival = world.castle["gate"], world.castle["arrival"]
            else:
                continue
            self.assertTrue(entry["gate_flag"])
            direction = 1 if arrival[0] > gate[0] else -1
            self.assertGreaterEqual((entry["coord"][0] - gate[0]) * direction, 2)
            self.assertGreaterEqual((entry["landing"][0] - gate[0]) * direction, 2)

    def test_solid_crystals_leave_a_level_bypass_and_reserve_spawn_doors_gates(self):
        _, world, manifest = self.build()
        reserved = {tuple(world.start), *(tuple(b["door"]) for b in world.buildings), tuple(world.castle["gate"]), tuple(world.castle["entrance"])}
        reserved.update(tuple(p) for sites in world.poi.values() for key, p in sites.items() if key.endswith("gate"))
        for entry in manifest:
            self.assertTrue(entry["blocks_player"])
            self.assertEqual(entry["level_bypass_ring"], 3)
            self.assertNotIn(tuple(entry["coord"]), reserved)
            self.assertNotIn(tuple(entry["landing"]), reserved)
            x, y, z = entry["coord"]
            for dx in (-1, 0, 1):
                for dz in (-1, 0, 1):
                    self.assertTrue(world.voxel(x + dx, y - 1, z + dz))
                    self.assertTrue(all(world.voxel(x + dx, y + dy, z + dz) == 0 for dy in (0, 1, 2)))

    def test_title_teleports_and_optional_healing_flags_are_unchanged(self):
        mod = mod_fixture()
        mod["System"]["TeleportPoints"].extend([None, None])  # Native enum gaps are null records.
        before = copy.deepcopy((mod["System"], mod["GameplayFlags"]))
        self.build(mod)
        self.assertEqual((mod["System"], mod["GameplayFlags"]), before)
        self.assertTrue(all(row["NpcData"] is None for row in mod["Entities"]))

    def test_duplicate_application_rejects_before_mutation(self):
        mod, world, _ = self.build()
        before = copy.deepcopy(mod)
        with self.assertRaises(ValueError):
            checkpoints.add_checkpoints(mod, world)
        self.assertEqual(mod, before)

    def test_failed_placement_does_not_partially_add_crystals(self):
        self.require_module()
        world = FlatWorld()
        world.clear_spot = lambda *a, **k: (_ for _ in ()).throw(ValueError("No fixture space"))
        mod = mod_fixture()
        before = copy.deepcopy(mod)
        with self.assertRaises(ValueError):
            checkpoints.add_checkpoints(mod, world)
        self.assertEqual(mod, before)


if __name__ == "__main__":
    unittest.main()
