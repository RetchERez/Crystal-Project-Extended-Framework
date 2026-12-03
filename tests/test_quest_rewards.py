from pathlib import Path
import sys
import unittest
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
from quest_rewards import reward_steps,scale_optional_actions


def awards(actions,level):
    found=[]
    for row in actions:
        if row['ActionType']==3:
            d=row['Data'];c=d['Condition'];assert c['ConditionType']==12
            found+=awards(d['ConditionActionsTrue'] if level>=c['Data']['Count'] else d['ConditionActionsFalse'],level)
        elif row['ActionType']==8:found.append(row['Data'])
    return found


class QuestRewardsTest(unittest.TestCase):
    def test_company_tiers_choose_one_gold_reward_and_stronger_supplies(self):
        for level,gold,item in ((1,25,1800),(4,25,1800),(5,35,1803),(10,35,1803),
                                (11,50,1803),(14,50,1803),(15,65,1803),(30,65,1803)):
            with self.subTest(level=level):
                result=awards(reward_steps(),level)
                self.assertEqual([(r['LootType'],r['LootValue'],r['Count']) for r in result],[(3,gold,1),(1,item,1)])

    def test_aether_quality_waits_for_matching_shop_unlock_and_keepsakes_do_not_scale(self):
        self.assertEqual(awards(reward_steps(supply=1801),7)[1]['LootValue'],1801)
        self.assertEqual(awards(reward_steps(supply=1801),8)[1]['LootValue'],1804)
        gift={'ActionType':8,'Data':{'LootType':1,'LootValue':2800,'Count':1,'Redirect':True}}
        self.assertEqual(scale_optional_actions([gift]),[gift])
