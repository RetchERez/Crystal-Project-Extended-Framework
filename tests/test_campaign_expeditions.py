import copy,sys,unittest
from pathlib import Path
from types import SimpleNamespace
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))

class ExpeditionEncounterTests(unittest.TestCase):
    def world(self):
        return SimpleNamespace(dungeon_expeditions={'expeditions':[dict(region='Thornwake',encounters=[
            dict(point=(20+n*30,105,30),regional_troop_id=1900,room_id=n) for n in range(8)])]},
            is_walkable=lambda p:p[1]==105,biome_at=lambda *p:157)

    def mod(self):
        return {'Entities':[],'Troops':[{'ID':1900},{'ID':1901}],'Monsters':[{'ID':4000,'Exp':12,'Money':7}]}

    def test_visible_pursuing_packs_reuse_native_regional_balance(self):
        from campaign_expeditions import add_expedition_encounters
        world=self.world();mod=self.mod();before=copy.deepcopy(mod)
        receipt=add_expedition_encounters(mod,world)
        self.assertEqual(len(receipt),8)
        self.assertEqual(mod['Troops'],before['Troops']);self.assertEqual(mod['Monsters'],before['Monsters'])
        self.assertEqual([r['SparkData']['TroopPages'][0]['TroopID'] for r in mod['Entities']],[1900,1900,1900,1901,1900,1900,1900,1901])
        for row in mod['Entities']:
            self.assertEqual(row['BiomeID'],157);self.assertFalse(row['SparkData']['IsUnique'])
            self.assertIsNone(row['SparkData']['SetGlobalFlagOnVictory']);self.assertIsNone(row['NpcData'])
        before=copy.deepcopy(mod);self.assertEqual(add_expedition_encounters(mod,world),[]);self.assertEqual(mod,before)

    def test_missing_troop_occupied_or_bad_floor_rejected_atomically(self):
        from campaign_expeditions import add_expedition_encounters
        for fault in ('troop','occupied','floor'):
            world=self.world();mod=self.mod()
            if fault=='troop':mod['Troops'].pop()
            elif fault=='occupied':mod['Entities'].append(dict(ID=88,Coord=dict(X=20,Y=105,Z=30),NpcData=None))
            else:world.is_walkable=lambda p:False
            before=copy.deepcopy(mod)
            with self.assertRaises(ValueError):add_expedition_encounters(mod,world)
            self.assertEqual(mod,before)

    def test_local_camps_use_native_free_rest_without_adding_warp_crystals(self):
        from campaign_expeditions import add_expedition_rest_points
        world=self.world();world.dungeon_expeditions['expeditions'][0]['rooms']=[dict(center=(30*n,105,20)) for n in range(12)]
        mod=self.mod();receipt=add_expedition_rest_points(mod,world)
        self.assertEqual(len(receipt),1)
        self.assertTrue(mod['Entities'][0]['NpcData']['Key'].endswith('_10'))
        for row in mod['Entities']:
            self.assertIsNone(row['HomePointData']);self.assertEqual(row['NpcData']['Outfits'][0]['VoxelID'],6)
            actions=row['NpcData']['Pages'][0]['Actions'];menu=next(a for a in actions if a['ActionType']==14)
            self.assertTrue(all(c['Cost']==0 for c in menu['Data']['Choices']))
            rest=next(a for a in actions if a['ActionType']==3)['Data']['ConditionActionsTrue']
            self.assertEqual([a['ActionType'] for a in rest],[15])
        before=copy.deepcopy(mod);self.assertEqual(add_expedition_rest_points(mod,world),[]);self.assertEqual(mod,before)

if __name__=='__main__':unittest.main()
