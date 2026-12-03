"""Intentional optional single-hop loops, with no undeclared walking gaps."""
import json,pathlib,sys,unittest
ROOT=pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))

class NaturalHopTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  from natural_hops import build_natural_hops
  if not hasattr(cls,'world'):
   from seamless_world import SeamlessWorld
   cls.world=SeamlessWorld()
  cls.report=build_natural_hops(cls.world)

 def test_four_short_hops_and_explicit_twenty_percent_route_budget(self):
  r=self.report
  self.assertEqual({h['region'] for h in r['hops']},{'Thornwake','Bellsunder','Gloamfen','Duskwater'})
  self.assertEqual(len(r['hops']),4)
  self.assertEqual(len(self.world.jump_sections['courses']),3)
  self.assertEqual(r['route_budget']['authored_routes'],35)
  self.assertEqual(r['route_budget']['routes_with_jumps'],7)
  self.assertEqual(r['route_budget']['ratio'],7/35)
  self.assertLessEqual(r['outdoor_elevation_ratio'],.25)
  for key in ['new_bosses','new_rewards','new_encounters','new_quests','main_progression_jumps_required']:self.assertEqual(r[key],0)

 def test_real_void_and_roomy_banks_are_not_faked_as_walkable(self):
  w=self.world
  for h in self.report['hops']:
   self.assertEqual(len(h['pit_columns']),18)
   for x,z in h['pit_columns']:
    self.assertEqual(w.surface[x,z],(130,249))
    for y in range(96,133):self.assertEqual(w.voxel(x,y,z)&255,249 if y==130 else 0)
    self.assertFalse(w.is_walkable((x,131,z)))
    self.assertFalse(w.is_walkable((x,133,z)))
   for a,b,c,d in h['platform_rectangles']:
    self.assertGreaterEqual(c-a+1,7);self.assertGreaterEqual(d-b+1,7)
    for x in range(a,c+1):
     for z in range(b,d+1):
      self.assertTrue(w.is_walkable((x,133,z)),(h['id'],x,z))
      self.assertEqual(w.voxel(x,135,z)&255,0)

 def test_only_exact_declared_loop_edges_may_require_a_jump(self):
  from natural_hops import declared_jump_edge
  from outdoor_exploration import outdoor_step_allowed
  w=self.world
  for region,data in w.outdoor_exploration['regions'].items():
   for kind in ['loop','shortcut']:
    path=data[kind]
    for index,(a,b) in enumerate(zip(path,path[1:]),1):
     span=declared_jump_edge(w,region,kind,index)
     if span:
      self.assertEqual(kind,'loop');self.assertIn(index,range(span['takeoff_index']+1,span['landing_index']+1))
      self.assertFalse(outdoor_step_allowed(w,tuple(a),tuple(b)))
     else:self.assertTrue(outdoor_step_allowed(w,tuple(a),tuple(b)),(region,kind,index,a,b))
  for h in self.report['hops']:
   data=w.outdoor_exploration['regions'][h['region']]
   self.assertTrue(data['requires_jump']);self.assertFalse(data['walkable_without_jumps'])
   self.assertEqual([s['kind'] for s in data['traversal']],['walk','jump','walk'])
   self.assertIsNone(declared_jump_edge(w,h['region'],'shortcut',h['loop_gap_indices'][0]))

 def test_main_routes_rewards_and_existing_geometry_are_preserved(self):
  self.assertTrue(all(v==0 for v in self.report['preservation'].values()))
  w=self.world;seen=w.reachable(w.start)
  for d in w.outdoor_exploration['discoveries']:
   for key in ['point','reward_point']:self.assertIn(tuple(d[key]),seen,(d['name'],key))
  for h in self.report['hops']:
   for key in ['entry','takeoff','landing','exit']:self.assertIn(tuple(h[key]),seen,(h['name'],key))
  self.assertEqual(len(w.independent_region_paths()),8)

 def test_idempotence_and_annotation_rejection(self):
  from natural_hops import build_natural_hops,declared_jump_edge
  self.assertIs(build_natural_hops(self.world),self.report)
  self.assertIsNone(declared_jump_edge(self.world,'Not a region','loop',0))
  for h in self.report['hops']:
   self.assertIsNone(declared_jump_edge(self.world,h['region'],'loop',h['loop_gap_indices'][0]-2))

if __name__=='__main__':unittest.main()
