import copy,json,pickle,sys,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from dungeon_flow import enhance_dungeon_flow


class DungeonFlowTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  cls.w=pickle.loads((ROOT/'work/dungeon_architecture_20261119/world.pkl').read_bytes());cls.m=json.loads((ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json').read_text(encoding='utf8'))
  cls.entities=copy.deepcopy(cls.m['Entities']);cls.before=set(cls.w.underground_walk)
  cls.old_words={(x,y+dy,z):cls.w.voxel(x,y+dy,z)for x,y,z in cls.before for dy in range(-1,6)}
  cls.ramps={p:cls.w.voxel(*p)for p in cls.w.ramps};cls.surface=dict(cls.w.surface)
  fixtures=[tuple(f['point'])for r in cls.w.dungeon_architecture['regions']for room in r['rooms']for f in room['fixtures']]
  fixtures.extend(tuple(f['point'])for e in cls.w.dungeon_expeditions['expeditions']for room in e['rooms']for f in room['native_lights'])
  cls.fixture_words={p:cls.w.voxel(*p)for p in fixtures}
  cls.content=copy.deepcopy([{k:e[k]for k in('edges','paths','entry_point','boss_point','encounters','cache_targets')}for e in cls.w.dungeon_expeditions['expeditions']])
  cls.r=enhance_dungeon_flow(cls.w,cls.m)
 def test_old_floors_ceilings_routes_and_content_unchanged(self):
  self.assertEqual(self.m['Entities'],self.entities)
  self.assertEqual(self.w.surface,self.surface)
  for p,v in self.old_words.items():self.assertEqual(self.w.voxel(*p),v,p)
  for p,v in self.ramps.items():self.assertEqual(self.w.voxel(*p),v,p)
  for p,v in self.fixture_words.items():self.assertEqual(self.w.voxel(*p),v,p)
  self.assertEqual([{k:e[k]for k in('edges','paths','entry_point','boss_point','encounters','cache_targets')}for e in self.w.dungeon_expeditions['expeditions']],self.content)
 def test_all_regions_gain_real_connected_exploration_floor(self):
  from world_secrets import source_view_clear
  from dungeon_expeditions import connected_floor
  self.assertEqual(len(self.r['regions']),8);self.assertGreater(self.r['added_floor_cells'],1000)
  for e,r in zip(self.w.dungeon_expeditions['expeditions'],self.r['regions']):
   self.assertGreater(r['added_floor_cells'],30)
   seen=connected_floor(self.w,e['entry_point'],e['walkable_floor'])
   self.assertEqual(len(seen),len(e['walkable_floor']))
   for p in e['flow_added_floor']:
    self.assertNotIn(p,self.before);self.assertIn(p,seen);self.assertTrue(self.w.is_walkable(p));self.assertTrue(source_view_clear(self.w,p))
    x,y,z=p;self.assertNotEqual(self.w.voxel(x,y-1,z)&255,0);self.assertNotEqual(self.w.voxel(x,y+5,z)&255,0)
    a,b,c,d=e['bounds_xz'];self.assertTrue(a<=x<=c and b<=z<=d)
 def test_bounded_receipt_and_idempotence(self):
  count=len(self.w.blocks);self.assertIs(enhance_dungeon_flow(self.w,self.m),self.r);self.assertEqual(count,len(self.w.blocks))
  self.assertEqual(self.r['new_graph_edges'],0)
  for e in self.r['edits']:
   x,y,z=e['point'];self.assertLess(y,129)
   self.assertFalse(425<=x<560 and 470<=z<585)

if __name__=='__main__':unittest.main()
