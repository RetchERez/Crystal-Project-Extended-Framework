from pathlib import Path
import sys,unittest
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
from seamless_world import SeamlessWorld,CENTERS

class WorldSizeParameterTests(unittest.TestCase):
    def test_expanded_region_stride_and_collision_use_instance_size(self):
        world=SeamlessWorld.__new__(SeamlessWorld)
        world.size=1408;world.regions=bytearray(world.size*world.size)
        x,z=1200,1270;world.regions[x*world.size+z]=7
        world.surface={(x,z):(132,17)};world.blocks={};world.ramps=set()
        self.assertEqual(world.region_at(x,z),tuple(CENTERS)[7])
        self.assertEqual(world.voxel(x,132,z)&255,17)
        self.assertTrue(world.is_walkable((x,133,z)))

    def test_legacy_base_world_stride_stays_1024(self):
        world=SeamlessWorld.__new__(SeamlessWorld);world.regions=bytearray(1024*1024)
        world.regions[720*1024+300]=2
        self.assertEqual(world.region_at(720,300),tuple(CENTERS)[2])

if __name__=='__main__':unittest.main()
