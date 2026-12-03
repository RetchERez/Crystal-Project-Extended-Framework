from pathlib import Path
import json,pickle,sys,unittest
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))

class NaturalSlopes(unittest.TestCase):
    def test_chart_color_uses_surface_material_for_all_skins(self):
        from natural_slopes import chart_material,QUARTER,HALF,SKINS
        for shapes in (QUARTER,HALF):
            for i,ground in enumerate(SKINS):
                for facing in range(4):self.assertEqual(chart_material(shapes[i//4]|((i%4)<<14)|(facing<<12)),ground)
        self.assertEqual(chart_material(2),2)

    def test_remap_retains_shapes_facings_and_construction(self):
        from natural_slopes import match_slopes,QUARTER,HALF,SKINS
        w=pickle.loads((ROOT/'work/dungeon_architecture_20261119/world.pkl').read_bytes())
        before={p:v for p,v in w.blocks.items()if v&255 in (112,217)}
        edits,report=match_slopes(w)
        self.assertGreater(report['changed_slopes'],100000)
        self.assertGreater(report['grounds']['Grass Green'],1000)
        self.assertGreater(report['grounds']['Sand'],50000)
        for p,v in edits:
            old=before[p];self.assertEqual(v&0x3f00,old&0x3f00)
            self.assertIn(v&255,QUARTER if old&255==217 else HALF)
        for p,old in before.items():
            x,y,z=p
            if (x,z)in w.building_footprint or 435<=x<=550 and 480<=z<=580:self.assertEqual(w.voxel(*p),old)
        self.assertEqual(match_slopes(w)[0],[])

if __name__=='__main__':unittest.main()
