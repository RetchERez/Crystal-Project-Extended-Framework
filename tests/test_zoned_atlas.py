"""Expanded side rooms must appear on the automatic native charts."""
from pathlib import Path
import struct,sys,unittest
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))

class ZonedAtlasTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if not hasattr(cls,'world'):
            from zoned_world import ZonedWorld
            cls.world=ZonedWorld()
        cls.atlas=cls.world.atlas()

    def test_every_deep_floor_and_side_room_is_on_its_chart(self):
        from seamless_world import DUNGEON_BIOMES,INNER_BIOMES
        for expedition in self.world.dungeon_expeditions['expeditions']:
            for biome in (DUNGEON_BIOMES[expedition['region']],INNER_BIOMES[expedition['region']]):
                prefix=f'map/map_biome{biome}'
                _,_,ox,oz,width,depth,_,_,_,_=struct.unpack('<B9i',self.atlas[prefix+'/meta.dat'])
                for x,y,z in expedition['walkable_floor']:
                    xx,zz=x-ox,z-oz
                    self.assertTrue(0<=xx<width and 0<=zz<depth,(expedition['region'],biome,(x,y,z)))
                    data=self.atlas[f'{prefix}/region_{xx//32}_{zz//32}.dat']
                    stride=min(32,depth-(zz//32)*32)
                    index=1+3*((xx%32)*stride+zz%32)
                    self.assertNotEqual(data[index],0,(expedition['region'],biome,(x,y,z)))
                    self.assertGreaterEqual(data[index+1],y)

    def test_exterior_charts_cover_each_regions_coastal_discoveries(self):
        from seamless_world import STYLES,TOWN_BIOMES
        for branch in self.world.mount_exploration['branches']:
            p=branch['reward_point'];region=self.world.region_at(p[0],p[2])
            for biome in (STYLES[region][5],TOWN_BIOMES[region]):
                _,_,ox,oz,width,depth,*_=struct.unpack('<B9i',self.atlas[f'map/map_biome{biome}/meta.dat'])
                self.assertTrue(ox<=p[0]<ox+width and oz<=p[2]<oz+depth)

    def test_surface_chart_selection_keeps_local_towns_and_starter_visible(self):
        from seamless_world import STYLES,TOWN_BIOMES
        charts=[158,183,*TOWN_BIOMES.values(),*[row[5]for row in STYLES.values()]]
        points=[self.world.start,self.world.gaia_design['door']]
        points.extend(row['town']for row in self.world.poi.values())
        points.extend(link['arrival']for link in self.world.world_zones['links'])
        for x,y,z in points:
            selected=None;highest=-1
            for biome in sorted(charts):
                prefix=f'map/map_biome{biome}'
                _,_,ox,oz,width,depth,*_=struct.unpack('<B9i',self.atlas[prefix+'/meta.dat'])
                xx,zz=x-ox,z-oz
                if not(0<=xx<width and 0<=zz<depth):continue
                data=self.atlas[f'{prefix}/region_{xx//32}_{zz//32}.dat']
                stride=min(32,depth-(zz//32)*32);i=1+3*((xx%32)*stride+zz%32)
                if data[i] and data[i+1]>highest:selected,highest=biome,data[i+1]
            self.assertEqual(selected,self.world.biome_at(x,y,z),(x,y,z,selected))

    def test_deep_biomes_cover_native_eight_tile_octants(self):
        for row in self.world.dungeon_expeditions['expeditions']:
            for x,y,z in row['walkable_floor']:
                if y!=105:continue
                sample=((x//8)*8+4,(y//8)*8+4,(z//8)*8+4)
                self.assertEqual(self.world.biome_at(*sample),row['biome_id'],(row['region'],(x,y,z),sample))
        for branch in self.world.mount_exploration['branches']:
            # Check the shore/water layer, not buried rock below a high islet;
            # the stock underground-biome heuristic legitimately covers rock.
            for p in (branch['beach'],):
                self.assertNotIn(self.world.biome_at(p[0],116,p[2]),[r['biome_id']for r in self.world.dungeon_expeditions['expeditions']])

if __name__=='__main__':unittest.main()
