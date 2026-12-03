import importlib.util,sys,unittest
from pathlib import Path
from types import SimpleNamespace
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))

class EnvironmentDetailsTests(unittest.TestCase):
    def test_distinct_regional_planting_stays_off_trails_and_preserves_geometry(self):
        self.assertIsNotNone(importlib.util.find_spec('environment_details'),'Regional detail pass is missing')
        from environment_details import add_environment_details
        from seamless_world import word
        w=SimpleNamespace(size=100,blocks={(25,133,25):word(49)},surface={(x,z):(132,17) for x in range(100) for z in range(100)},
            routes={(x,30) for x in range(100)},building_footprint=set(),ramps=set(),
            outdoor_exploration={'discoveries':[dict(region='Thornwake',point=[25,133,30],reward_point=[28,133,30])]},jump_sections={'courses':[]})
        w.voxel=lambda x,y,z:w.blocks.get((x,y,z),word(17) if y==132 else word(0))
        before=dict(w.blocks);result=add_environment_details(w)
        self.assertGreaterEqual(len(result['placements']),6)
        self.assertTrue(any(p['tile']==81 for p in result['placements']))
        self.assertTrue(all(w.blocks[p]==v for p,v in before.items()))
        for p in result['placements']:
            self.assertGreater(abs(p['point'][2]-30),2)
            self.assertNotEqual(tuple(p['point']), (25,133,25))
            self.assertEqual(w.voxel(p['point'][0],132,p['point'][2])&255,17)
        self.assertIs(add_environment_details(w),result)

if __name__=='__main__':unittest.main()
