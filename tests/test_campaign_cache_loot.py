import copy,sys,unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
from campaign_cache_loot import apply_basic_regional_cache_loot,REGIONAL_BIOMES

class BasicCachePolicyTests(unittest.TestCase):
    def test_all_regions_keep_gear_kind_and_only_payload_changes(self):
        rows=[dict(ID=i,BiomeID=biome,TreasureData=dict(LootType=2,LootValue=1880+i%19,Style=3),Coord=dict(X=i,Y=120,Z=20)) for i,biome in enumerate(sorted(REGIONAL_BIOMES))]
        mod=dict(Entities=rows);before=copy.deepcopy(mod)
        changes=apply_basic_regional_cache_loot(mod)
        self.assertEqual(len(changes),len(REGIONAL_BIOMES))
        for change,row in zip(changes,rows):
            self.assertEqual(row['TreasureData']['LootValue'],1820+change['entity_id']%19)
            row['TreasureData']['LootValue']=change['before']
        self.assertEqual(mod,before)

    def test_unique_rewards_finale_and_actions_preserved_and_policy_idempotent(self):
        def chest(i,biome,value,kind=2):return dict(ID=i,BiomeID=biome,TreasureData=dict(LootType=kind,LootValue=value))
        mod=dict(Entities=[chest(1,175,1840),chest(2,184,1882),chest(3,175,1900),chest(4,175,1859),chest(5,158,1840),chest(6,175,1803,1),chest(7,175,1804,1),dict(ID=8,BiomeID=157,NpcData=dict(Actions=[dict(ActionType=12,EquipmentID=1882)]))])
        changes=apply_basic_regional_cache_loot(mod)
        self.assertEqual([(c['entity_id'],c['after']) for c in changes],[(1,1820),(6,1800),(7,1801)])
        self.assertEqual(apply_basic_regional_cache_loot(mod),[])
        self.assertEqual(mod['Entities'][-1]['NpcData']['Actions'][0]['EquipmentID'],1882)
        self.assertEqual([r['TreasureData']['LootValue'] for r in mod['Entities'][1:5]],[1882,1900,1859,1840])

if __name__=='__main__':unittest.main()
