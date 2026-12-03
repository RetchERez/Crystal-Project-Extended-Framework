"""Room networks must add choices without damaging old routes or hiding actors."""
import importlib.util,pathlib,sys,unittest
ROOT=pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
class RegionalExpeditionDesignTests(unittest.TestCase):
 def test_eight_distinct_region_networks_with_bounded_main_routes(self):
  import hashlib,json
  spec=json.loads((ROOT/'canon/DUNGEON_EXPEDITIONS.json').read_text())
  signatures=[];unlabelled=[]
  for region in spec['regions']:
   self.assertIn('edges',region,region['region'])
   edges={tuple(sorted(e)) for e in region['edges']};graph={i:set() for i in range(12)}
   for a,b in edges:
    self.assertIn(a,range(12));self.assertIn(b,range(12));self.assertNotEqual(a,b)
    graph[a].add(b);graph[b].add(a)
   seen={0};todo=[0]
   while todo:
    for n in graph[todo.pop()]-seen:seen.add(n);todo.append(n)
   self.assertEqual(len(seen),12);self.assertGreaterEqual(len(edges)-11,3)
   for i,neighbors in graph.items():
    if len(neighbors)==1:self.assertIn(i,(0,3,7,9,11),region['region'])
   main=region['main_room_indices'];self.assertEqual((main[0],main[-1]),(0,11));self.assertLessEqual(len(main),7)
   centers=region['room_centers_xz'];self.assertEqual(len({tuple(p) for p in centers}),12)
   distances={0:0};queue=[0]
   for a in queue:
    for b in graph[a]:
     if b not in distances:distances[b]=distances[a]+1;queue.append(b)
   self.assertGreaterEqual(distances[11],5)
   self.assertLessEqual(sum(abs(centers[a][0]-centers[b][0])+abs(centers[a][1]-centers[b][1]) for a,b in zip(main,main[1:])),240)
   for a,b in zip(main,main[1:]):self.assertIn(tuple(sorted((a,b))),edges)
   signatures.append((tuple(sorted(edges)),tuple(map(tuple,centers))))
   colors={i:str(len(graph[i])) for i in graph}
   for _ in range(4):colors={i:hashlib.sha256((colors[i]+str(sorted(colors[n] for n in graph[i]))).encode()).hexdigest() for i in graph}
   unlabelled.append(tuple(sorted((x-min(p[0] for p in centers),z-min(p[1] for p in centers)) for x,z in centers)))
  self.assertEqual(len(set(signatures)),8,'Regional routes still reuse one room graph')
  self.assertEqual(len(set(unlabelled)),8,'Regional embedded floorplans must differ beyond room labels')
  self.assertEqual(len({r['inlay_pattern'] for r in spec['regions']}),8)
  self.assertEqual(len({tuple(r['shape_pattern']) for r in spec['regions']}),8)

class DungeonExpeditionTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  cls.available=importlib.util.find_spec('dungeon_expeditions') is not None
  if not cls.available:return
  if not hasattr(cls,'world'):
   from seamless_world import SeamlessWorld
   cls.world=SeamlessWorld()
  from dungeon_expeditions import build_dungeon_expeditions
  cls.report=build_dungeon_expeditions(cls.world)
 def design(self):
  self.assertTrue(self.available,'Missing actual eight deep dungeon room networks')
  return self.report
 def test_eight_twelve_room_expeditions_reuse_existing_boss_and_cache_content(self):
  r=self.design();self.assertEqual(len(r['expeditions']),8)
  for i,s in enumerate(r['expeditions']):
   self.assertEqual(len(s['rooms']),12);self.assertEqual(len({q['role']for q in s['rooms']}),12)
   self.assertEqual(len(s['encounters']),8);self.assertEqual(len(s['cache_targets']),3)
   self.assertEqual([e['room_id'] for e in s['encounters']],[1,2,3,5,6,7,8,9])
   self.assertEqual({c['existing_entity_id']for c in s['cache_targets']},{110000+i*10+n for n in (4,5,6)})
   self.assertEqual(tuple(self.world.poi[s['region']]['outer_boss']),tuple(s['boss_point']))
   self.assertEqual(s['floor_y'],104);self.assertEqual(s['descent_tiles'],8)
   self.assertNotEqual(s['old_boss_point'],s['boss_point'])
   for room in s['rooms']:
    self.assertGreaterEqual(room['clear_width'],23);self.assertGreaterEqual(room['clear_depth'],19)
  self.assertEqual(r['new_bosses'],0);self.assertEqual(r['new_rewards'],0)
 def test_every_corridor_and_tread_is_five_wide_and_reversible(self):
  from outdoor_exploration import outdoor_step_allowed
  for s in self.design()['expeditions']:
   for name,path in s['paths'].items():
    for a,b in zip(path,path[1:]):
     dx,dz=b[0]-a[0],b[2]-a[2]
     self.assertEqual(abs(dx)+abs(dz),1,(name,a,b))
     for side in range(-2,3):
      aa=(a[0]-dz*side,a[1],a[2]+dx*side);bb=(b[0]-dz*side,b[1],b[2]+dx*side)
      self.assertTrue(outdoor_step_allowed(self.world,aa,bb),(s['region'],name,aa,bb))
      self.assertTrue(outdoor_step_allowed(self.world,bb,aa),(s['region'],name,bb,aa))
 def test_all_rooms_and_content_reach_the_old_foyer_without_mounts_or_jumps(self):
  from dungeon_expeditions import connected_floor
  for s in self.design()['expeditions']:
   seen=connected_floor(self.world,s['entry_point'],s['walkable_floor'])
   self.assertEqual(len(seen),len(s['walkable_floor']),s['region'])
   for p in [s['boss_point'],*[e['point']for e in s['encounters']],*[c['point']for c in s['cache_targets']]]:self.assertIn(tuple(p),seen)
   self.assertGreaterEqual(len(s['edges'])-len(s['rooms'])+1,3)
 def test_room_clearing_support_ceiling_and_native_cutaway_are_real(self):
  from world_secrets import source_view_clear
  for s in self.design()['expeditions']:
   for room in s['rooms']:
    x0,z0,x1,z1=room['clear_bounds_xz']
    for x in range(x0,x1+1):
     for z in range(z0,z1+1):self.assertTrue(self.world.is_walkable((x,105,z)),(s['region'],room['name'],x,z))
   for p in s['walkable_floor']:
    self.assertTrue(source_view_clear(self.world,tuple(p)),(s['region'],'floor camera',p))
   for p in s['visibility_probes']:
    self.assertTrue(source_view_clear(self.world,tuple(p)),(s['region'],p))
    self.assertTrue(any(self.world.voxel(p[0],y,p[2])&0x300==0x300 and self.world.voxel(p[0],y,p[2])&255 for y in range(p[1]+2,p[1]+9)),(s['region'],'No physical flagged ceiling',p))
 def test_each_room_has_two_supported_native_lights_clear_of_walking_core(self):
  from map_polish import REGION_LIGHTS
  for s in self.design()['expeditions']:
   for room in s['rooms']:
    self.assertEqual(len(room.get('native_lights',[])),2,(s['region'],room['name'],'Missing physical lighting'))
    x0,z0,x1,z1=room['clear_bounds_xz']
    for light in room['native_lights']:
     x,y,z=light['point'];self.assertFalse(x0<=x<=x1 and z0<=z<=z1)
     self.assertEqual(self.world.voxel(x,y,z)&255,REGION_LIGHTS[s['region']],(s['region'],room['name'],light['point']))
     self.assertEqual(self.world.voxel(x,y-1,z)&255,light['support_tile_id'])
     self.assertTrue(light['native_light_source'])
     self.assertTrue(any(self.world.voxel(x+dx,y,z+dz)&255==0 for dx,dz in((1,0),(-1,0),(0,1),(0,-1))),(s['region'],room['name'],'Light buried in solid wall',light['point']))
 def test_deep_floors_never_enter_surface_jump_recovery_xz_bounds(self):
  import json
  areas=json.loads((ROOT/'canon/JUMP_SECTIONS.json').read_text())['courses']+json.loads((ROOT/'canon/NATURAL_HOPS.json').read_text())['hops']
  for s in self.design()['expeditions']:
   for area in areas:
    x0,z0,x1,z1=area['bounds_xz']
    for x,y,z in s['walkable_floor']:
     self.assertFalse(x0<=x<=x1 and z0<=z<=z1,(s['region'],'Would trigger XZ-only surface recovery',x,y,z))
 def test_surface_secondary_actors_and_existing_authored_geometry_are_preserved(self):
  r=self.design();self.assertTrue(all(v==0 for v in r['preservation'].values()),r['preservation'])
  for s in r['expeditions']:
   self.assertEqual(self.world.poi[s['region']]['secondary_entrance'],tuple(s['old_secondary_entrance']))
   self.assertTrue(self.world.is_walkable(tuple(s['old_secondary_entrance'])))
   self.assertEqual(s['biome_id'],s['height_override']['biome_id'])
   self.assertLessEqual(s['height_override']['min_foot_y'],105)
   self.assertEqual(s['height_override']['max_foot_y'],115.75)
  from dungeon_expeditions import build_dungeon_expeditions
  self.assertIs(build_dungeon_expeditions(self.world),r)
 def test_regional_patterns_are_real_and_room_cores_remain_generous(self):
  masks=[]
  for s in self.design()['expeditions']:
   self.assertIn('inlay_pattern',s);self.assertIn('shape_pattern',s)
   room=s['rooms'][0];x,_,z=room['center'];accent=s['inlay_material_id']
   masks.append(tuple(self.world.voxel(x+dx,104,z+dz)&255==accent for dx in range(-8,9) for dz in range(-8,9)))
   for room in s['rooms']:
    self.assertEqual(room['inlay_pattern'],s['inlay_pattern'])
   self.assertLessEqual(len(s['main_room_indices']),7)
  self.assertEqual(len(set(masks)),8,'Actual regional floor inlays must differ')
if __name__=='__main__':unittest.main()
