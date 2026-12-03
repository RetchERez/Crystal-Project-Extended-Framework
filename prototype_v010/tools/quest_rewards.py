"""Native company-level rewards for optional jobs, without bonus combat XP."""
import copy

from entity_authoring import action, branch


def level_at_least(level):
    # Campaign native Condition12 resolves the highest recruited company member,
    # including benched members. It is also used by the shared shop catalogs.
    return {'ConditionType':12,'Data':{'LootType':0,'LootValue':0,'Count':level},'IsNegation':False}


def scaled_action(row):
    data=row.get('Data') or {}
    if row.get('ActionType')!=8 or not (data.get('LootType')==3 or
            data.get('LootType')==1 and data.get('LootValue') in range(1800,1805)):
        return copy.deepcopy(row)
    def at(level):
        result=copy.deepcopy(row);payload=result['Data']
        if payload['LootType']==3:
            multiplier={1:1,5:1.4,11:2,15:2.6}[level]
            payload['LootValue']=max(5,round(payload['LootValue']*multiplier/5)*5)
        elif payload['LootValue']==1800 and level>=5:
            payload['LootValue']=1803
        elif payload['LootValue']==1801 and level>=8:
            payload['LootValue']=1804
        return result
    thresholds=(15,11,5) if data['LootType']==3 else (8,) if data.get('LootValue')==1801 else (5,)
    chain=[at(1)]
    for level in reversed(thresholds):
        chain=[branch(level_at_least(level),[at(level)],chain)]
    return chain[0]


def reward_steps(base_gold=25,supply=1800,count=1):
    return [scaled_action(action(8,{'LootType':3,'LootValue':base_gold,'Count':1,'Redirect':True})),
            scaled_action(action(8,{'LootType':1,'LootValue':supply,'Count':count,'Redirect':True}))]


def scale_optional_actions(actions):
    result=[]
    for row in actions:
        if row['ActionType']==3:
            row=copy.deepcopy(row)
            for key in ('ConditionActionsTrue','ConditionActionsFalse'):
                row['Data'][key]=scale_optional_actions(row['Data'][key])
        elif row['ActionType']==8:
            row=scaled_action(row)
        result.append(row)
    return result
