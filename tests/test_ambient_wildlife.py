import copy,io,json,pickle,sys,unittest
from pathlib import Path
from PIL import Image
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from ambient_wildlife import add_ambient_wildlife,SPECIES,INSECTS,PREFIX,insect_sprite
from terrain_art import read_pack


def walk(value):
    if isinstance(value,dict):
        yield value
        for v in value.values():yield from walk(v)
    elif isinstance(value,list):
        for v in value:yield from walk(v)


class AmbientWildlifeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.w=pickle.loads((ROOT/'work/visual_map_polish_20261120/world.pkl').read_bytes())
        cls.m=json.loads((ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json').read_text(encoding='utf8'))
        cls.old=copy.deepcopy(cls.m['Entities']);cls.routes=set(cls.w.routes);cls.blocks=dict(cls.w.blocks)
        cls.r=add_ambient_wildlife(cls.m,cls.w)
        cls.rows=[e for e in cls.m['Entities']if (e.get('NpcData')or{}).get('Key','').startswith(PREFIX)]

    def test_coverage_noninteractive_and_bounded_flee(self):
        self.assertEqual(len(self.rows),40)
        for region in SPECIES:
            rows=[p for p in self.r['placements']if p['region']==region]
            self.assertEqual(sum(p['kind']=='animal'for p in rows),3)
            self.assertEqual({p['species']for p in rows if p['kind']=='insect'},set(INSECTS))
        for e in self.rows:
            n=e['NpcData'];o=n['Outfits'][0];insect=o['TextureKey'].split('/')[-1]in INSECTS.values()
            self.assertEqual(o['PlayerCollision'],0);self.assertEqual(o['NpcCollision'],0)
            self.assertIsNone(e['SparkData']);self.assertIsNone(e['TreasureData'])
            if insect:
                self.assertEqual(n['Pages'],[]);self.assertEqual(o['WanderType'],2)
                self.assertTrue(all(p['Wait']>0 for p in o['WanderRoute']))
            else:
                p=n['Pages'][0];self.assertEqual(p['Context'],1);self.assertEqual(p['TriggerType'],1)
                acts=[v for v in walk(p)if 'ActionType'in v]
                self.assertTrue({62,66,67,12,3,4}<={a['ActionType']for a in acts})
                self.assertTrue({a['ActionType']for a in acts}<={62,66,67,12,3,4})
                for a in acts:
                    if a['ActionType']==12:
                        d=a['Data'];self.assertLessEqual(sum(abs(v)for v in d['Offset'].values()),2)
                        self.assertFalse(d['CollisionFree']);self.assertEqual(d['WaitType'],1)

    def test_safe_habitats_and_existing_world_unchanged(self):
        self.assertEqual(self.w.blocks,self.blocks);self.assertEqual(self.w.routes,self.routes)
        self.assertEqual([e for e in self.m['Entities']if e not in self.rows],self.old)
        for p in self.r['placements']:
            x,y,z=p['point'];r=p['clear_radius']
            for dx in range(-r,r+1):
                for dz in range(-r,r+1):
                    self.assertEqual(self.w.surface[x+dx,z+dz][0],y-1)
                    for dy in range(3):self.assertEqual(self.w.voxel(x+dx,y+dy,z+dz)&255,0)
            if p['kind']=='insect':
                f=p['flower'];self.assertLessEqual((f[0]-x)**2+(f[2]-z)**2,16)
            self.assertFalse(425<=x<560 and 470<=z<585)

    def test_native_directional_assets_and_custom_insects(self):
        _,images=read_pack(Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project/Content/Textures/Actor.dat'))
        for name,key in SPECIES.values():
            im=Image.open(io.BytesIO(images[key]));self.assertEqual(im.width%3,0);self.assertEqual(im.height%4,0)
            for row in range(4):self.assertIsNotNone(im.crop((0,row*im.height//4,im.width,(row+1)*im.height//4)).getbbox())
        for kind,key in INSECTS.items():
            self.assertIn(key,images);im=Image.open(io.BytesIO(insect_sprite(kind)))
            self.assertEqual(im.size,(96,128));self.assertEqual(im.mode,'RGBA')
            self.assertIsNone(im.getpixel((0,0))[3]or None)
        _,candidate=read_pack(ROOT/'work/ambient_wildlife_20261122/Actor.dat')
        self.assertEqual(set(images),set(candidate))
        self.assertEqual({k for k in images if images[k]!=candidate[k]},set(INSECTS.values()))

    def test_idempotence(self):
        before=copy.deepcopy(self.rows)
        self.assertEqual(add_ambient_wildlife(self.m,self.w),self.r)
        self.assertEqual([e for e in self.m['Entities']if (e.get('NpcData')or{}).get('Key','').startswith(PREFIX)],before)

    def test_fish_swim_inside_clear_water_preserving_frozen_wildlife(self):
        from ambient_wildlife import add_ambient_fish
        m={'Entities':copy.deepcopy(self.m['Entities'])};before=copy.deepcopy(m['Entities'])
        r=copy.deepcopy(self.r);add_ambient_fish(m,self.w,r)
        self.assertEqual(m['Entities'][:-12],before)
        self.assertEqual(r['fish'],12)
        self.assertEqual(self.w.blocks,self.blocks)
        for e,p in zip(m['Entities'][-12:],r['placements'][-12:]):
            o=e['NpcData']['Outfits'][0];self.assertEqual(o['MountType'],19)
            self.assertEqual(e['NpcData']['Pages'],[]);self.assertEqual(o['JumpType'],0)
            self.assertLess(o['WanderRadius'],p['clear_radius'])
            self.assertNotIn(o['TextureKey'].split('/')[-1],INSECTS.values())
            x,y,z=p['point']
            for dx in range(-3,4):
                for dz in range(-3,4):
                    self.assertEqual(self.w.voxel(x+dx,y,z+dz)&255,246)
                    self.assertEqual(self.w.voxel(x+dx,y+1,z+dz)&255,0)
        once=copy.deepcopy(m);add_ambient_fish(m,self.w,r);self.assertEqual(once,m)


if __name__=='__main__':unittest.main()
