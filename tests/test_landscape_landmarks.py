import pathlib,sys,unittest
from collections import deque
ROOT=pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))

class LandscapeLandmarkTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  if not hasattr(cls,'world'):
   from seamless_world import SeamlessWorld
   cls.world=SeamlessWorld()
  from landscape_landmarks import build_landscape_landmarks
  cls.report=build_landscape_landmarks(cls.world)

 def test_real_waterfall_and_continuous_five_wide_supported_log(self):
  w=self.world;report=self.report
  feature=next(f for f in report['features'] if f['kind']=='log_waterfall')
  water={tuple(p) for p in feature['waterfall']['water_voxels']}
  self.assertGreaterEqual(feature['waterfall']['drop_tiles'],6)
  self.assertTrue(all(w.voxel(*p)&255==246 for p in water))
  self.assertIn(tuple(feature['waterfall']['source']),water)
  seen={next(iter(water))};queue=deque(seen)
  while queue:
   x,y,z=queue.popleft()
   for dx,dy,dz in ((1,0,0),(-1,0,0),(0,1,0),(0,-1,0),(0,0,1),(0,0,-1)):
    q=x+dx,y+dy,z+dz
    if q in water and q not in seen:seen.add(q);queue.append(q)
  self.assertEqual(seen,water,'The liquid source,fall andpool must connect in actual voxels')
  bark={tuple(p) for p in feature['log']['bark_voxels']}
  self.assertGreaterEqual(feature['log']['walkable_width'],3)
  self.assertTrue(all(w.voxel(*p)&255==49 for p in bark))
  seen={next(iter(bark))};queue=deque(seen)
  while queue:
   x,y,z=queue.popleft()
   for dx,dy,dz in ((1,0,0),(-1,0,0),(0,1,0),(0,-1,0),(0,0,1),(0,0,-1)):
    q=x+dx,y+dy,z+dz
    if q in bark and q not in seen:seen.add(q);queue.append(q)
  self.assertEqual(seen,bark,'Fallen trunk fragments float apart')
  for p in feature['log']['supported_ends']:self.assertNotEqual(w.voxel(*p)&255,0)
  self.assertGreaterEqual(feature['log']['under_log_headroom'],3)
  secret=feature['secret_chamber']
  self.assertGreaterEqual(secret['clear_width'],7)
  self.assertGreaterEqual(secret['clear_depth'],7)
  self.assertGreaterEqual(secret['clear_height'],3)
  self.assertEqual(secret['reward_entity_id'],110013)
  self.assertTrue(w.is_walkable(tuple(secret['reward_point'])))
  x0,z0,x1,z1=secret['bounds_xz']
  for x in range(x0,x1+1):
   for z in range(z0,z1+1):
    self.assertTrue(w.is_walkable((x,secret['floor_y']+1,z)))
    self.assertTrue(all(w.voxel(x,y,z)&255==0 for y in range(secret['floor_y']+1,secret['floor_y']+1+secret['clear_height'])))
    self.assertNotEqual(w.voxel(x,secret['floor_y']+1+secret['clear_height'],z)&255,0)
  self.assertIn('secret_dry_approach',feature['paths'])

 def test_new_routes_have_five_wide_no_jump_witnesses_and_dry_fall_egress(self):
  from landscape_landmarks import _step
  w=self.world
  for feature in self.report['features']:
   for name,path in feature['paths'].items():
    for a,b in zip(path,path[1:]):
     dx,dz=b[0]-a[0],b[2]-a[2]
     for offset in range(-2,3):
      aa=a[0]-dz*offset,a[1],a[2]+dx*offset;bb=b[0]-dz*offset,b[1],b[2]+dx*offset
      self.assertTrue(_step(w,aa,bb),(feature['name'],name,aa,bb))
   self.assertEqual(feature['new_required_jumps'],0)
  seen=w.reachable(w.start)
  for feature in self.report['features']:
   for name,path in feature['paths'].items():
    self.assertTrue(all(tuple(p) in seen for p in path),(feature['name'],name))
  log=next(f for f in self.report['features'] if f['kind']=='log_waterfall')
  shore=log['paths']['basin_walking_exit']
  self.assertEqual(shore[0][1],127)
  self.assertEqual(shore[-1][1],129)
  self.assertGreaterEqual(len(shore),5)
  self.assertTrue(all(w.voxel(x,y-1,z)&255 not in (0,246,249) for x,y,z in shore))
  for x,y,z in log['log']['bark_voxels']:
   landing=x,log['log']['under_log_floor_y']+1,z
   self.assertTrue(w.is_walkable(landing),landing)
   self.assertIn(landing,seen,('No safe way out below log',landing))

 def test_preserves_old_solids_actors_trees_routes_ramps_and_camera_corridors(self):
  self.assertTrue(all(v==0 for v in self.report['preservation'].values()))
  self.assertEqual(self.report['new_route_visibility']['blocked_points'],0)
  for row in self.report['displaced_noncolliding_scenery']:
   self.assertEqual(row['tile'],37)
   self.assertFalse(row['material_flags']['Collides'])
   self.assertFalse(row['material_flags']['CollidesSubUnit'])
   self.assertEqual(self.world.voxel(*row['point']),row['new_word'])
  from outdoor_exploration import _NONCOLLIDING,_VIEW_RAY
  points=[]
  for row in self.world.outdoor_exploration['regions'].values():
   for key in ('loop','shortcut'):points.extend(tuple(p) for p in row[key])
  for place in self.world.outdoor_exploration['discoveries']:
   points.extend(tuple(place[k]) for k in ('point','reward_point'))
  for x,y,z in points:
   self.assertTrue(any(all(self.world.voxel(x+side,y+dy,z+dz)&255 in _NONCOLLIDING for dy,dz in _VIEW_RAY) for side in (0,1)),(x,y,z))

 def test_elevation_and_jumping_budgets_and_idempotence(self):
  r=self.report
  self.assertLessEqual(r['outdoor_elevation_ratio'],.25)
  self.assertEqual(r['new_required_jumps'],0)
  self.assertEqual(r['new_jump_sections'],0)
  for key in ('new_quests','new_rewards','new_encounters','new_bosses'):self.assertEqual(r[key],0)
  self.assertEqual(len(self.world.jump_sections['courses']),3)
  from landscape_landmarks import build_landscape_landmarks
  self.assertIs(build_landscape_landmarks(self.world),r)

if __name__=='__main__':unittest.main()
