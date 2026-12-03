import importlib.util,json,pathlib,sys,unittest
ROOT=pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))

class JumpSectionTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  from seamless_world import SeamlessWorld
  from jump_sections import build_jump_sections
  cls.world=SeamlessWorld()
  from outdoor_exploration import build_outdoor_exploration
  build_outdoor_exploration(cls.world)
  cls.design=build_jump_sections(cls.world)
  cls.spec=json.loads((ROOT/'canon/JUMP_SECTIONS.json').read_text())

 def test_exactly_three_short_optional_courses_with_roomy_breathers(self):
  d=self.design
  self.assertEqual(len(d['courses']),3)
  self.assertEqual({c['reward_entity_id'] for c in d['courses']},{110017,110027,110057})
  for c in d['courses']:
   self.assertEqual(c['gap_width_tiles'],[2,2])
   self.assertEqual(c['platform_sizes'],[[8,7],[9,7],[12,7]])
   self.assertGreaterEqual(c['north_south_pit_margin_tiles'],3)
   self.assertEqual(c['new_encounters'],0)
   self.assertEqual(c['new_rewards'],0)
   self.assertTrue(self.world.is_walkable(tuple(c['reward_point'])))
   self.assertTrue(self.world.is_walkable(tuple(c['middle_breather'])))

 def test_black_plane_is_not_a_walkable_floor_and_pits_are_open_air(self):
  w=self.world;d=self.design
  self.assertEqual(d['void_voxel_id'],249)
  for c in d['courses']:
   decks=c['platform_rectangles']
   for x,z in c['pit_columns']:
    self.assertEqual(w.voxel(x,130,z)&255,249)
    self.assertEqual(w.surface[x,z],(130,249))
    self.assertFalse(w.is_walkable((x,131,z)),(c['name'],x,z))
    for y in (96,120,129,131,132):self.assertEqual(w.voxel(x,y,z)&255,0)
    self.assertFalse(any(r[0]<=x<=r[2] and r[1]<=z<=r[3] for r in decks))

 def test_all_courses_have_a_wide_no_jump_walking_bypass(self):
  from outdoor_exploration import outdoor_step_allowed
  w=self.world
  for c in self.design['courses']:
   path=[tuple(p) for p in c['walking_bypass']]
   self.assertEqual(path[0],tuple(c['entry']))
   self.assertEqual(path[-1],tuple(c['exit']))
   for a,b in zip(path,path[1:]):
    dx,dz=b[0]-a[0],b[2]-a[2]
    for p in (a,b):
     for offset in (-1,0,1):self.assertTrue(w.is_walkable((p[0]-dz*offset,p[1],p[2]+dx*offset)),(c['name'],p,offset))
   for a,b in zip(path,path[1:]):self.assertTrue(outdoor_step_allowed(w,a,b))
   self.assertNotIn(tuple(c['middle_breather']),path,'Walking bypass entered the optional jump island')

 def test_preserves_original_landscape_and_all_story_walking_circuits(self):
  d=self.design;w=self.world
  self.assertEqual(d['existing_blocks_changed'],0)
  self.assertGreater(d['main_walking_steps_preserved'],9000)
  self.assertEqual(d['new_bosses'],0)
  self.assertEqual(d['new_encounters'],0)
  self.assertEqual(d['new_rewards'],0)
  for place in w.outdoor_exploration['discoveries']:self.assertTrue(w.is_walkable(tuple(place['reward_point'])))
  seen=w.reachable(w.start)
  for c in d['courses']:
   self.assertIn(tuple(c['entry']),seen)
   self.assertIn(tuple(c['exit']),seen)
   self.assertNotIn(tuple(c['middle_breather']),seen,'Optional island has an unintended walking connection')

if __name__=='__main__':unittest.main()
