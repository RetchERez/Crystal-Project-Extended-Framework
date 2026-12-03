"""Actual inhabited-tree geometry and no-jump navigation contracts."""
import json
from pathlib import Path
import sys
import unittest

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from seamless_world import SeamlessWorld
from architecture_audit import audit_gaia_tree


class GaiaTreeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world=SeamlessWorld();cls.design=cls.world.gaia_design

    def test_basement_and_five_open_circular_floors_are_connected(self):
        report=audit_gaia_tree(self.world)
        self.assertTrue(report['passed'],report['errors'][:5])
        self.assertEqual(report['floors'],6)
        self.assertGreater(report['native_height_transitions'],500)
        self.assertEqual(report['witnesses'],69)

    def test_companion_placements_use_fixed_canonical_job_ids(self):
        heroes=json.loads((ROOT/'canon/HERO_ROSTER_CANONICAL.json').read_text())
        rooms=self.design['companion_rooms']
        self.assertEqual({r['job_id'] for r in rooms},{h['job_id'] for h in heroes})
        self.assertEqual(len({tuple(r['actor']) for r in rooms}),24)
        self.assertEqual([sum(r['floor_y']==floor for r in rooms) for floor in (148,156,164)],[8,8,8])
        self.assertTrue(all(r['open_alcove'] for r in rooms))

    def test_three_wide_mounted_door_and_full_landing_have_headroom(self):
        for x in range(486,489):
            for z in (544,545):
                for y in range(133,136):self.assertEqual(self.world.voxel(x,y,z)&255,0)
                self.assertEqual(self.world.voxel(x,136,z)&255,49)
        for x in range(484,491):
            for z in range(546,552):
                self.assertTrue(self.world.is_walkable((x,133,z)))
                self.assertEqual(self.world.voxel(x,135,z)&255,0)

    def test_actor_and_exit_trigger_contract_has_distinct_supported_sites(self):
        sites=self.design['actor_sites'];gift=self.design['quintar_gift']
        self.assertEqual(sites['HS_HeadquartersSteward'],(487,133,529))
        self.assertNotIn(self.design['arrival'],sites.values())
        self.assertEqual(gift['keeper'],(491,133,549))
        self.assertLess(gift['inside_bounds']['ZPos'],gift['exit_bounds']['ZNeg'])
        self.assertEqual(gift['biome'],158)
        self.assertTrue(all(self.world.is_walkable(p) and self.world.biome_at(*p)==158 for p in sites.values()))

    def test_four_former_houses_are_interior_service_alcoves(self):
        houses=[h for h in self.world.buildings if h['region']=="Gaia's Spear"]
        self.assertEqual(len(houses),4)
        self.assertTrue(all(h['embedded_tree'] and h['open_alcove'] and h['floor_y']==140 for h in houses))
        self.assertEqual(houses[3]['function'],'inn')
        self.assertEqual(sum(self.world.voxel(*p)&255==152 for p in houses[3]['furniture']),3)
        self.assertTrue(all(p[1]==148 for h in houses for p in h['roof']))

    def test_ground_floor_remains_a_broad_open_great_room(self):
        clear=sum(self.world.is_walkable((x,133,z)) for x in range(480,495) for z in range(519,536))
        self.assertGreater(clear,235)
        for floor in (124,132,140,148,156,164):
            ceiling=self.world.voxel(487,floor+8,527)
            self.assertIn(ceiling&255,(119,143))
            self.assertEqual(ceiling&0x300,0x300)


    def test_rounded_crown_without_foreground_slice(self):
        from gaia_tree import crown_contains
        self.assertTrue(crown_contains(487,190,550))
        self.assertTrue(crown_contains(487,210,542))

    def test_twenty_percent_contour_reduction_and_open_balcony(self):
        slim=self.design['slimming']
        self.assertEqual((slim['old_contour_edges'],slim['new_contour_edges']),(180,144))
        self.assertEqual(slim['circumference_ratio'],.8)
        balcony=self.design['balcony']
        self.assertEqual(balcony['gate'],(487,197,529))
        self.assertEqual(balcony['floor_y'],196)
        self.assertEqual(balcony['dimensions'],(30,12))
        self.assertEqual(balcony['shape'],'rectangle')
        self.assertEqual(len(self.design['balcony_ascent']['stairs']),4)
        self.assertEqual(self.world.voxel(487,165,545)&255,49)
        self.assertTrue(balcony['always_open'])
        self.assertNotIn('required_flag',balcony)
        self.assertEqual(self.design['first_arrival_walk']['outside_end'],(487,133,547))
        for x in range(474,502):
            for z in range(567,577):
                self.assertTrue(all(self.world.voxel(x,y,z)&255==0 for y in range(199,256)))


if __name__=='__main__':unittest.main()
