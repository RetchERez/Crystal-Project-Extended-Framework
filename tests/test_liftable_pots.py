import copy,hashlib,io,json,pickle,subprocess,sys,unittest
from pathlib import Path
from PIL import Image
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from liftable_pots import add_liftable_pots,COIN_TEXTURE,HEART_TEXTURE
from terrain_art import read_pack
from world_secrets import source_view_clear

class LiftablePotsTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  cls.w=pickle.loads((ROOT/'work/visual_map_polish_20261120/world.pkl').read_bytes());cls.m=json.loads((ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json').read_text(encoding='utf8'));cls.old=copy.deepcopy(cls.m);cls.blocks=dict(cls.w.blocks);cls.edits,cls.r=add_liftable_pots(cls.w,cls.m)
 def test_sixteen_safe_pots_preserve_original_world_and_content(self):
  self.assertEqual(self.edits,[]);self.assertEqual(self.w.blocks,self.blocks);self.assertEqual(self.m['Entities'][:-16],self.old['Entities'])
  self.assertEqual({r['entity_id']for r in self.r['placements']},set(range(126000,126016)))
  self.assertEqual(len({r['region']for r in self.r['placements']}),8)
  for r,e in zip(self.r['placements'],self.m['Entities'][-16:]):
   x,y,z=r['point'];self.assertTrue(source_view_clear(self.w,(x,y,z)))
   for dx in range(-2,3):
    for dz in range(-2,3):self.assertTrue(self.w.is_walkable((x+dx,y,z+dz)))
   o=e['NpcData']['Outfits'];self.assertEqual(o[0]['VoxelID'],158);self.assertIsNone(o[0]['TextureKey']);self.assertEqual({v['TextureKey']for v in o[1:]},{COIN_TEXTURE,HEART_TEXTURE})
   self.assertTrue(o[1]['AutoStep']);self.assertFalse(o[2]['AutoStep'])
   self.assertEqual(e['NpcData']['Pages'][0]['Actions'],[{'ActionType':78,'Data':{'Value':'HS_LiftPot'}}])
  n=len(self.m['Entities']);edits,r=add_liftable_pots(self.w,self.m);self.assertEqual(edits,[]);self.assertEqual(len(self.m['Entities']),n)
 def test_native_icon_asset_append_keeps_every_prior_texture(self):
  _,old=read_pack(ROOT/'work/ambient_wildlife_20261122/Actor.dat');_,new=read_pack(ROOT/'work/liftable_pots_20261122/Actor.dat')
  self.assertTrue(all(new[k]==v for k,v in old.items()))
  self.assertEqual(set(new)-set(old),{'HS_LiftPotCoin','HS_LiftPotHeart'})
  for key in ('HS_LiftPotCoin','HS_LiftPotHeart'):
   im=Image.open(io.BytesIO(new[key]));self.assertEqual(im.size,(96,128));self.assertEqual(im.mode,'RGBA');self.assertIsNotNone(im.getbbox())
   frames=[im.crop((n*32,0,(n+1)*32,32))for n in range(3)]
   for n,frame in enumerate(frames):
    box=frame.getbbox();self.assertIsNotNone(box)
    self.assertEqual((box[2]-box[0],box[3]-box[1]),((3 if n==1 else 9),10)if key.endswith('Coin')else(8,8))
   if key.endswith('Coin'):
    self.assertNotEqual(frames[0].tobytes(),frames[1].tobytes())
    pixels=list(frames[0].getdata());self.assertTrue(any(r>180 and g>140 and b<170 and a for r,g,b,a in pixels))
    self.assertTrue(any(r>220 and g>210 and a for r,g,b,a in pixels))
   else:self.assertEqual(frames[0].tobytes(),frames[1].tobytes())
 def test_actual_native_carry_throw_drop_reset_and_persistence(self):
  work=ROOT/'work/liftable_pots_20261122';qa=work/'python_test_QA.json';qa.write_bytes((work/'QA.json').read_bytes())
  result=subprocess.run(['dotnet',str(work/'native/bin/Release/net6.0/NativePotsCheck.dll'),str(work/'engine.exe'),str(work/'HollowStar.LiftablePots.dll'),str(qa),str(work)],capture_output=True,text=True)
  self.assertEqual(result.returncode,0,result.stdout+result.stderr);r=json.loads(qa.read_text());self.assertTrue(r['native_verified']);self.assertEqual(r['native_cpu']['errors'],0);self.assertEqual(r['native_cpu']['cardinal_random_cases'],12)
  native=r['native_cpu'];self.assertEqual(native['shatter_particles'],6);self.assertEqual(native['shatter_lifetime_frames'],40);self.assertTrue(native['ordinary_brown_particle_control_unchanged']);self.assertTrue(native['actual_native_particle_cleanup']);self.assertTrue(native['disposed_particle_engine_safe']);self.assertEqual(native['native_mesh_scale_cases'],61)

if __name__=='__main__':unittest.main()
