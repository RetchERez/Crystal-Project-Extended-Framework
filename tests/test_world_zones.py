import json,pathlib,sys,unittest
ROOT=pathlib.Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
class ZoneMembershipTests(unittest.TestCase):
 def test_world_edge_hulls_and_tile_rectangles_match_inclusive_contract(self):
  from world_zones import in_convex_hull,in_rectangle
  p=[[0,0],[10,0],[10,10],[0,10]]
  for q in [(0,133,0),(10,133,10),(5,133,5)]:self.assertTrue(in_convex_hull(q,p))
  self.assertFalse(in_convex_hull((10.01,133,5),p))
  self.assertTrue(in_rectangle((3.99,133,4.99),[1,2,3,4]));self.assertFalse(in_rectangle((4,133,4.99),[1,2,3,4]))
 def test_all_fifteen_sections_and_vertical_exceptions(self):
  from world_zones import zone_from_spec
  s=json.loads((ROOT/'canon/ZONE_SECTIONS.json').read_text())
  self.assertEqual({z['id'] for z in s['zones']},set(range(15)))
  self.assertEqual(zone_from_spec(s,(487.5,133,527.5)),0)
  self.assertEqual(zone_from_spec(s,(488.5,197,575.5)),0)
  self.assertNotEqual(zone_from_spec(s,(488.5,133,575.5)),0)
  self.assertEqual(zone_from_spec(s,(300.5,117,564.5)),1)
  self.assertNotEqual(zone_from_spec(s,(300.5,133,564.5)),1)

class WorldZoneGeometryTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  if not hasattr(cls,'world'):
   from zoned_world import ZonedWorld
   cls.world=ZonedWorld()
  from world_zones import build_world_zones
  cls.report=build_world_zones(cls.world)

 def test_twenty_eight_broad_bidirectional_road_links(self):
  from world_zones import zone_at
  w=self.world;links=self.report['links'];keys={l['npc_key']:l for l in links}
  self.assertEqual(len(links),56);self.assertEqual(len(keys),56)
  for l in links:
   reverse=keys[l['reverse_npc_key']]
   self.assertEqual((reverse['from_zone_id'],reverse['to_zone_id']),(l['to_zone_id'],l['from_zone_id']))
   self.assertIn(l['facing'],(0,2,3,5))
   for key,zone in [('source','from_zone_id'),('arrival','to_zone_id')]:
    x,y,z=l[key];self.assertEqual(zone_at(w,(x+.5,y,z+.5)),l[zone],(l['id'],key))
   x,y,z=l['arrival']
   for dx in range(-3,4):
    for dz in range(-3,4):
     self.assertTrue(w.is_walkable((x+dx,y,z+dz)),l['id'])
     self.assertEqual(w.voxel(x+dx,y+2,z+dz)&255,0)
     self.assertEqual(zone_at(w,(x+dx+.5,y,z+dz+.5)),l['to_zone_id'])
   box=reverse['trigger_bounds'];gap=max(max(box['XNeg']-(x+.5),0,(x+.5)-box['XPos']),max(box['ZNeg']-(z+.5),0,(z+.5)-box['ZPos']))
   self.assertGreaterEqual(gap,5,l['id'])

 def test_every_original_progression_route_stays_in_its_inner_section(self):
  from world_zones import zone_at
  for index,(name,rows) in enumerate(self.world.independent_region_paths().items()):
   for kind in ['main','secondary']:
    for x,y,z in rows[kind]:self.assertEqual(zone_at(self.world,(x+.5,y,z+.5)),index+2,(name,kind,x,y,z))
  self.assertEqual(self.report['road_graph_reachable_sections'],list(range(15)))

 def test_organic_roads_replace_grid_paint_without_geometry_damage(self):
  r=self.report
  self.assertGreater(len(r['retired_outer_paving']),5000)
  self.assertGreater(len(r['outer_roads']),16)
  self.assertGreater(sum(len(p['control_points']) for p in r['outer_roads']),16)
  self.assertGreater(len(r['new_road_paint_columns']),5000)
  self.assertTrue(all(v==0 for v in r['preservation'].values()),r['preservation'])
  self.assertLessEqual(r['outdoor_elevation_ratio'],.25)
  self.assertEqual(len(r['town_finishes']),8)
  self.assertTrue(all(p['painted_columns'] for p in r['town_finishes']))
  self.assertTrue(any(p['zone_id'] in (10,11,12,13) for p in r['boundary_landmarks']))

 def test_every_new_road_is_physically_wide_and_visible(self):
  from outdoor_exploration import outdoor_step_allowed,_NONCOLLIDING,_VIEW_RAY
  from world_zones import zone_at
  w=self.world
  for road in self.report['outer_roads']:
   path=road['points']
   for index,p in enumerate(path):
    x,y,z=p;self.assertTrue(w.is_walkable(p),p)
    self.assertEqual(zone_at(w,(x+.5,y,z+.5)),road['zone_id'])
    self.assertTrue(any(all(w.voxel(x+side,y+dy,z+dz)&255 in _NONCOLLIDING for dy,dz in _VIEW_RAY) for side in (0,1)),p)
    if not index:continue
    a=path[index-1];dx,dz=x-a[0],z-a[2]
    for side in (-1,0,1):
     aa=(a[0]-dz*side,w.surface[a[0]-dz*side,a[2]+dx*side][0]+1,a[2]+dx*side)
     bb=(x-dz*side,w.surface[x-dz*side,z+dx*side][0]+1,z+dx*side)
     self.assertTrue(outdoor_step_allowed(w,aa,bb),(aa,bb))
     if aa[1]!=bb[1]:self.assertIn(w.voxel(*(aa if aa[1]<bb[1] else bb))&255,(112,216,217))

 def test_deep_ownership_never_captures_surface_ocean(self):
  from world_zones import zone_at
  self.assertEqual(zone_at(self.world,(32.5,118,736.5)),13)
  s=self.report
  for row in s['height_overrides']:
   if row.get('reason','').startswith('Regional deep expedition'):
    self.assertEqual((row['min_foot_y'],row['max_foot_y']),(103,115.75))
    a,b,c,d=row['bounds_xz'];self.assertEqual(zone_at(self.world,((a+c)/2,105,(b+d)/2)),row['zone_id'])

if __name__=='__main__':unittest.main()
