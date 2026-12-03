import copy,json,pickle,sys,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from micro_discoveries import add_micro_discoveries
from world_secrets import source_view_clear
from campaign_data import read_database
from seamless_world import CENTERS

class MicroDiscoveriesTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  cls.w=pickle.loads((ROOT/'work/dungeon_architecture_20261119/world.pkl').read_bytes());cls.m=json.loads((ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json').read_text(encoding='utf8'));cls.old=copy.deepcopy(cls.m);cls.blocks=dict(cls.w.blocks);cls.surface=dict(cls.w.surface);cls.discoveries=copy.deepcopy(cls.w.outdoor_exploration['discoveries']);cls.edits,cls.r=add_micro_discoveries(cls.w,cls.m)
 def test_exact_restrained_one_time_native_rewards(self):
  rows=self.m['Entities'][-16:];self.assertEqual({e['ID']for e in rows},set(range(125000,125016)))
  self.assertEqual(sum(e['TreasureData']['LootValue']for e in rows if e['TreasureData']['LootType']==3),200)
  self.assertEqual(sum(e['TreasureData']['LootType']==1 and e['TreasureData']['LootValue']==1800 for e in rows),8)
  for region in CENTERS:
   d=[x for x in self.r['discoveries']if x['region']==region];self.assertEqual(len(d),2);self.assertEqual(len({x['title']for x in d}),2)
  for e in rows:self.assertEqual(e['EntityType'],5);self.assertIsNone(e['NpcData']);self.assertIsNone(e['SparkData'])
 def test_support_three_wide_approaches_and_native_camera(self):
  native=read_database(Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project'),'voxel')
  for r in self.r['discoveries']:
   x,y,z=r['point'];cx,cz=CENTERS[r['region']];self.assertTrue(abs(x-cx)>66 or abs(z-cz)>50)
   self.assertTrue(source_view_clear(self.w,(x,y,z)));self.assertLessEqual(len(r['approach']),27)
   path=r['approach'];dx=path[1][0]-path[0][0];dz=path[1][2]-path[0][2]
   for a,b,c in path:
    for s in(-1,0,1):self.assertTrue(self.w.is_walkable((a-dz*s,b,c+dx*s)),(r['title'],a,b,c,s))
    self.assertTrue(source_view_clear(self.w,(a,b,c)))
   for p in r['props']:
    a,b,c=p['point'];self.assertIn(p['tile'],native);self.assertNotEqual(self.w.voxel(a,b-1,c)&255,0)
 def test_old_content_and_world_unchanged_idempotence(self):
  self.assertEqual(self.m['Entities'][:-16],self.old['Entities'])
  for k,v in self.old.items():
   if k!='Entities':self.assertEqual(self.m[k],v)
  self.assertEqual(self.w.surface,self.surface);self.assertEqual(self.w.outdoor_exploration['discoveries'],self.discoveries)
  self.assertTrue(all(self.w.blocks[p]==v for p,v in self.blocks.items()))
  n=len(self.w.blocks);e,r=add_micro_discoveries(self.w,self.m);self.assertEqual(e,[]);self.assertEqual(r,self.r);self.assertEqual(len(self.w.blocks),n)

if __name__=='__main__':unittest.main()
