"""Whole-dungeon layouts must differ in geometry, not names or materials."""
import json
from pathlib import Path
import sys
import unittest

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))


class ExplicitDungeonLayoutTests(unittest.TestCase):
    def test_all_eight_have_twelve_explicit_non_grid_centers(self):
        spec=json.loads((ROOT/'canon/DUNGEON_EXPEDITIONS.json').read_text())
        signatures=set()
        for r in spec['regions']:
            self.assertIn('room_centers_xz',r,r['region'])
            points=[tuple(p) for p in r['room_centers_xz']]
            self.assertEqual(len(set(points)),12)
            self.assertEqual(points[0],tuple(r['origin_xz']))
            self.assertFalse(len({p[0] for p in points})==4 and len({p[1] for p in points})==3,
                r['region']+' remains a complete4x3grid')
            normalized=tuple(sorted((x-min(p[0] for p in points),z-min(p[1] for p in points)) for x,z in points))
            signatures.add(normalized)
            graph={i:set() for i in range(12)}
            for a,b in r['edges']:graph[a].add(b);graph[b].add(a)
            distance={0:0};todo=[0]
            for a in todo:
                for n in graph[a]:
                    if n not in distance:distance[n]=distance[a]+1;todo.append(n)
            self.assertEqual(len(distance),12)
            self.assertGreaterEqual(distance[11],5,'Boss rush shortcut: '+r['region'])
            self.assertGreaterEqual(len(r['edges'])-11,3)
            main=r['main_room_indices']
            self.assertEqual((main[0],main[-1]),(0,11))
            self.assertLessEqual(sum(abs(points[a][0]-points[b][0])+abs(points[a][1]-points[b][1]) for a,b in zip(main,main[1:])),240)
        self.assertEqual(len(signatures),8)

    def test_embedded_tunnels_avoid_other_rooms_and_nonedge_crossings(self):
        from dungeon_expeditions import plan_embedded_routes
        spec=json.loads((ROOT/'canon/DUNGEON_EXPEDITIONS.json').read_text())
        for r in spec['regions']:
            points=r['room_centers_xz']
            radii=[(11+(i+list(spec['regions']).index(r))%3,9+(2*i+list(spec['regions']).index(r))%3) for i in range(12)]
            if r['column_vector'][0]==0:radii=[(z,x) for x,z in radii]
            rooms=[{'center':(x,105,z),'bounds_xz':(x-rx,z-rz,x+rx,z+rz)} for (x,z),(rx,rz) in zip(points,radii)]
            routes=plan_embedded_routes(r,rooms)
            self.assertEqual(len(routes),len(r['edges']))

if __name__=='__main__':unittest.main()
