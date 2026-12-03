from pathlib import Path
from collections import defaultdict,deque
import json,pickle,sys,unittest
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))

class InteriorLayouts(unittest.TestCase):
    def test_distinct_layouts_and_every_resident_reachable(self):
        from interior_layouts import arrange_interiors
        w=pickle.loads((ROOT/'work/dungeon_architecture_20261119/world.pkl').read_bytes())
        m=json.loads((ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json').read_text(encoding='utf8'))
        edits,report=arrange_interiors(w,m);self.assertEqual(report['buildings'],88)
        signatures=defaultdict(set)
        for b in w.buildings:
            if b.get('embedded_tree')or b['region']=="Gaia's Spear":continue
            x0,z0,x1,z1=b['bounds'];cx=(x0+x1)//2;cz=(z0+z1)//2;y=b['interior'][1]
            signatures[b['function']].add(tuple(sorted((p[0]-cx,p[2]-cz,w.voxel(*p)&255)for p in b['furniture'])))
            start=tuple(b['door']);seen={start};todo=deque([start])
            while todo:
                x,yy,z=todo.popleft()
                for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
                    p=x+dx,yy,z+dz
                    if x0<=p[0]<=x1 and z0<=p[2]<=z1 and p not in seen and w.is_walkable(p):seen.add(p);todo.append(p)
            self.assertIn(tuple(b['interior']),seen,b['name'])
            for p in b['npc_spots']:self.assertIn(tuple(p),seen,b['name'])
            heads=[p for p in b['furniture']if w.voxel(*p)&255==152]
            for x,yy,z in heads:self.assertEqual(w.voxel(x,yy,z+1)&255,153)
        self.assertGreaterEqual(len(signatures['inn']),8)
        self.assertGreaterEqual(len(signatures['home']),8)
        self.assertGreaterEqual(len(signatures['workshop']),8)
        self.assertEqual(arrange_interiors(w,m)[0],[])

if __name__=='__main__':unittest.main()
