import importlib.util
import pathlib
import sys
import unittest
from collections import deque

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010' / 'tools'))

class SeamlessGeometryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.module = None
        if importlib.util.find_spec('seamless_world'):
            import seamless_world
            cls.module = seamless_world
            cls.world = seamless_world.SeamlessWorld()

    def test_continuous_native_landscape_exists(self):
        self.assertIsNotNone(self.module, 'A native SeamlessWorld builder must replace the travel layer')
        self.assertGreaterEqual(self.world.size, 1024)
        self.assertEqual(len(self.world.surface), self.world.size ** 2)

    def test_ten_real_furnished_houses_per_region(self):
        self.assertIsNotNone(self.module, 'The furnished building builder is missing')
        for name in self.module.CENTERS:
            houses = [b for b in self.world.buildings if b['region'] == name]
            self.assertEqual([b['index'] for b in houses], list(range(10)))
            for house in houses:
                self.assertTrue(self.world.is_walkable(house['door']), house)
                self.assertTrue(self.world.is_walkable(house['interior']), house)
                ids = {self.world.voxel(*p) & 255 for p in house['furniture']}
                self.assertTrue({156, 150} <= ids)
                self.assertTrue(all(self.world.voxel(*p) & 0x300 == 0x300 for p in house['roof']))
                x,y,z=house['interior']
                ceiling=self.world.voxel(x,self.module.FLOOR+5,z)
                self.assertEqual(ceiling&255,119,'Native indoor scan requires a solid ceiling')
                self.assertEqual(ceiling&0x300,0x300)

    def test_physical_routes_reach_towns_and_subterranean_encounters(self):
        self.assertIsNotNone(self.module, 'Native navigation graph is missing')
        seen = self.world.reachable(self.world.start)
        for name, points in self.world.poi.items():
            for key in ('town', 'dungeon_gate', 'outer_boss', 'inner_gate', 'inner_arrival', 'inner_boss', 'inner_treasure', 'inner_exit'):
                self.assertTrue(points[key] in seen, (name, key, points[key]))
            self.assertLess(points['inner_boss'][1], points['town'][1] - 10)
            for p in points['inner_enemies']:
                self.assertTrue(p in seen, p)
        for house in self.world.buildings:
            self.assertTrue(house['interior'] in seen, house['name'])
        for name,points in self.world.quest_points.items():
            self.assertTrue(points['site'] in seen, ('quest cave',name,points['site']))
            self.assertLess(points['site'][1], self.module.FLOOR-5)
        for key in ('entrance','arrival','boss','exit','cache','gate'):
            self.assertTrue(self.world.castle[key] in seen, ('castle',key))

    def test_outdoor_relief_is_between_twenty_and_twentyfive_percent(self):
        self.assertIsNotNone(self.module, 'Authored outdoor relief is missing')
        terrain = [height for point, (height, tile) in self.world.surface.items() if tile != 246 and point not in self.world.building_footprint]
        ratio = sum(height != self.module.FLOOR for height in terrain) / len(terrain)
        self.assertGreaterEqual(ratio, .20)
        self.assertLessEqual(ratio, .25)

    def test_dungeon_arch_is_three_wide_and_three_high(self):
        self.assertIsNotNone(self.module, 'Native gate architecture is missing')
        for name, points in self.world.poi.items():
            x,y,z=points['inner_gate']
            for dz in (-1,0,1):
                self.assertTrue(all(self.world.voxel(x,y+h,z+dz)&255==0 for h in range(3)),name)
                self.assertNotEqual(self.world.voxel(x,y+3,z+dz)&255,0,name)
            self.assertTrue(all(self.world.voxel(x,y,z+dz)&255 for dz in (-2,2)), name)

    def test_native_sparse_chunk_roundtrip_and_map_height(self):
        self.assertIsNotNone(self.module, 'Native chunk encoder is missing')
        import io, zipfile, struct
        p=self.world.buildings[0]['door']; cx,cz=p[0]//16,p[2]//16
        with zipfile.ZipFile(io.BytesIO(self.world.chunk(cx,cz))) as archive:
            self.assertTrue(all(int(n[1:-4]) >= 6 for n in archive.namelist()))
            data=archive.read(f'y{p[1]//16}.dat')
            index=((p[0]%16)*16+p[1]%16)*16+p[2]%16
            self.assertEqual(struct.unpack_from('<I',data,13+index*4)[0],self.world.voxel(*p))
        atlas=self.world.atlas()
        meta=struct.unpack('<B9i',atlas['map/map_world/meta.dat'])
        self.assertEqual(meta[4:6],(1024,1024))
        rx,ry,rz=max(self.world.buildings[0]['roof'],key=lambda p:p[1])
        data=atlas[f'map/map_world/region_{rx//32}_{rz//32}.dat']
        offset=1+3*((rx%32)*32+rz%32)
        self.assertEqual(tuple(data[offset:offset+2]),(self.world.voxel(rx,ry,rz)&255,ry+1))

    def test_real_forests_and_accessible_harbors(self):
        self.assertIsNotNone(self.module, 'Native vegetation and harbors are missing')
        trees=getattr(self.world,'trees',[])
        self.assertGreaterEqual(sum(t['region']=='Thornwake' for t in trees),200)
        for tree in trees:
            x,y,z=tree['base']
            self.assertTrue(all((self.world.voxel(x,h,z)&255)==49 for h in range(y,y+tree['height'])),tree)
            self.assertNotEqual(self.world.voxel(x,y-1,z)&255,0,tree)
            self.assertGreaterEqual(tree['crown_cells'],20)
        harbors=getattr(self.world,'harbors',[])
        self.assertEqual(len(harbors),2)
        seen=self.world.reachable(self.world.start)
        for harbor in harbors:
            self.assertTrue(harbor['land'] in seen,harbor)
            self.assertTrue(harbor['npc'] in seen,harbor)
            self.assertEqual(harbor['water'][1],119)
            x,y,z=harbor['water']
            self.assertEqual(self.world.voxel(x,y-1,z)&255,246)
        self.assertEqual(len(self.world.owl_roosts),2)

    def test_rivers_pass_beneath_physical_bridge_decks(self):
        self.assertIsNotNone(self.module, 'Native river crossings are missing')
        cells=getattr(self.world,'bridge_cells',set())
        self.assertGreater(len(cells),20)
        x,z=next(p for p in cells if not (p[0]%8==0 and p[1]%8==0))
        self.assertEqual(self.world.voxel(x,self.module.FLOOR,z)&255,119)
        self.assertEqual(self.world.voxel(x,self.module.FLOOR-1,z)&255,0)
        self.assertEqual(self.world.voxel(x,self.world.bridge_water[x,z],z)&255,246)

    def test_cinder_pier_does_not_sever_the_marked_dungeon_approach(self):
        from seamless_world import line
        route=[(493,955),(493,941),(507,941),(507,955)]
        for start,end in zip(route,route[1:]):
            for x,z in line(start,end):
                self.assertIn((x,z),self.world.routes,('Missing marked pier bypass',x,z))
                self.assertTrue(self.world.is_walkable((x,133,z)))

    def test_eight_additional_sites_have_walkable_objectives(self):
        self.assertIsNotNone(self.module, 'Additional authored sites are missing')
        sites=getattr(self.world,'extra_sites',[])
        self.assertEqual(len(sites),8)
        self.assertEqual(sum(s['kind']=='tower' for s in sites),4)
        seen=self.world.reachable(self.world.start)
        for site in sites:
            for key in ('entrance','objective','cache'):
                self.assertTrue(site[key] in seen,(site['name'],key,site[key]))
            if site['kind']=='tower':
                self.assertGreaterEqual(site['objective'][1]-site['entrance'][1],16)

    def test_pitched_roofs_have_sealed_gable_ends(self):
        self.assertIsNotNone(self.module, 'Gable architecture is missing')
        for house in self.world.buildings:
            if house.get('embedded_tree'):
                for p in house['roof']:
                    self.assertIn(self.world.voxel(*p)&255,(119,143))
                    self.assertEqual(self.world.voxel(*p)&0x300,0x300)
                continue
            xmin,zmin,xmax,zmax=house['bounds']
            cx=(xmin+xmax)//2; radius=(xmax-xmin)//2
            wall=self.module.STYLES.get(house['region'],self.module.STYLES['Thornwake'])[2]
            for x in range(xmin,xmax+1):
                roof_y=self.module.FLOOR+6+(radius-abs(x-cx))//2
                for z in (zmin,zmax):
                    for y in range(self.module.FLOOR+6,roof_y):
                        value=self.world.voxel(x,y,z)
                        self.assertEqual(value&255,wall,(house['name'],x,y,z))
                        self.assertEqual(value&0x300,0x300)

    def test_building_function_changes_real_furnishings(self):
        self.assertIsNotNone(self.module, 'Functional furnishing is missing')
        functions={b.get('function','home') for b in self.world.buildings}
        self.assertTrue({'shop','inn','clinic','school','workshop','shrine'}<=functions)
        for house in self.world.buildings:
            tiles=[self.world.voxel(*p)&255 for p in house['furniture']]
            function=house['function']
            if function in ('inn','clinic'):
                self.assertGreaterEqual(tiles.count(152),2,house['name'])
                self.assertEqual(tiles.count(152),tiles.count(153))
            if function=='shop':
                self.assertNotIn(152,tiles,house['name'])
                self.assertGreaterEqual(tiles.count(156),3)
            if function in ('school','office'):
                self.assertIn(151,tiles)
                self.assertGreaterEqual(tiles.count(156),2)
            if function=='workshop':
                self.assertTrue({194,150,156}<=set(tiles))
                self.assertNotIn(152,tiles)
            if function=='shrine':
                self.assertGreaterEqual(tiles.count(201)+tiles.count(215),2)
            for p in house['npc_spots']:
                self.assertTrue(self.world.is_walkable(p),(house['name'],p))

    def test_regional_dungeon_floor_families_are_distinct(self):
        self.assertIsNotNone(self.module, 'Regional dungeon material identity is missing')
        expected={'Thornwake':29,'Glasswind':24,'Astravale':28,'Bellsunder':143,
                  'Sunchasm':126,'Emberfall':34,'Gloamfen':119,'Duskwater':122}
        self.assertEqual(len(set(expected.values())),8)
        biomes=set()
        for region,tile in expected.items():
            points=self.world.poi[region]
            for point in (points['outer_boss'],points['inner_boss'],points['inner_treasure'],self.world.quest_points[region]['site']):
                x,y,z=point
                self.assertEqual(self.world.voxel(x,y-1,z)&255,tile,(region,point))
                self.assertTrue(self.world.is_walkable(point))
            biomes.add(self.world.biome_at(*points['inner_boss']))
        self.assertEqual(len(biomes),8)
        x,y,z=self.world.castle['boss']
        self.assertEqual(self.world.voxel(x,y-1,z)&255,122)

    def test_underground_charts_sample_boss_floors_and_include_all_encounters(self):
        self.assertIsNotNone(self.module, 'Native dungeon charts are missing')
        import struct
        charts=self.world.atlas()
        def pixel(biome,point):
            x,y,z=point
            prefix=f'map/map_biome{biome}'
            version,actual,x0,z0,width,depth,tw,td,nx,nz=struct.unpack('<B9i',charts[prefix+'/meta.dat'])
            self.assertEqual((version,actual,tw,td),(2,biome,32,32))
            self.assertTrue(x0<=x<x0+width and z0<=z<z0+depth,(biome,point,(x0,z0,width,depth)))
            rx,rz=(x-x0)//32,(z-z0)//32
            local_width=min(32,width-rx*32);local_depth=min(32,depth-rz*32)
            self.assertEqual(len(charts[f'{prefix}/region_{rx}_{rz}.dat']),1+3*local_width*local_depth)
            index=1+3*(((x-x0)%32)*local_depth+(z-z0)%32)
            return tuple(charts[f'{prefix}/region_{rx}_{rz}.dat'][index:index+3])
        for region,points in self.world.poi.items():
            outer=pixel(self.module.DUNGEON_BIOMES[region],points['outer_boss'])
            inner=pixel(self.module.INNER_BIOMES[region],points['inner_boss'])
            self.assertEqual(outer[:2],(self.module.DUNGEON_FLOORS[region],points['outer_boss'][1]))
            self.assertEqual(inner[:2],(self.module.DUNGEON_FLOORS[region],points['inner_boss'][1]))
            self.assertNotEqual(inner[1],self.world.surface[points['inner_boss'][0],points['inner_boss'][2]][0]+1)
            biome=self.module.INNER_BIOMES[region]
            meta=struct.unpack('<B9i',charts[f'map/map_biome{biome}/meta.dat'])
            self.assertEqual(pixel(biome,(meta[2],0,meta[3])),(0,0,0))
            for key in ('dungeon_gate','outer_boss','inner_gate','inner_arrival','inner_boss','inner_treasure','inner_exit'):
                pixel(self.module.INNER_BIOMES[region],points[key])
        self.assertEqual(pixel(184,self.world.castle['boss'])[:2],(122,self.world.castle['boss'][1]))

    def test_gaia_sanctuary_preserves_actor_slots_and_inn(self):
        self.assertIsNotNone(self.module, 'Sanctuary geometry is missing')
        design=getattr(self.world,'gaia_design',None)
        self.assertIsNotNone(design, 'Gaia needs an inhabited giant-tree sanctuary')
        houses=[b for b in self.world.buildings if b['region']=="Gaia's Spear"]
        anchors=[((480,141,523),(480,141,520)),((495,141,523),(495,141,520)),
                 ((495,141,539),(495,141,536)),((480,141,539),(480,141,536))]
        for house,(door,interior) in zip(houses,anchors):
            self.assertEqual(house['door'],door)
            self.assertEqual(house['interior'],interior)
            self.assertTrue(house['embedded_tree'])
            x,y,z=interior
            slots=house['npc_spots']+[(x-2+person%4,y,z-2+person//4) for person in range(3,9)]
            for point in slots:
                self.assertTrue(self.world.is_walkable(point),(house['name'],point))
        self.assertEqual(houses[3]['function'],'inn')
        self.assertGreaterEqual(sum((self.world.voxel(*p)&255)==152 for p in houses[3]['furniture']),3)
        x,y,z=design['tree_base']
        self.assertGreaterEqual(design['tree_height'],12)
        self.assertTrue(all((self.world.voxel(x,h,z)&255)==49 for h in range(y,y+12)))
        self.assertEqual([f['floor_y'] for f in design['floors']],[124,132,140,148,156,164])
        self.assertEqual(len(design['companion_rooms']),24)
        self.assertEqual(design['door'],(487,133,545))
        seen=self.world.reachable(self.world.start)
        for point in design['walk_targets']:
            self.assertTrue(tuple(point) in seen,point)
        for house in houses:
            for point in house['npc_spots']:
                self.assertTrue(point in seen,point)

    def test_export_guard_rejects_input_overwrite_before_writing(self):
        self.assertIsNotNone(self.module, 'Guarded native exporter is missing')
        with self.assertRaisesRegex(ValueError, 'overwrite'):
            self.module.build_world(ROOT / 'READ_FIRST.txt', ROOT / 'READ_FIRST.txt', ROOT / 'work')

if __name__ == '__main__':
    unittest.main()
