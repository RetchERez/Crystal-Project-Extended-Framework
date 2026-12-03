"""Geometry contract for the eight bounded architecture grammars.

The frozen native-world model keeps this focused suite below a fresh terrain build.
Run with HOLLOW_STAR_ARCHITECTURE_FIXTURE for an alternate pre-architecture pickle.
"""
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import pickle
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "prototype_v010/tools"))


def geometry_digest(world, points):
    digest = hashlib.sha256()
    for x, y, z in sorted(points):
        for dy in (-1, 0, 1, 2, 3, 4, 5):
            digest.update(int(world.voxel(x, y + dy, z)).to_bytes(4, "little"))
    return digest.hexdigest()


class DungeonArchitectureTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.available = importlib.util.find_spec("dungeon_architecture") is not None
        if not cls.available:
            return
        fixture = Path(os.environ.get("HOLLOW_STAR_ARCHITECTURE_FIXTURE",
            str(ROOT / "work/zoned_world_20261119/fresh_world.pkl")))
        if not fixture.exists():
            raise unittest.SkipTest("Frozen world fixture unavailable: " + str(fixture))
        cls.world = pickle.loads(fixture.read_bytes())
        cls.expeditions = cls.world.dungeon_expeditions["expeditions"]
        cls.old_walk = set(cls.world.underground_walk)
        cls.content = json.dumps([
            {key: e[key] for key in ("region", "paths", "edges", "main_room_indices",
              "encounters", "cache_targets", "entry_point", "boss_point")}
            for e in cls.expeditions], sort_keys=True)
        cls.poi = pickle.dumps(cls.world.poi)
        cls.lights = json.dumps([
            [r["native_lights"] for r in e["rooms"]]
            for e in cls.expeditions], sort_keys=True)
        cls.before = geometry_digest(cls.world, cls.old_walk)
        cls.surfaces = hashlib.sha256(pickle.dumps(cls.world.surface)).hexdigest()
        cls.original_blocks_count = len(cls.world.blocks)
        from dungeon_architecture import add_dungeon_architecture
        cls.report = add_dungeon_architecture(cls.world)

    def require(self):
        self.assertTrue(self.available,
            "Missing bounded architectural geometry pass for all eight dungeons")
        return self.report

    def test_eight_real_silhouettes_and_role_fixtures(self):
        report = self.require()
        self.assertEqual(len(report["regions"]), 8)
        signatures = set()
        for region in report["regions"]:
            self.assertEqual(len(region["rooms"]), 12)
            self.assertGreaterEqual(sum(bool(r["added_floor"]) for r in region["rooms"]), 8)
            self.assertGreater(region["added_floor_cells"], 50)
            self.assertGreater(region["fixture_cells"], 0)
            self.assertTrue(region["rooms"][11]["landmark"])
            signatures.add(region["silhouette_signature"])
            self.assertEqual(len({r["role"] for r in region["rooms"]}), 12)
        self.assertEqual(len(signatures), 8)

    def test_original_floor_routes_content_and_lights_are_preserved(self):
        self.require()
        self.assertEqual(geometry_digest(self.world, self.old_walk), self.before)
        self.assertEqual(pickle.dumps(self.world.poi), self.poi)
        self.assertEqual(json.dumps([
            {key: e[key] for key in ("region", "paths", "edges", "main_room_indices",
              "encounters", "cache_targets", "entry_point", "boss_point")}
            for e in self.expeditions], sort_keys=True), self.content)
        self.assertEqual(json.dumps([
            [r["native_lights"] for r in e["rooms"]]
            for e in self.expeditions], sort_keys=True), self.lights)
        self.assertEqual(self.world.dungeon_expeditions["native_light_fixtures"], 192)
        self.assertEqual(hashlib.sha256(pickle.dumps(self.world.surface)).hexdigest(), self.surfaces)

    def test_new_floor_reaches_entry_and_retains_real_ceiling(self):
        from dungeon_expeditions import connected_floor
        self.require()
        for e, region in zip(self.expeditions, self.report["regions"]):
            seen = connected_floor(self.world, e["entry_point"], e["walkable_floor"])
            self.assertEqual(len(seen), len(e["walkable_floor"]), e["region"])
            spans = {tuple(p) for p in e["carve_column_spans"]}
            for room in region["rooms"]:
                for p in room["added_floor"]:
                    p = tuple(p)
                    self.assertIn(p, seen)
                    self.assertIn(p, self.world.underground_walk)
                    self.assertTrue(self.world.is_walkable(p))
                    self.assertEqual(self.world.voxel(p[0], 110, p[2]) & 0x300, 0x300)
                    self.assertNotEqual(self.world.voxel(p[0], 110, p[2]) & 255, 0)
                    self.assertIn((p[0], p[2], 104, 110), spans)
                    x0, z0, x1, z1 = e["bounds_xz"]
                    self.assertTrue(x0 <= p[0] <= x1 and z0 <= p[2] <= z1)
            self.assertEqual(e["height_override"]["bounds_xz"], e["bounds_xz"])

    def test_core_and_all_five_wide_paths_remain_walkable(self):
        from outdoor_exploration import outdoor_step_allowed
        self.require()
        for e in self.expeditions:
            for r in e["rooms"]:
                x0, z0, x1, z1 = r["clear_bounds_xz"]
                for x in range(x0, x1 + 1):
                    for z in range(z0, z1 + 1):
                        self.assertTrue(self.world.is_walkable((x, 105, z)))
            for route in e["paths"].values():
                for a, b in zip(route, route[1:]):
                    dx, dz = b[0] - a[0], b[2] - a[2]
                    for side in range(-2, 3):
                        aa = a[0] - dz * side, a[1], a[2] + dx * side
                        bb = b[0] - dz * side, b[1], b[2] + dx * side
                        self.assertTrue(outdoor_step_allowed(self.world, aa, bb))
                        self.assertTrue(outdoor_step_allowed(self.world, bb, aa))

    def test_astravale_new_pocket_does_not_make_one_tile_main_shortcut(self):
        self.require()
        from passage_width_audit import cross_section_width
        self.assertGreaterEqual(cross_section_width(self.world, (812, 105, 193), (-1, 0)), 3)

    def test_legal_supported_fixtures_and_default_view(self):
        from world_secrets import source_view_clear
        self.require()
        materials = json.loads((ROOT /
            "work/world_rebuild_20261118/research-assets/stock-materials.json").read_text())
        for region in self.report["regions"]:
            for room in region["rooms"]:
                for fixture in room["fixtures"]:
                    x, y, z = fixture["point"]
                    value = self.world.voxel(x, y, z)
                    m = materials[str(value & 255)]
                    self.assertLessEqual((value >> 14) & 3, m["MaxVariant"])
                    self.assertFalse(m["IsBurning"] or m["IsSpikes"] or m["IsBouncy"])
                    self.assertEqual(value & 0x300, 0x300)
                    self.assertNotEqual(self.world.voxel(x, y - 1, z) & 255, 0)
                    if z > room["center"][2]:
                        self.assertLessEqual(y, 105, "Foreground fixture exceeds one block")
                for p in room["added_floor"]:
                    self.assertTrue(source_view_clear(self.world, tuple(p)), p)
        for e in self.expeditions:
            for p in e["visibility_probes"]:
                self.assertTrue(source_view_clear(self.world, tuple(p)))

    def test_repeat_is_noop_and_version_is_explicit(self):
        self.require()
        from dungeon_architecture import add_dungeon_architecture
        before = len(self.world.blocks)
        digest = hashlib.sha256(json.dumps(self.report, sort_keys=True).encode()).hexdigest()
        self.assertIs(add_dungeon_architecture(self.world), self.report)
        self.assertEqual(len(self.world.blocks), before)
        self.assertEqual(hashlib.sha256(json.dumps(self.report, sort_keys=True).encode()).hexdigest(), digest)
        self.assertEqual(self.report["version"], 3)
        self.assertEqual(self.report["new_bosses"], 0)
        self.assertEqual(self.report["new_rewards"], 0)
        self.assertEqual(self.report["new_main_jumps"], 0)




class ExplicitLayoutWidthMigrationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        fixture=ROOT/'work/dungeon_architecture_20261119/explicit_layout_world.pkl'
        if not fixture.exists():raise unittest.SkipTest('Explicit layout fixture unavailable')
        cls.world=pickle.loads(fixture.read_bytes())
        cls.lamp_before=[cls.world.voxel(82,y,929) for y in range(104,111)]
        from dungeon_architecture import add_dungeon_architecture
        cls.report=add_dungeon_architecture(cls.world)

    def test_gloamfen_outer_lamp_apron_is_three_wide(self):
        from passage_width_audit import cross_section_width
        self.assertGreaterEqual(cross_section_width(self.world,(83,105,929),(0,1)),3)
        self.assertEqual([self.world.voxel(82,y,929) for y in range(104,111)],self.lamp_before)

    def test_migration_removes_all_one_tile_required_route_witnesses(self):
        from passage_width_audit import audit_passage_widths
        from dungeon_architecture import add_dungeon_architecture
        audit=audit_passage_widths(self.world)
        self.assertFalse([p for e in audit['errors'] for p in e.get('pinches',[]) if p['width']<2])
        self.assertIs(add_dungeon_architecture(self.world),self.report)
        self.assertEqual(self.report['version'],3)

if __name__ == "__main__":
    unittest.main()
