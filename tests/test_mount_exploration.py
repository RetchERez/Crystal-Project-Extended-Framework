"""Roomy mount discoveries must have real water, safe returns and honest access."""
from pathlib import Path
import sys,unittest
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))

class MountExplorationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from seamless_world import SeamlessWorld
        from mount_exploration import build_mount_exploration
        if not hasattr(cls,'world'):cls.world=SeamlessWorld()
        cls.report=build_mount_exploration(cls.world)

    def test_two_meaningful_branches_and_no_extra_loot_or_boss(self):
        self.assertEqual({b['requires'] for b in self.report['branches']},{'swimming','gliding'})
        self.assertEqual(len(self.report['branches']),2)
        self.assertEqual(self.report['new_rewards'],0);self.assertEqual(self.report['new_bosses'],0)
        self.assertEqual(self.report['traversal_budget']['routes_with_jumps_or_gliding'],8)
        self.assertEqual(self.report['traversal_budget']['authored_routes'],37)
        self.assertLessEqual(self.report['outdoor_elevation_ratio'],.25)

    def test_beach_stairs_have_wide_dry_native_walking_returns(self):
        from outdoor_exploration import outdoor_step_allowed
        for branch in self.report['branches']:
            path=branch['walking_return']
            for a,b in zip(path,path[1:]):
                self.assertTrue(outdoor_step_allowed(self.world,tuple(a),tuple(b)),(branch['id'],a,b))
                for side in (-2,-1,0,1,2):
                    dx,dz=b[0]-a[0],b[2]-a[2]
                    aa=(a[0]-dz*side,a[1],a[2]+dx*side);bb=(b[0]-dz*side,b[1],b[2]+dx*side)
                    self.assertTrue(outdoor_step_allowed(self.world,aa,bb),(branch['id'],aa,bb))

    def test_glide_has_generous_verified_envelope_and_safe_water_below(self):
        branch=next(b for b in self.report['branches'] if b['requires']=='gliding')
        self.assertEqual((branch['gap_tiles'],branch['landing_drop_tiles']),(14,4))
        self.assertGreaterEqual(branch['launch_window_tiles'],3.2)
        x0,z0,x1,z1=branch['landing_rect']
        self.assertGreaterEqual(x1-x0+1,13);self.assertGreaterEqual(z1-z0+1,7)
        for x in range(x0,x1+1):
            for z in range(z0,z1+1):self.assertTrue(self.world.is_walkable((x,129,z)))
        for x,z in branch['gap_columns']:
            self.assertEqual(self.world.surface[x,z],(118,246))
            for y in range(111,119):self.assertEqual(self.world.voxel(x,y,z)&255,246)

    def test_swim_island_needs_water_crossing_and_both_chests_have_clear_floors(self):
        world=self.world;seen=world.reachable(world.start)
        for branch in self.report['branches']:
            self.assertIn(tuple(branch['entry']),seen)
            self.assertNotIn(tuple(branch['reward_point']),seen)
            self.assertTrue(world.is_walkable(tuple(branch['reward_point'])))
        branch=next(b for b in self.report['branches'] if b['requires']=='swimming')
        x0,z0,x1,z1=branch['water_gap_rect']
        self.assertEqual(x1-x0+1,branch['water_gap_tiles'])
        self.assertGreaterEqual(branch['water_gap_tiles'],14)
        for x in range(x0,x1+1):
            for z in range(z0,z1+1):
                for y in range(111,119):self.assertEqual(world.voxel(x,y,z)&255,246)

    def test_only_recorded_old_coastal_terrain_steps_changed(self):
        self.assertEqual(self.report['protected_content_changes'],0)
        for row in self.report['retired_terrain_steps']:
            self.assertIn(row['old_word']&255,(112,216,217))
            self.assertNotIn(tuple(row['point']),self.world.ramps)
        from mount_exploration import build_mount_exploration
        self.assertIs(build_mount_exploration(self.world),self.report)

if __name__=='__main__':unittest.main()
