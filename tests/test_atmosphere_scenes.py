import copy,json,pickle,sys,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from atmosphere_scenes import add_atmosphere_scenes,SCENES
from campaign_data import read_database
from seamless_world import CENTERS

class AtmosphereScenesTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  cls.w=pickle.loads((ROOT/'work/dungeon_architecture_20261119/world.pkl').read_bytes());cls.m=json.loads((ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json').read_text(encoding='utf8'));cls.old=copy.deepcopy(cls.m);cls.blocks=dict(cls.w.blocks);cls.routes=set(cls.w.routes);cls.ramps=set(cls.w.ramps)
  cls.edits,cls.r=add_atmosphere_scenes(cls.w,cls.m)
 def test_eight_supported_nonhuman_stories_without_gameplay_actions(self):
  native=read_database(Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project'),'voxel')
  self.assertEqual(self.r['scene_count'],8);self.assertEqual({s['region']for s in self.r['scenes']},set(CENTERS))
  rows=self.m['Entities'][-8:];self.assertEqual({e['ID']for e in rows},set(range(124000,124008)))
  for e,s in zip(rows,self.r['scenes']):
   n=e['NpcData'];o=n['Outfits'][0];self.assertIsNone(o['TextureKey']);self.assertIn(o['VoxelID'],native);self.assertEqual(o['PlayerCollision'],0);self.assertEqual(o['WanderType'],0)
   self.assertEqual(n['Pages'][0]['TriggerType'],0);self.assertEqual(len(n['Pages'][0]['Actions']),1);self.assertEqual(n['Pages'][0]['Actions'][0]['ActionType'],1)
   self.assertIsNone(e['SparkData']);self.assertIsNone(e['TreasureData']);x,y,z=s['point']
   for dx in range(-2,3):
    for dz in range(-2,3):self.assertTrue(self.w.is_walkable((x+dx,y,z+dz)))
   self.assertEqual(len(s['props']),2)
   for p in s['props']:
    a,b,c=p['point'];self.assertIn(p['tile'],native);self.assertNotEqual(self.w.voxel(a,b-1,c)&255,0);self.assertEqual(self.w.voxel(a,b,c)&255,p['tile'])
 def test_original_world_actors_troops_and_paths_preserved(self):
  self.assertEqual(self.m['Entities'][:-8],self.old['Entities'])
  for k,v in self.old.items():
   if k!='Entities':self.assertEqual(self.m[k],v)
  self.assertEqual(self.w.routes,self.routes);self.assertEqual(self.w.ramps,self.ramps)
  self.assertTrue(all(self.w.blocks[p]==v for p,v in self.blocks.items()))
  for p,v in self.edits:self.assertNotIn(p,self.blocks)
 def test_idempotent_and_deterministic_receipt(self):
  n=len(self.w.blocks);m=len(self.m['Entities']);edits,r=add_atmosphere_scenes(self.w,self.m)
  self.assertEqual(edits,[]);self.assertEqual(r,self.r);self.assertEqual(len(self.w.blocks),n);self.assertEqual(len(self.m['Entities']),m)

if __name__=='__main__':unittest.main()
