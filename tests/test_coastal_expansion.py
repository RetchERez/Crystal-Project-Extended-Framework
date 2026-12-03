"""Geometry contracts on the frozen, locally authored source world; no game launch."""
import hashlib
import importlib.util
import json
import os
import pathlib
import pickle
import sys
import unittest
from collections import deque

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
CACHE = pathlib.Path(os.environ.get('HOLLOWSTAR_COASTAL_TEST_WORLD', ROOT / 'work/zoned_world_20261119/fresh_world.pkl'))


def geometry_hash(mapping, dimensions):
    digest = hashlib.sha256()
    for point, value in mapping.items():
        x, z = (point[0], point[2]) if dimensions == 3 else point
        if x < 1024 and z < 1024:
            digest.update(repr((point, value)).encode('ascii'))
    return digest.hexdigest()


class CoastalExpansionTests(unittest.TestCase):
    def test_coasts_have_authored_bays_and_unequal_headlands(self):
        from coastal_expansion import _shape, ISLANDS
        masks={region:_shape(center,radii) for name,region,center,radii,axis,labels in ISLANDS}
        byregion={region:(center,radii) for name,region,center,radii,axis,labels in ISLANDS}
        for region,nx,nz in [('Glasswind',-.82,-.30),('Astravale',.80,-.10),('Gloamfen',.43,-.75)]:
            (cx,cz),(rx,rz)=byregion[region]
            self.assertTrue((round(cx+nx*rx),round(cz+nz*rz)) not in masks[region],region+' must contain its authored open bay')

    def test_circuits_are_curved_individual_routes_instead_of_rectangle_copies(self):
        import coastal_expansion as coast
        self.assertTrue(callable(getattr(coast,'_circuit',None)),'Coastal trails require authored curved circuits')
        signatures=set()
        for name,region,center,radii,axis,labels in coast.ISLANDS:
            path,sites=coast._circuit(center,radii,region)
            self.assertEqual(path[0],path[-1])
            directions=[(b[0]-a[0],b[1]-a[1]) for a,b in zip(path,path[1:])]
            self.assertTrue(all(abs(dx)+abs(dz)==1 for dx,dz in directions))
            turns=sum(a!=b for a,b in zip(directions,directions[1:]))
            self.assertGreater(turns,60,name)
            self.assertEqual(len(sites),3)
            signatures.add(tuple((round((x-center[0])/radii[0],2),round((z-center[1])/radii[1],2)) for x,z in sites))
        self.assertEqual(len(signatures),5)

    def expansion(self):
        self.assertIsNotNone(importlib.util.find_spec('coastal_expansion'), 'Coastal expansion implementation is missing')
        from coastal_expansion import expand_coast
        cls = type(self)
        if not hasattr(cls, 'world'):
            with CACHE.open('rb') as stream:
                cls.world = pickle.load(stream)
            w = cls.world
            cls.before = {
                'surface': geometry_hash(w.surface, 2),
                'blocks': geometry_hash(w.blocks, 3),
                'regions': bytes(w.regions),
                'ramps': frozenset(w.ramps),
                'routes': frozenset(w.routes),
                'anchors': pickle.dumps((w.poi, w.anchors, w.quest_points, w.site_points, w.harbors, w.castle, w.fall_cave)),
            }
            cls.report = expand_coast(w)
        return cls.world, cls.report

    def test_core_geometry_regions_routes_and_anchors_are_preserved(self):
        w, report = self.expansion()
        self.assertEqual(w.size, 1408)
        self.assertEqual(len(w.surface), 1408 ** 2)
        self.assertEqual(len(w.regions), 1408 ** 2)
        self.assertEqual(geometry_hash(w.surface, 2), self.before['surface'])
        self.assertEqual(geometry_hash(w.blocks, 3), self.before['blocks'])
        self.assertTrue(self.before['ramps'] <= w.ramps)
        self.assertTrue(self.before['routes'] <= w.routes)
        self.assertEqual(pickle.dumps((w.poi, w.anchors, w.quest_points, w.site_points, w.harbors, w.castle, w.fall_cave)), self.before['anchors'])
        for x in range(1024):
            self.assertEqual(bytes(w.regions[x * 1408:x * 1408 + 1024]), self.before['regions'][x * 1024:(x + 1) * 1024])
        self.assertEqual(report['preservation']['changed_original_columns'], 0)

    def test_meaningful_new_land_and_flat_terrain_budget(self):
        w, report = self.expansion()
        dry = [(p, value) for p, value in w.surface.items() if (p[0] >= 1024 or p[1] >= 1024) and value[1] != 246]
        self.assertGreaterEqual(len(dry), 100000)
        self.assertEqual(len(dry), report['new_dry_land_columns'])
        self.assertLessEqual(sum(v[0] != 132 for p, v in dry) / len(dry), .25)
        self.assertEqual(len(report['islands']), 5)
        for island in report['islands']:
            self.assertLessEqual(island['elevation_ratio'], .25, island['name'])
            a, b, c, d = island['bounds_xz']
            self.assertGreaterEqual(min(a, b, 1407-c, 1407-d), 40)
        for x, z in [(1400, 5), (1025, 1000), (500, 1400)]:
            self.assertEqual(w.surface[x, z], (118, 246))

    def test_broad_landings_and_loops_use_supported_native_steps(self):
        from outdoor_exploration import outdoor_step_allowed, _NONCOLLIDING, _VIEW_RAY
        w, report = self.expansion()
        for island in report['islands']:
            self.assertEqual(len(island['landings']), 2)
            self.assertEqual(len(island['discoveries']), 3)
            for path in [island['loop'], *[row['path'] for row in island['landings']]]:
                self.assertGreater(len(path), 30)
                for a, b in zip(path, path[1:]):
                    self.assertTrue(outdoor_step_allowed(w, tuple(a), tuple(b)), (island['name'], a, b))
                    dx, dz = b[0]-a[0], b[2]-a[2]
                    for side in range(-3, 4):
                        aa = (a[0]-dz*side, w.surface[a[0]-dz*side, a[2]+dx*side][0]+1, a[2]+dx*side)
                        bb = (b[0]-dz*side, w.surface[b[0]-dz*side, b[2]+dx*side][0]+1, b[2]+dx*side)
                        self.assertTrue(outdoor_step_allowed(w, aa, bb), (island['name'], side, aa, bb))
                for x, y, z in path:
                    self.assertTrue(any(all(w.voxel(x+side,y+dy,z+dz)&255 in _NONCOLLIDING for dy,dz in _VIEW_RAY) for side in (0,1)), (island['name'], x,y,z))
            for landing in island['landings']:
                x, y, z = landing['point']
                self.assertEqual(y, 119)
                self.assertEqual(w.surface[x,z], (118,119))
                self.assertEqual(landing['width'], 7)

    def test_each_island_land_and_discovery_are_connected_without_jumps(self):
        from outdoor_exploration import outdoor_step_allowed
        w, report = self.expansion()
        for island in report['islands']:
            a,b,c,d = island['bounds_xz']
            available = {(x,w.surface[x,z][0]+1,z) for x in range(a,c+1) for z in range(b,d+1)
                         if w.surface[x,z][1] != 246 and w.is_walkable((x,w.surface[x,z][0]+1,z))}
            start = tuple(island['landings'][0]['point']);seen={start};todo=deque([start])
            while todo:
                x,y,z=todo.popleft()
                for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
                    xx,zz=x+dx,z+dz
                    if not (a<=xx<=c and b<=zz<=d):continue
                    q=(xx,w.surface[xx,zz][0]+1,zz)
                    if q in available and q not in seen and outdoor_step_allowed(w,(x,y,z),q):seen.add(q);todo.append(q)
            self.assertEqual(len(seen),len(available),(island['name'],len(available-seen)))
            for site in island['discoveries']:
                self.assertIn(tuple(site['point']),seen)
            self.assertIn(tuple(island['landings'][1]['point']),seen)

    def test_native_material_support_and_optional_integration_receipt(self):
        w, report = self.expansion()
        owned = pathlib.Path(r'C:/Program Files (x86)/Steam/steamapps/common/Crystal Project/Content/Database/voxel.dat')
        records = {r['ID']:r for r in json.loads(bytes(v^255 for v in owned.read_bytes()[2:])) if r}
        for (x,y,z),value in w.blocks.items():
            if x<1024 and z<1024:continue
            tile=value&255
            self.assertIn(tile,records)
            self.assertLessEqual((value>>14)&3,records[tile]['MaxVariant'])
            if tile and tile not in (112,):
                self.assertNotEqual(w.voxel(x,y-1,z)&255,0, (x,y,z,tile))
        for island in report['islands']:
            self.assertIn(island['zone_id'],(11,12))
            self.assertLessEqual(len(island['encounter_anchors']),3)
            self.assertLessEqual(len(island['chest_anchors']),3)
            self.assertEqual(w.region_at(*island['center_xz']),island['region'])
            for site in island['discoveries']:
                x,y,z=site['point'];self.assertTrue(w.is_walkable((x,y,z)))
                self.assertLessEqual(min(abs(x-p[0])+abs(z-p[2]) for p in island['loop']),5)
                self.assertEqual(w.voxel(x,y+2,z)&255,0)

    def test_reapplication_is_idempotent(self):
        w, report = self.expansion()
        from coastal_expansion import expand_coast
        state=(len(w.blocks),len(w.surface),len(w.routes),len(w.ramps),bytes(w.regions),json.dumps(report,sort_keys=True))
        self.assertIs(expand_coast(w),report)
        self.assertEqual(state,(len(w.blocks),len(w.surface),len(w.routes),len(w.ramps),bytes(w.regions),json.dumps(report,sort_keys=True)))


if __name__ == '__main__':
    unittest.main()
