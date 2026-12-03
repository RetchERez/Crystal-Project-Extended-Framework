import importlib.util
import math
import pathlib
import sys
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010' / 'tools'))

class OutdoorLaneHeightTests(unittest.TestCase):
    def test_parallel_lane_cannot_hide_a_two_tile_cross_slope(self):
        from outdoor_exploration import _OutdoorBuilder
        from types import SimpleNamespace
        builder=object.__new__(_OutdoorBuilder)
        builder.w=SimpleNamespace(is_walkable=lambda point:True,ramps=set())
        a,b=(859,133,540),(858,133,540)
        for height in (131,135):
            builder.ground={(x,z):(x,133,z) for x in (858,859) for z in (539,540,541)}
            for x in (858,859):builder.ground[x,539]=(x,height,539)
            self.assertFalse(builder.wide_step(a,b),(a,b,height))
        # A one-tile lateral grade remains a valid broad trail.
        for x in (858,859):builder.ground[x,539]=(x,134,539)
        self.assertTrue(builder.wide_step(a,b))

    def test_cross_slope_budget_checks_both_ends_even_with_a_valid_ramp(self):
        from outdoor_exploration import _OutdoorBuilder,outdoor_step_allowed
        from types import SimpleNamespace
        builder=object.__new__(_OutdoorBuilder)
        a,b=(859,133,540),(858,133,540)
        for start_y,end_y,facing in ((134,135,3),(135,134,1)):
            builder.ground={(x,z):(x,133,z) for x in (858,859) for z in (539,540,541)}
            aa,bb=(859,start_y,539),(858,end_y,539)
            builder.ground[859,539]=aa;builder.ground[858,539]=bb
            builder.w=SimpleNamespace(is_walkable=lambda point:True,ramps={aa if start_y<end_y else bb},
                                      voxel=lambda *point:217|(facing<<12))
            self.assertTrue(outdoor_step_allowed(builder.w,aa,bb))
            self.assertFalse(builder.wide_step(a,b),(aa,bb))

class OutdoorExplorationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.available = importlib.util.find_spec('outdoor_exploration') is not None
        if not cls.available:
            return
        from seamless_world import SeamlessWorld
        from outdoor_exploration import build_outdoor_exploration
        cls.world = SeamlessWorld()
        # Integration may already invoke the stage; isolated builder remains supported.
        cls.design = getattr(cls.world, 'outdoor_exploration', None)
        if cls.design is None:
            cls.design = build_outdoor_exploration(cls.world)

    def require_design(self):
        self.assertTrue(self.available, 'Outdoor landscape builder is missing')
        return self.design

    def test_twentyfour_distinct_readable_discoveries(self):
        design = self.require_design()
        self.assertEqual(len(design['discoveries']), 24)
        self.assertEqual(len({d['name'] for d in design['discoveries']}), 24)
        self.assertEqual(len({d['motif'] for d in design['discoveries']}), 24)
        self.assertEqual(set(design['regions']), {'Thornwake','Glasswind','Astravale','Bellsunder',
                                                 'Sunchasm','Emberfall','Gloamfen','Duskwater'})
        for region in design['regions']:
            self.assertEqual(sum(d['region']==region for d in design['discoveries']), 3)
        for discovery in design['discoveries']:
            for key in ('point','reward_point'):
                self.assertTrue(self.world.is_walkable(tuple(discovery[key])), (discovery['name'], key))
            self.assertGreater(discovery['changed_cells'], 8, discovery['name'])
            self.assertTrue(discovery['south_foreground_clear'], discovery['name'])

    def test_loops_and_returns_allow_only_explicit_natural_hops(self):
        design = self.require_design()
        from outdoor_exploration import outdoor_step_allowed
        from natural_hops import declared_jump_edge
        ground={(x,z):(x,h+1,z) for (x,z),(h,t) in self.world.surface.items() if t not in (246,249)}
        for region, data in design['regions'].items():
            loop = [tuple(p) for p in data['loop']]
            self.assertEqual(loop[0], loop[-1], region)
            self.assertGreater(len(loop), 180, region)
            # A real cycle has different ways in and out, no repeated linear spine.
            self.assertEqual(len(set(loop[:-1])), len(loop)-1, region)
            self.assertTrue(all((p[0],p[2]) not in self.world.building_footprint for p in loop),region)
            for index,(a,b) in enumerate(zip(loop,loop[1:]),1):
                span=declared_jump_edge(self.world,region,'loop',index)
                if span:
                    self.assertFalse(outdoor_step_allowed(self.world,a,b),(region,index))
                    self.assertTrue(data['requires_jump'])
                    self.assertFalse(data['walkable_without_jumps'])
                    for gap_index in span['gap_indices']:
                        gap=loop[gap_index]
                        self.assertEqual(self.world.voxel(gap[0],130,gap[2])&255,249)
                        self.assertFalse(self.world.is_walkable(gap))
                else:self.assertTrue(outdoor_step_allowed(self.world,a,b), (region,a,b))
            for discovery in (d for d in design['discoveries'] if d['region']==region):
                self.assertIn(tuple(discovery['point']), loop)
            for point in data['existing_stops']:
                self.assertIn(tuple(point),loop,region)
            self.assertGreater(len(data['shortcut']), 2, region)
            self.assertGreaterEqual(data['minimum_primary_trail_width'],3)
            self.assertGreaterEqual(data['turn_junction_clear_floor'],5)
            # Retain the original source-stage guarantee; final exceptions
            # are the exact annotated hops, not a blanket region waiver.
            self.assertEqual(data.get('source_stage_width_audit',data['width_audit'])['three_lane_failures'],0)
            for index,(a,b) in enumerate(zip(loop,loop[1:]),1):
                if declared_jump_edge(self.world,region,'loop',index):continue
                dx,dz=b[0]-a[0],b[2]-a[2]
                for offset in (-1,0,1):
                    aa=ground.get((a[0]-dz*offset,a[2]+dx*offset))
                    bb=ground.get((b[0]-dz*offset,b[2]+dx*offset))
                    self.assertIsNotNone(aa,(region,a,b,offset))
                    self.assertIsNotNone(bb,(region,a,b,offset))
                    self.assertLessEqual(abs(aa[1]-a[1]),1,(region,a,aa))
                    self.assertLessEqual(abs(bb[1]-b[1]),1,(region,b,bb))
                    self.assertTrue(outdoor_step_allowed(self.world,aa,bb),(region,a,b,offset))
            for a,b in zip(data['shortcut'],data['shortcut'][1:]):
                self.assertTrue(outdoor_step_allowed(self.world,tuple(a),tuple(b)), (region,a,b))
                dx,dz=b[0]-a[0],b[2]-a[2]
                for offset in (-1,0,1):
                    aa=ground.get((a[0]-dz*offset,a[2]+dx*offset))
                    bb=ground.get((b[0]-dz*offset,b[2]+dx*offset))
                    self.assertIsNotNone(aa,(region,a,b,offset))
                    self.assertIsNotNone(bb,(region,a,b,offset))
                    self.assertLessEqual(abs(aa[1]-a[1]),1,(region,a,aa))
                    self.assertLessEqual(abs(bb[1]-b[1]),1,(region,b,bb))
                    self.assertTrue(outdoor_step_allowed(self.world,aa,bb),(region,a,b,offset))

    def test_preserves_all_existing_authored_geometry(self):
        design = self.require_design()
        report = design['preservation']
        self.assertEqual(report['changed_existing_block_count'], 0)
        self.assertEqual(report['changed_existing_ramp_count'], 0)
        self.assertEqual(report['changed_original_route_support_count'], 0)
        self.assertEqual(report['changed_actor_anchor_count'], 0)
        self.assertEqual(report['removed_tree_count'], 0)
        self.assertEqual(design['new_bosses'], 0)
        self.assertEqual(design['new_quests'], 0)
        self.assertEqual(design['new_progression_gates'], 0)
        self.assertEqual(design['native_live_pacing_verified'], False)

    def test_discoveries_do_not_require_archdemon_or_flight(self):
        design = self.require_design()
        seen = self.world.reachable(self.world.start)
        for discovery in design['discoveries']:
            self.assertIn(tuple(discovery['point']), seen, discovery['name'])
            self.assertIn(tuple(discovery['reward_point']), seen, discovery['name'])

    def test_outdoor_trails_remain_visible_from_default_camera(self):
        # Independent default +Z native fixture rays: trees and house roofs
        # must not hide all three rays, even where foot-level lanes are clear.
        noncolliding={0,5,15,37,40,42,43,44,45,46,48,61,64,65,73,76,77,79,
            *range(80,102),121,133,140,141,142,147,149,177,179,181,183,185,
            186,187,191,192,196,197,205,206,207,209,210,211,212,246,247,248,249,253}
        for region,data in self.require_design()['regions'].items():
            for key in ('loop','shortcut'):
                for p in data[key][::8]:
                    blocked=0
                    for offset in (-.5,0,.5):
                        for n in range(1,49):
                            d=n/4
                            x=math.floor(p[0]+.5+offset)
                            y=math.floor(p[1]+.75+d*math.tan(math.radians(56)))
                            z=math.floor(p[2]+.5+d)
                            if self.world.voxel(x,y,z)&255 not in noncolliding:
                                blocked+=1;break
                    self.assertLess(blocked,3,(region,key,p))

if __name__ == '__main__':
    unittest.main()
