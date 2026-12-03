import hashlib,json,pickle,sys,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))


class VisualMapPolishTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from visual_map_polish import apply_visual_polish
        cls.world=pickle.loads((ROOT/'work/dungeon_architecture_20261119/world.pkl').read_bytes())
        cls.mod=json.loads((ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json').read_text(encoding='utf8'))
        cls.routes=set(cls.world.routes);cls.ramps=set(cls.world.ramps)
        cls.route_clear={(x,cls.world.surface[x,z][0]+1,z):cls.world.is_walkable((x,cls.world.surface[x,z][0]+1,z))for x,z in cls.world.routes}
        cls.actor_clear={tuple(e['Coord'][k]for k in ('X','Y','Z')):cls.world.is_walkable(tuple(e['Coord'][k]for k in ('X','Y','Z')))for e in cls.mod['Entities']}
        cls.old_heights={p:h for p,(h,t)in cls.world.surface.items()}
        cls.report=apply_visual_polish(cls.world,cls.mod)
        cls.apply=staticmethod(apply_visual_polish)

    def test_all_regions_and_buildings_receive_coherent_detail(self):
        r=self.report
        self.assertEqual(len(r['regions']),8)
        self.assertGreaterEqual(r['new_trees'],800)
        self.assertGreaterEqual(r['plant_clusters'],1000)
        self.assertEqual(r['buildings_polished'],88)
        self.assertGreaterEqual(r['frontage_plants'],100)
        self.assertGreaterEqual(r['covered_entries'],12)
        self.assertEqual(r['dungeon_rooms_polished'],96)
        self.assertEqual(r['gaia_floors_polished'],6)

    def test_routes_stairs_actor_positions_and_combat_cores_stay_open(self):
        w=self.world
        self.assertEqual(self.routes,w.routes);self.assertEqual(self.ramps,w.ramps)
        for p,valid in self.route_clear.items():
            if valid:self.assertTrue(w.is_walkable(p),('route',p))
        for p,valid in self.actor_clear.items():
            if valid:self.assertTrue(w.is_walkable(p),p)
        for e in w.dungeon_expeditions['expeditions']:
            for p in e['walkable_floor']:self.assertTrue(w.is_walkable(tuple(p)),(e['region'],p))
        g=json.loads((ROOT/'work/dungeon_architecture_20261119/Geometry/seamless_geometry.json').read_text())
        for region,row in g['independent_region_paths'].items():
            for label in ('main','secondary'):
                for p in row[label]:self.assertTrue(w.is_walkable(tuple(p)),(region,label,p))
        for name,row in w.gaia_design['cardinal_departures'].items():
            for p in row['road_path']:
                self.assertEqual(w.voxel(p[0],135,p[2])&255,0,(name,p,'three-high clearance'))
        for link in w.world_zones['links']:
            x0,z0,x1,z1=link['arrival_pad_bounds'];height=link['arrival'][1]
            for x in range(x0,x1+1):
                for z in range(z0,z1+1):self.assertTrue(w.is_walkable((x,height,z)),('arrival',link['id'],x,z))
        for x,z in w.routes:
            h,t=w.surface[x,z]
            # Native ramp/structure winners existed before this pass; altered
            # ground height is prohibited rather than silently rebuilding them.
            self.assertEqual(h,self.old_heights[x,z])

    def test_terrain_limits_and_deterministic_reapplication(self):
        w=self.world
        self.assertTrue(all(h==self.old_heights[p]for p,(h,t)in w.surface.items()))
        count=len(w.blocks);report=self.apply(w,self.mod)
        self.assertEqual(report,self.report);self.assertEqual(count,len(w.blocks))
        self.assertEqual(self.report['entity_changes'],40)
        self.assertEqual(self.report['required_jumps_added'],0)

    def test_all_new_objects_have_native_support_and_valid_variants(self):
        from campaign_data import read_database
        m=read_database(Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project'),'voxel')
        w=self.world
        for p,value in self.report['new_objects']:
            tile=value&255
            self.assertIn(tile,m);self.assertLessEqual((value>>14)&3,m[tile]['MaxVariant'])
            self.assertNotIn(tile,(43,247,249,255))
            x,y,z=p
            self.assertTrue(w.voxel(x,y-1,z)&255 or any(w.voxel(x+dx,y,z+dz)&255 for dx,dz in ((1,0),(-1,0),(0,1),(0,-1))),p)

    def test_aquatic_props_are_never_scattered_on_inland_grass(self):
        w=self.world
        for (x,y,z),value in self.report['new_objects']:
            tile=value&255
            self.assertNotEqual(tile,89,'Lilypads require a separate water-surface pass')
            if tile in (48,61):
                self.assertEqual(w.surface[x,z][1],2)
                self.assertTrue(any(w.surface.get((x+dx,z+dz),(0,0))[1]==246 for dx in range(-6,7)for dz in range(-6,7)))

    def test_native_tree_colors_follow_the_regional_environment(self):
        expected={'Thornwake':(50,0),'Glasswind':(56,2),'Astravale':(56,1),
                  'Bellsunder':(50,1),'Emberfall':(36,0),'Gloamfen':(50,0),'Duskwater':(56,0)}
        for tree in self.world.trees[-self.report['new_trees']:]:
            for p in tree['crown_cells']:
                v=self.world.voxel(*p)
                self.assertEqual((v&255,(v>>14)&3),expected[tree['region']])


if __name__=='__main__':unittest.main()
