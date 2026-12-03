import copy
import importlib.util
import sys
import unittest
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'prototype_v010/tools'))


class OutdoorEventTests(unittest.TestCase):
    def api(self):
        self.assertIsNotNone(importlib.util.find_spec('campaign_outdoors'), 'Outdoor rewards and quiet zones need event integration')
        import campaign_outdoors
        return campaign_outdoors

    def world(self):
        return SimpleNamespace(
            outdoor_exploration={'discoveries': [dict(name='Rest', existing_cache_entity_id=110000, reward_point=[20,133,30], point=[18,133,30], quiet_radius_tiles=12)]},
            jump_sections={'courses': [dict(id='shelf', reward_entity_id=110017, reward_point=[50,133,60], bounds_xz=[40,50,72,70])]},
            natural_hops={'hops':[dict(id=100,bounds_xz=[100,110,115,118],floor_y=132)]},
            is_walkable=lambda p: p[1] == 133,
            biome_at=lambda x,y,z: 175 if x < 40 else 176)

    def rows(self):
        return {'Entities': [dict(ID=i, Coord=dict(X=x,Y=133,Z=2), BiomeID=175,
            TreasureData=dict(LootType=2 if i==110000 else 1,LootValue=1820 if i==110000 else 1800,Style=3))
            for i,x in [(110000,1),(110017,3),(88,8)]]}

    def test_moves_existing_rewards_without_changing_loot_or_counts(self):
        api=self.api(); world=self.world(); mod=self.rows(); before=copy.deepcopy(mod)
        receipt=api.place_outdoor_rewards(mod,world)
        self.assertEqual(len(receipt),2)
        self.assertEqual([tuple(r['Coord'][a] for a in 'XYZ') for r in mod['Entities']],[(20,133,30),(50,133,60),(8,133,2)])
        self.assertEqual([r['TreasureData'] for r in mod['Entities']],[r['TreasureData'] for r in before['Entities']])
        self.assertEqual(len(mod['Entities']),len(before['Entities']))
        self.assertEqual(api.place_outdoor_rewards(mod,world),[])

    def test_rejects_missing_or_occupied_destination_atomically(self):
        api=self.api(); world=self.world()
        for mutation in ('missing','occupied'):
            mod=self.rows()
            if mutation=='missing':mod['Entities'].pop(1)
            else:mod['Entities'][-1]['Coord']=dict(X=20,Y=133,Z=30)
            before=copy.deepcopy(mod)
            with self.assertRaises(ValueError):api.place_outdoor_rewards(mod,world)
            self.assertEqual(mod,before)

    def test_rest_pockets_and_jump_sections_exclude_surface_wildlife_only(self):
        api=self.api(); world=self.world()
        for p in [(18,133,30),(30,133,30),(38,133,48),(73,133,60),(107,133,114)]:
            self.assertTrue(api.is_quiet_outdoor_point(world,p),p)
        for p in [(18,113,30),(50,113,60),(107,113,114),(95,133,95)]:
            self.assertFalse(api.is_quiet_outdoor_point(world,p),p)

    def test_black_void_is_visible_but_cannot_support_walking(self):
        from seamless_world import SeamlessWorld
        world=SeamlessWorld.__new__(SeamlessWorld)
        world.ramps=set()
        for support,expected in [(17,True),(0,False),(249,False)]:
            world.voxel=lambda x,y,z: support if y==130 else 0
            self.assertEqual(world.is_walkable((10,131,20)),expected,support)

    def test_retired_ramp_marker_cannot_make_furniture_walkable(self):
        from seamless_world import SeamlessWorld
        world=SeamlessWorld.__new__(SeamlessWorld)
        world.ramps={(10,131,20)}
        for body,expected in [(152,False),(49,False),(216,True),(112,True),(0,True)]:
            world.voxel=lambda x,y,z: 17 if y==130 else body if y==131 else 0
            self.assertEqual(world.is_walkable((10,131,20)),expected,body)

    def test_projected_tree_balcony_keeps_hq_music_without_changing_ground_region(self):
        from seamless_world import SeamlessWorld
        world=SeamlessWorld.__new__(SeamlessWorld)
        world.surface={};world.region_at=lambda x,z:'Thornwake'
        world.gaia_design={'balcony':dict(floor_y=196,bounds=(482,566,493,577))}
        self.assertEqual(world.biome_at(488,197,575),158)
        self.assertEqual(world.biome_at(488,133,575),175)
        self.assertEqual(world.biome_at(600,197,575),175)


if __name__=='__main__':unittest.main()
