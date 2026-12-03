"""Small data-only pacing policies for the expanded native campaign."""
import copy
from campaign_events import inn
from entity_authoring import ask, branch, cond_number
from quest_rewards import level_at_least

INN_RATES = ((1, 8), (5, 12), (11, 20), (15, 24))


def _walk(value):
    if isinstance(value, dict):
        yield value
        for child in value.values(): yield from _walk(child)
    elif isinstance(value, list):
        for child in value: yield from _walk(child)


def _priced_menu(menu):
    def at(price):
        result=copy.deepcopy(menu)
        for choice in result['Data']['Choices']:
            if choice['Text']=='Rest': choice['Cost']=price
        result['Data']['Message'] += f' A room for the whole party costs {price} gold.'
        return result
    result=at(INN_RATES[0][1])
    for level, price in INN_RATES[1:]:
        result=branch(level_at_least(level),[at(price)],[result])
    return result


def _price_actions(actions):
    result=[]
    for row in actions:
        if row['ActionType']==14 and any(c['Text']=='Rest' for c in row['Data']['Choices']):
            row=_priced_menu(row)
        elif row['ActionType']==3:
            row=copy.deepcopy(row)
            for key in ('ConditionActionsTrue','ConditionActionsFalse'):
                row['Data'][key]=_price_actions(row['Data'][key])
        result.append(row)
    return result


def apply_paid_inns(records, world):
    """Give every regional town a functional inn; preserve free opening/HQ rest.

    Each tier displays only one Rest entry. Existing hosts keep their dialogue.
    The two settlements with only decorative guest rooms gain their rest menu
    on an existing inn resident rather than another NPC or building.
    """
    for region in world.poi:
        hosts=[r for r in records if (r.get('NpcData') or {}).get('Key','').startswith('THS_Resident_'+region+'_')
               and any(a.get('ActionType')==15 for a in _walk(r))]
        if not hosts:
            building=next(b for b in world.buildings if b['region']==region and b['function']=='inn')
            hosts=[r for r in records if r.get('NpcData') and
                   r.get('Comments','').startswith((building['name']+' / ','Resident of '+building['name']+' / '))]
            if not hosts: raise ValueError('No inn resident in '+region)
            hosts=sorted(hosts,key=lambda r:r['ID'])[:1]
            menu=ask('Would you like a room?', [('Rest',1),('Leave',0)],'THS_RoomAnswer')
            for page in hosts[0]['NpcData']['Pages']:
                page['Actions'][-1:-1]=[menu,branch(cond_number('THS_RoomAnswer',1),[inn()])]
        for host in hosts:
            for page in host['NpcData']['Pages']:
                page['Actions']=_price_actions(page['Actions'])
            host['Comments'] += ' / Pacing: paid inn'
