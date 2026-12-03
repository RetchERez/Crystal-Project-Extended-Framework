import sys,unittest,io,zipfile,struct
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
import surface_composition as s

class World:
    def __init__(self):
        self.surface={(x,z):(132,17)for x in range(80)for z in range(80)}
        for (x,z)in self.surface:
            dx,dz=x-40,z-40
            if (dx/19)**2+(dz/17)**2<1 and(dx*3+dz*7)%11<8:self.surface[x,z]=(132,21)
        self.routes={(40,z)for z in range(20,60)};self.ramps={(26,133,30)};self.building_footprint={(27,27)};self.blocks={(28,132,28):0x000f0015,(29,133,29):0x000f0004}
        self.outdoor_exploration={'discoveries':[dict(id=0,region='Thornwake',name='Fixture',point=(40,133,40))]}
    def voxel(self,x,y,z):return self.blocks.get((x,y,z),0x000f0000|self.surface[x,z][1]if y==132 else 0x000f0000)

class SurfaceCompositionTests(unittest.TestCase):
    def test_plan_is_pure_deterministic_and_low_byte_only(self):
        w=World();before=w.surface.copy();changes,_,_=s.plan(w)
        self.assertEqual(changes,s.plan(w)[0]);self.assertEqual(w.surface,before);self.assertGreater(len(changes),150)
        for p,(a,b)in changes.items():self.assertEqual(a&~255,b&~255);self.assertEqual(p[1],132)
    def test_route_paint_is_continuous_with_geometry_and_blocks_preserved(self):
        w=World();changes,_,_=s.plan(w)
        for x,y,z in changes:
            self.assertNotIn((x,z),w.building_footprint);self.assertNotIn((x,y,z),w.blocks)
            if any((x+dx,z+dz)in w.routes for dx in range(-2,3)for dz in range(-2,3)):self.assertEqual(changes[x,y,z][1]&255,21)
        self.assertNotIn((29,132,29),changes)
        self.assertEqual(changes.get((40,132,40),(0,w.voxel(40,132,40)))[1]&255,21)
        self.assertTrue(any(x==40 and(a&255)==17 and(b&255)==21 for(x,y,z),(a,b)in changes.items()))
    def test_organic_field_has_clear_center_and_few_islands(self):
        cells={(x,z)for x in range(-18,19)for z in range(-18,14)if s.apron_paint(x,z,0)}
        self.assertIn((0,0),cells);seen=set();components=[]
        for start in cells:
            if start in seen:continue
            todo=[start];component=set()
            while todo:
                p=todo.pop()
                if p in component:continue
                component.add(p);seen.add(p);x,z=p
                todo.extend(q for q in ((x-1,z),(x+1,z),(x,z-1),(x,z+1))if q in cells and q not in component)
            components.append(component)
        self.assertEqual(len(components),1)
    def test_bushy_geometry_is_not_converted_to_solid(self):
        w=World();w.outdoor_exploration['discoveries'][0]['region']='Emberfall';w.surface={p:(h,36 if t==21 else 34)for p,(h,t)in w.surface.items()}
        self.assertEqual(s.plan(w)[0],{})
    def test_map_updates_only_matching_visible_material(self):
        stream=io.BytesIO();raw=bytearray((2,))+bytearray([17,133,0]*16);raw[1+3*(2*4+2)+1]=140
        with zipfile.ZipFile(stream,'w')as z:
            z.writestr('hollowstar.dat',b'fixture');z.writestr('map/map_world/meta.dat',struct.pack('<B9i',2,-1,0,0,4,4,32,32,1,1));z.writestr('map/map_world/region_0_0.dat',raw)
        native=type('Native',(),{'name':'hollowstar.dat','zip':zipfile.ZipFile(io.BytesIO(stream.getvalue()))})()
        out,count=s.patch_maps(native,{(1,132,1):(0xf0011,0xf0015),(2,132,2):(0xf0011,0xf0015)})
        self.assertEqual(count,1);result=out['map/map_world/region_0_0.dat'];self.assertEqual(result[1+3*5],21);self.assertEqual(result[1+3*10],17)

if __name__=='__main__':unittest.main()
