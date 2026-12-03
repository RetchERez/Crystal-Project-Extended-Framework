"""The connected-world adapter preserves characters while replacing abstract travel."""
import json
from pathlib import Path
import sys
import unittest
from collections import deque

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
from seamless_campaign import adapt_campaign, walk_records
from seamless_world import SeamlessWorld

ROOT=Path(__file__).resolve().parents[1]


class SeamlessCampaignTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world=SeamlessWorld()
        cls.old=json.loads((ROOT/'work/discoveries_20261118/mod.json').read_text(encoding='utf-8'))
        cls.mod=adapt_campaign(cls.old,cls.world)

    def test_regional_cache_gear_and_supplies_are_basic_before_any_victory(self):
        from seamless_world import STYLES, TOWN_BIOMES, DUNGEON_BIOMES, INNER_BIOMES
        regional={s[5] for s in STYLES.values()}|set(TOWN_BIOMES.values())|set(DUNGEON_BIOMES.values())|set(INNER_BIOMES.values())
        rows={r['ID']:r for r in self.mod['Entities']}
        self.assertEqual(rows[110000]['TreasureData']['LootValue'],1820)
        gear=[]; supplies=[]
        for row in rows.values():
            loot=row.get('TreasureData')
            if not loot or row['BiomeID'] not in regional:continue
            if loot['LootType']==2 and 1820<=loot['LootValue']<=1898:
                self.assertIn(loot['LootValue'],range(1820,1839),row['ID'])
                gear.append(row['ID'])
            if loot['LootType']==1:
                self.assertNotIn(loot['LootValue'],(1803,1804),row['ID'])
                supplies.append(row['ID'])
        self.assertEqual(len(gear),64)
        self.assertEqual(rows[102132]['TreasureData']['LootValue'],1800)
        self.assertEqual(rows[102142]['TreasureData']['LootValue'],1801)
        self.assertEqual([rows[i]['TreasureData']['LootValue'] for i in (100330,100331,100332)],[1882,1890,1898])

    def test_no_abstract_travel_or_region_teleport_actions_remain(self):
        keys={r['NpcData']['Key'] for r in self.mod['Entities'] if r.get('NpcData')}
        self.assertFalse(any(k.startswith(('THS_TravelEntry_','THS_TravelExit_')) for k in keys))
        for row in self.mod['Entities']:
            if any(r.get('ActionType')==51 for r in walk_records(row)):
                self.assertTrue(key_of_test(row).startswith('THS_SeamlessHarbor_'))
        self.assertFalse(any(r['BiomeID']==185 for r in self.mod['Entities']))
        self.assertFalse(any('world map' in r.get('Message','').lower() for r in walk_records(self.mod['Entities'])))

    def test_owl_keepers_mount_the_native_flying_owl(self):
        keepers=[r for r in self.mod['Entities'] if key_of_test(r).startswith('THS_SeamlessOwl_')]
        self.assertTrue(keepers)
        for keeper in keepers:
            rides=[n['Data']['MountType'] for n in walk_records(keeper) if n.get('ActionType')==26]
            self.assertEqual(rides,[3]) # Native OwlDefault=3;4 is IbekDefault.

    def test_all_24_companions_and_hero_mechanics_are_preserved(self):
        keys={r['NpcData']['Key'] for r in self.mod['Entities'] if r.get('NpcData')}
        self.assertEqual(sum(k.startswith('HS_Hero_') for k in keys),24)
        self.assertEqual(sum(k.startswith('HS_GaiaCompanion_') for k in keys),24)
        for key in ('Abilities','Jobs','Equipment','Genders','Difficulties'):
            self.assertEqual(self.old[key],self.mod[key])

    def test_gaia_people_use_exact_furnished_tree_actor_sites(self):
        rows={key_of_test(r):r for r in self.mod['Entities'] if r.get('NpcData')}
        keys=[f'HS_GaiaCompanion_{i:02d}' for i in range(24)]
        keys+=['HS_HeadquartersSteward','HS_ClassTrainer','HS_AppearanceKeeper']
        keys+=['THS_GaiaUpgrade_'+name for name in ('Weapons','Armor','Items','Inn')]
        points=[]
        for key in keys:
            point=tuple(rows[key]['Coord'][axis] for axis in 'XYZ')
            self.assertEqual(point,tuple(self.world.gaia_design['actor_sites'][key]),key)
            self.assertTrue(self.world.is_walkable(point),key)
            points.append(point)
        self.assertEqual(len(points),len(set(points)))
        keeper=rows['THS_QuintarStable_0']
        self.assertEqual(tuple(keeper['Coord'][a] for a in 'XYZ'),tuple(self.world.gaia_design['quintar_gift']['keeper']))
        self.assertEqual(sum(p['TriggerType']==1 for p in keeper['NpcData']['Pages']),1)
        for room in self.world.gaia_design['companion_rooms']:
            actor=rows[f"HS_GaiaCompanion_{room['job_id']:02d}"]
            self.assertEqual(tuple(actor['Coord'][a] for a in 'XYZ'),tuple(room['actor']))
            self.assertEqual(actor['Coord']['Y'],room['floor_y']+1)
        crystal=next(r for r in self.mod['Entities'] if r['ID']==113001)
        self.assertGreaterEqual(crystal['Coord']['Z'],self.world.gaia_design['quintar_gift']['exit_bounds']['ZPos']+2)
        self.assertEqual(crystal['Coord']['Y'],self.world.gaia_design['door'][1])

    def test_maps_have_stable_metadata_without_chart_rewards_or_purchases(self):
        charts={row['ID'] for row in self.mod['Items'] if row.get('MapForBiomeID') is not None}
        grants={row['Data']['LootValue'] for row in walk_records(self.mod['Entities'])
                if row.get('ActionType')==8 and row['Data']['LootType']==1}
        # The self-contained opening cave adds one local chart.
        self.assertEqual(len(charts),28)
        opening=[r for r in self.mod['Items'] if r.get('MapForBiomeID')==186]
        self.assertEqual(len(opening),1)
        self.assertFalse(charts & grants)
        for row in walk_records(self.mod['Entities']):
            if row.get('LootType') == 1:
                self.assertNotIn(row.get('LootValue'),charts)
            self.assertNotIn('Take this castle chart',row.get('Message',''))
        self.assertTrue(all(not row['IsSellable'] and row['Cost']==0 for row in self.mod['Items'] if row['ID'] in charts))

    def test_gaia_front_roads_have_four_static_cardinal_signs(self):
        signs=[r for r in self.mod['Entities'] if r.get('Comments','').startswith('Gaia front-clearing cardinal road sign:')]
        self.assertEqual(len(signs),4)
        for row in signs:
            direction=row['Comments'].rsplit(': ',1)[1]
            departure=self.world.gaia_design['cardinal_departures'][direction]
            self.assertEqual(row['EntityType'],1)
            self.assertIsNone(row['NpcData'])
            self.assertEqual(tuple(row['Coord'][a] for a in 'XYZ'),tuple(departure['sign']))
            self.assertEqual(row['SignData']['Message'],departure['hint'])
            self.assertNotIn(tuple(departure['sign']),map(tuple,departure['road_path']))

    def test_people_and_rewards_have_clear_placement_and_unique_ids(self):
        rows=self.mod['Entities'];self.assertEqual(len(rows),len({r['ID'] for r in rows}))
        positions=[tuple(r['Coord'][axis] for axis in 'XYZ') for r in rows]
        self.assertEqual(len(positions),len(set(positions)))
        for row,p in zip(rows,positions):
            self.assertTrue(self.world.is_walkable(p),(row['ID'],p))
        self.assertGreaterEqual(sum(r['EntityType']==5 for r in rows),100)

    def test_towns_are_populated_furnished_and_safe(self):
        self.assertEqual(sum(b['region'] in self.world.poi for b in self.world.buildings),80)
        sparks=[r for r in self.mod['Entities'] if r['EntityType']==2]
        self.assertTrue(all(r['BiomeID'] not in set(range(167,175))|{158,183} for r in sparks))
        doors=[r for r in self.mod['Entities'] if r['EntityType']==3]
        standalone=[b for b in self.world.buildings if not b.get('embedded_tree')]
        self.assertEqual(len(standalone),88)
        self.assertEqual(len(doors),len(standalone)+6)
        balcony=[r for r in doors if r['DoorData']['RequiredGlobalFlag']=='THS_Quintar_Basic']
        self.assertFalse(balcony)
        self.assertNotIn(108150,{r['ID'] for r in self.mod['Entities']})
        # The opening cave adds one gate requiring both tutorial victories.
        self.assertEqual(sum(bool(r['DoorData']['RequiredGlobalFlag']) for r in doors),6)
        tutorial=[r for r in doors if r['DoorData']['RequiredGlobalFlag']=='HS_TutorialExitReady']
        self.assertEqual(len(tutorial),3)
        self.assertTrue(all(r['BiomeID']==186 for r in tutorial))
        center=self.world.fall_cave['exit_gate']
        self.assertEqual({tuple(r['Coord'][a] for a in 'XYZ') for r in tutorial},{(center[0],center[1],center[2]+o) for o in (-1,0,1)})
        flags={r['DoorData']['RequiredGlobalFlag'] for r in doors if r['DoorData']['RequiredGlobalFlag']}
        self.assertEqual(flags,{'HS_TutorialExitReady','THS_TREE_HEART_OPEN'})

    def test_optional_givers_do_not_exist_twice_as_residents(self):
        quests=json.loads((ROOT/'canon/SEAMLESS_SIDEQUESTS.json').read_text(encoding='utf-8'))
        # Each named giver's native key carries both their home dialogue and quest.
        quest_rows=[r for r in self.mod['Entities'] if r.get('NpcData') and
                    r['NpcData']['Key'].startswith('THS_SideQuest_') and r['NpcData']['Key'].endswith('_giver')]
        self.assertEqual(len(quest_rows),8)
        for row in quest_rows:
            name=row['NpcData']['Outfits'][0]['Name']
            self.assertEqual(sum(any(o['Name']==name for o in r['NpcData']['Outfits'])
                                 for r in self.mod['Entities'] if r.get('NpcData')),1,name)

    def test_side_cave_patrols_are_spaced_and_gold_neutral(self):
        from seamless_world import CENTERS
        monsters={r['ID']:r for r in self.mod['Monsters']}
        troops={r['ID']:r for r in self.mod['Troops']}
        for i,realm in enumerate(CENTERS):
            rows=[r for r in self.mod['Entities'] if 111000+i*20+10<=r['ID']<=111000+i*20+15]
            self.assertEqual(len(rows),4,realm)
            ids=[r['SparkData']['TroopPages'][0]['TroopID'] for r in rows]
            self.assertEqual(len(set(ids)),2,realm)
            self.assertEqual(sum(sum(monsters[m['MonsterID']]['Money'] for m in troops[t]['Members']) for t in ids),54)
            positions=[tuple(r['Coord'][a] for a in 'XYZ') for r in rows]
            for n,p in enumerate(positions):
                self.assertLess(p[1],125)
                self.assertTrue(all(sum((a-b)**2 for a,b in zip(p,q))>=36 for q in positions[n+1:]),realm)

    def test_all_eight_towns_offer_paid_rooms_without_charging_gaia(self):
        paid=[r for r in self.mod['Entities'] if 'Pacing: paid inn' in r.get('Comments','')]
        self.assertEqual(len(paid),8)
        for row in paid:
            self.assertEqual({a['Cost'] for a in walk_records(row) if a.get('Text')=='Rest'}, {8,12,20,24})
        gaia=next(r for r in self.mod['Entities'] if key_of_test(r)=='THS_GaiaUpgrade_Inn')
        self.assertEqual({a['Cost'] for a in walk_records(gaia) if a.get('Text')=='Rest'},{0})

    def test_gaia_inn_is_open_and_free_before_nans_charge(self):
        from simulate_rc5_playthrough import Replay
        class Bounds:
            index={(63,63):None}
        replay=Replay(self.mod,Bounds(),())
        replay.walk=lambda *a,**k:None
        replay.gold=200
        replay.talk('THS_GaiaUpgrade_Inn',2)
        self.assertEqual(replay.gold,200)
        self.assertEqual(replay.inns,1)
        self.assertTrue(replay.flags.get('THS_GAIA_INN'))
        gaia=next(r for r in self.mod['Entities'] if key_of_test(r)=='THS_GaiaUpgrade_Inn')
        self.assertFalse(any(a.get('Text')=='Build the Inn' for a in walk_records(gaia)))

    def test_castle_endgame_cache_cannot_be_taken_before_seals(self):
        blocked={tuple(r['Coord'][a] for a in 'XYZ') for r in self.mod['Entities']
                 if r['EntityType']==3 and r['DoorData']['RequiredGlobalFlag']}
        available=self.world.walk_positions()-blocked
        seen={self.world.start};q=deque(seen)
        while q:
            x,y,z=q.popleft()
            for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
                for dy in (0,-1,1):
                    p=x+dx,y+dy,z+dz
                    if p not in available or p in seen:continue
                    if dy:
                        low=p if dy<0 else (x,y,z)
                        if low not in self.world.ramps:continue
                        facing=(self.world.voxel(*low)>>12)&3
                        if ((0,-1),(1,0),(0,1),(-1,0))[facing]!=((-dx,-dz) if dy<0 else (dx,dz)):continue
                    seen.add(p);q.append(p)
        for row in self.mod['Entities']:
            if row['ID'] in (100330,100331,100332):
                x,y,z=(row['Coord'][a] for a in 'XYZ')
                self.assertFalse(any((x+dx,y,z+dz) in seen for dx,dz in ((0,1),(1,0),(0,-1),(-1,0))),row['ID'])


def key_of_test(row):return (row.get('NpcData') or {}).get('Key','')

if __name__=='__main__':unittest.main()
