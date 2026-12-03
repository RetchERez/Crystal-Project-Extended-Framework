"""Three finite optional caches have safe physical entrances and walking returns."""
import importlib.util,pathlib,sys,unittest
from collections import deque
ROOT=pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))

class WorldSecretTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  cls.available=importlib.util.find_spec('world_secrets') is not None
  if not cls.available:return
  if not hasattr(cls,'world'):
   from seamless_world import SeamlessWorld
   cls.world=SeamlessWorld()
  from landscape_landmarks import build_landscape_landmarks
  build_landscape_landmarks(cls.world)
  from world_secrets import build_world_secrets
  cls.report=build_world_secrets(cls.world)

 def design(self):
  self.assertTrue(self.available,'Missing actual well and two natural secret spaces')
  return self.report

 def test_three_optional_rooms_reuse_exact_existing_cache_ids(self):
  report=self.design();self.assertEqual(len(report['secrets']),3)
  self.assertEqual({s['reward_entity_id'] for s in report['secrets']},{110003,110063,110073})
  self.assertEqual({s['region'] for s in report['secrets']},{'Thornwake','Gloamfen','Duskwater'})
  for s in report['secrets']:
   self.assertGreaterEqual(s['room']['clear_width'],7)
   self.assertGreaterEqual(s['room']['clear_depth'],7)
   self.assertGreaterEqual(s['minimum_passage_width'],3)
   self.assertTrue(self.world.is_walkable(tuple(s['reward_point'])),s['name'])
  for k in ('new_rewards','new_bosses','new_encounters','new_quests','new_jump_sections'):
   self.assertEqual(report[k],0,k)

 def test_well_has_three_by_three_open_shaft_and_broad_dry_landing(self):
  well=next(s for s in self.design()['secrets'] if s['kind']=='well')
  self.assertGreaterEqual(well['drop_tiles'],5);self.assertLessEqual(well['drop_tiles'],8)
  left,top,right,bottom=well['mouth_bounds_xz']
  self.assertEqual((right-left+1,bottom-top+1),(3,3))
  landing=tuple(well['landing']);self.assertTrue(self.world.is_walkable(landing))
  self.assertNotIn(self.world.voxel(landing[0],landing[1]-1,landing[2])&255,(0,246,249))
  for x in range(left,right+1):
   for z in range(top,bottom+1):
    for y in range(landing[1]+1,134):
     self.assertEqual(self.world.voxel(x,y,z)&255,0,(x,y,z))

 def test_every_room_and_exit_has_reversible_three_wide_no_jump_witnesses(self):
  from outdoor_exploration import outdoor_step_allowed
  for s in self.design()['secrets']:
   w=self.world
   for name,path in s['paths'].items():
    for a,b in zip(path,path[1:]):
     dx,dz=b[0]-a[0],b[2]-a[2]
     for side in (-1,0,1):
      aa=a[0]-dz*side,a[1],a[2]+dx*side
      bb=b[0]-dz*side,b[1],b[2]+dx*side
      self.assertTrue(outdoor_step_allowed(w,aa,bb),(s['name'],name,aa,bb))
      self.assertTrue(outdoor_step_allowed(w,bb,aa),(s['name'],name,bb,aa))
   start=tuple(s['reward_point']);goal=tuple(s['entry']);allowed={tuple(p) for p in s['walkable_floor']}
   seen={start};queue=deque([start])
   while queue:
    p=queue.popleft()
    for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
     for dy in (-1,0,1):
      q=p[0]+dx,p[1]+dy,p[2]+dz
      if q in allowed and q not in seen and outdoor_step_allowed(w,p,q):seen.add(q);queue.append(q)
   self.assertIn(goal,seen,s['name'])
   self.assertTrue(allowed<=seen,(s['name'],'A room or stair floor is stranded'))

 def test_source_preservation_camera_hints_and_elevation_budget(self):
  r=self.design();self.assertTrue(all(v==0 for v in r['preservation'].values()),r['preservation'])
  self.assertLessEqual(r['outdoor_elevation_ratio'],.25)
  from world_secrets import source_view_clear
  for s in r['secrets']:
   for p in s['viewpoints']:self.assertTrue(source_view_clear(self.world,tuple(p)),(s['name'],p))
   for p in s['walkable_floor']:self.assertTrue(source_view_clear(self.world,tuple(p)),(s['name'],'room/stair view',p))
  for row in r['displaced_noncolliding_scenery']:self.assertEqual(row['tile'],37)
  from world_secrets import build_world_secrets
  self.assertIs(build_world_secrets(self.world),r)

 def test_all_rooms_connect_to_the_existing_surface_world(self):
  r=self.design();seen=self.world.reachable(self.world.start)
  for s in r['secrets']:
   for p in s['walkable_floor']:self.assertIn(tuple(p),seen,(s['name'],p))

if __name__=='__main__':unittest.main()
