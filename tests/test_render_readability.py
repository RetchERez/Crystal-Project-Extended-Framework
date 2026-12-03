from pathlib import Path
import copy,json,sys,unittest
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))

class ReadabilityTests(unittest.TestCase):
    def test_readability_changes_only_three_biome_color_fields(self):
        from render_readability import improve_lighting
        mod=json.loads((ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json').read_text(encoding='utf8'))
        before=copy.deepcopy(mod);report=improve_lighting(mod)
        self.assertEqual(set(report),{153,158,159})
        for b,old in zip(mod['Biomes'],before['Biomes']):
            if b['ID']in report:
                self.assertGreaterEqual(min(b[k]for k in ('WorldR','WorldG','WorldB')),9)
                for k in ('WorldR','WorldG','WorldB'):old[k]=b[k]
            self.assertEqual(b,old)
        self.assertEqual(mod,before)

    def test_canopy_lights_are_supported_and_clear_of_routes_and_npcs(self):
        import pickle
        from render_readability import add_canopy_lights
        w=pickle.loads((ROOT/'work/dungeon_architecture_20261119/world.pkl').read_bytes())
        mod=json.loads((ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json').read_text(encoding='utf8'))
        changes=add_canopy_lights(w,mod)
        self.assertEqual(len(changes),4)
        for (x,y,z),value in changes:
            self.assertNotIn((x,z),w.routes);self.assertTrue(w.voxel(x,y-1,z)&255)
            self.assertTrue(all(abs(e['Coord']['X']-x)>4 or abs(e['Coord']['Z']-z)>4 or abs(e['Coord']['Y']-y)>=5 for e in mod['Entities']))
        self.assertEqual(add_canopy_lights(w,mod),[])

if __name__=='__main__':unittest.main()
