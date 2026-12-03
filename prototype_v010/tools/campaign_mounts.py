"""Equal-ability Quintar appearances, sold once in distinct regional stables."""
from entity_authoring import action, ask, branch, cond_flag, cond_number, entity, flag, page, say

BASIC = 'THS_Quintar_Basic'
ANSWER = 'THS_QuintarChoice'
VISITED_GAIA = 'THS_Quintar_VisitedGaia'
GIFT_KEEPER = 'THS_QuintarStable_0'
GIFT_MOUNT = 'THS_QuintarGiftMount'
GIFT_LINES = ('Whoever owned this Quintar took care of her.',
              'That is my name on her tack. Oh... it was me?',
              'Please take good care of her. She is yours to ride.')
NAN_ARRIVAL_LINES = (
    'Nan: You are not alone, dear heart. Others are waiting along the roads and in the towns. Gather three companions before facing an Archdemon.',
    'Nan: Bring the eight Star-Seals home. The keeper outside has your Quintar.',
)

DETAIL = 'Runs swiftly and swims. Restore one region to unlock gliding for every Quintar; hold your jump control while descending.'
# Keep native style IDs. Physics are shared separately by QuintarAppearancePatch.
# The final False retains the catalog row shape; no breed has a seal/flight gate.
OFFERS = (
    (8, 'Desert Quintar', 100, DETAIL, False),
    (10, 'River Quintar', 100, DETAIL, False),
    (11, 'Highland Quintar', 100, DETAIL, False),
    (13, 'Aqua Quintar', 100, DETAIL, False),
    (12, 'Black Quintar', 100, DETAIL, False),
    (14, 'Golden Quintar', 100, DETAIL, False),
)
HOMES = {8:'Sunchasm',10:'Duskwater',11:'Glasswind',13:'Astravale',12:'Gloamfen',14:'Emberfall'}


def owned(mount):
    return f'THS_Quintar_Owned_{mount}'


def mount(kind):
    return action(26, {'MountType': kind, 'DisableSetHomePoint': True,
                       'DisableSetSafeCoord': True, 'PlaySound': True})


def stable_steps(region=None):
    menu = ask('Every Quintar runs and swims. All learn to glide after your first restored region. Choose the appearance you like.',
               [('Ride Basic Quintar', 1), ('Other Quintars', 2), ('Dismount', 3), ('Leave', 0)], ANSWER)
    local=next((name for kind,name,*_ in OFFERS if HOMES[kind]==region),None)
    message=(f'This stable sells the {local}. We can saddle any Quintar you already own for free.' if local else
             'We can saddle any Quintar you already own. Visit the regional stables to find another color.')
    catalog = ask(message,[(name,i+10) for i,(_,name,_,_,_) in enumerate(OFFERS)]+[('Back',0)],ANSWER)
    for choice,(kind,*_) in zip(catalog['Data']['Choices'],OFFERS):
        choice['Condition'] = cond_flag(owned(kind)) if HOMES[kind]!=region else choice['Condition']
        choice['IsDefaultSelected'] = HOMES[kind]==region
    catalog['Data']['Choices'][-1]['IsDefaultSelected'] = local is None
    offers=[]
    for i,(kind,name,cost,detail,_) in enumerate(OFFERS):
        buy=ask(f'{name}: {cost} gold. {detail}',[('Buy',1),('Later',0)],ANSWER)
        buy['Data']['Choices'][0].update(Cost=cost,IsDefaultSelected=False)
        buy['Data']['Choices'][1]['IsDefaultSelected']=True
        purchase=[buy,branch(cond_number(ANSWER,1),[flag(owned(kind)),
                  say(f'{name} is yours. Every stable can saddle it for free.'),mount(kind)])]
        # The choice is hidden outside its home region; guard the action too.
        if HOMES[kind]!=region:
            purchase=[say('That appearance is sold in '+HOMES[kind]+'.')]
        ride=ask(f'{name}. {detail}',[('Ride',1),('Leave',0)],ANSWER)
        offers.append(branch(cond_number(ANSWER,i+10),[branch(cond_flag(owned(kind)),
                      [ride,branch(cond_number(ANSWER,1),[mount(kind)])],purchase)]))
    return [branch(cond_flag(BASIC),[menu,
        branch(cond_number(ANSWER,1),[mount(1)]),
        branch(cond_number(ANSWER,3),[mount(0)]),
        branch(cond_number(ANSWER,2),[catalog,*offers]),
    ],[say("Visit Gaia's Spear. The keeper by its ground-floor doorway will see you off with a Quintar.")])]


def gaia_first_arrival_steps(keeper, arrival_walk, *, action_anchor=None, at_nan=False):
    """One continuous Nan-to-mount queue, also usable by the cave homecoming.

    Native moves use the action owner's SpawnPoint. The cave controller is
    outside town, so its offsets must use that owner rather than the stable.
    """
    anchor = action_anchor or keeper
    def walk(points, face=None):
        steps=[]
        for index, point in enumerate(points):
            steps.append(action(34, {'Offset':dict(zip('XYZ',(p-k for p,k in zip(point,anchor)))),
                'PostMoveFacing':face if index==len(points)-1 else None,'IsRelative':False,'TargetMarkerKey':None,
                'Speed':.08,'WaitType':1,'CollisionFree':False,'JumpType':None,'TeleportPoint':0}))
            steps.append(action(4, {'FrameCount':0}))
        return steps
    def speech(text, key):
        result=say(text);result['ActionType']=65;result['Data']['NpcKey']=key
        return result
    from campaign_events import concord_charge_steps
    steps=[flag(VISITED_GAIA)]
    if not at_nan:steps.extend(walk(arrival_walk['enter_waypoints'],2))
    steps.extend(speech(line,'HS_HeadquartersSteward') for line in NAN_ARRIVAL_LINES)
    steps.extend(concord_charge_steps())
    steps.extend(walk(arrival_walk['exit_waypoints']))
    steps.extend([flag(BASIC),mount(1),
        action(48,{'NpcKey':GIFT_KEEPER,'RefreshCurrentOutfit':False,'RefreshCurrentPage':True}),
        action(48,{'NpcKey':GIFT_MOUNT,'RefreshCurrentOutfit':True,'RefreshCurrentPage':False})])
    if action_anchor is None:
        steps.extend([action(0),action(60),*[say(line) for line in GIFT_LINES]])
    else:
        steps.extend(speech(line,GIFT_KEEPER) for line in GIFT_LINES)
    return steps


def add_quintar_exit_gift(mod, *, keeper, inside_bounds, exit_bounds, arrival_walk, biome=158, quintar=None, animal_site=None):
    """One inbound cinematic walks to Nan, then outside for the guaranteed mount.

    Native Context2 retains control for the whole queue. MovePlayerTo34 uses
    keeper SpawnPoint-relative offsets;51 is a teleport and must never be used.
    Each cardinal waypoint waits to completion and stops before the next turn.
    """
    import copy

    row=next(r for r in mod['Entities'] if (r.get('NpcData') or {}).get('Key')==GIFT_KEEPER)
    row['Coord']=dict(zip('XYZ',keeper));row['BiomeID']=biome
    quintar=quintar or animal_site or (keeper[0]-1,keeper[1],keeper[2])
    animal=entity(103299,quintar,GIFT_MOUNT,'Quintar',[],'Actor/Animal_QuintarA',biome=biome)
    animal['NpcData']['Outfits'][0]['Condition']=cond_flag(BASIC,False)
    animal['Comments']='The keeper\'s Quintar, transferred to the player during the automatic outward scene.'
    mod['Entities'][:]=[r for r in mod['Entities'] if (r.get('NpcData') or {}).get('Key')!=GIFT_MOUNT]
    mod['Entities'].append(animal)
    unowned=cond_flag(BASIC,False)
    def trigger(label,bounds,condition,actions):
        result=page([branch(copy.deepcopy(condition),actions),action(2)])
        offsets={name:float(value)-keeper['XYZ'.index(name[0])]-.5 for name,value in bounds.items()}
        result.update(Comments=label,Condition=copy.deepcopy(condition),TriggerType=1,Context=2,
                      TriggerProximityRadius=0.,TriggerProximityBox=offsets,TriggerOnExitProximity=False)
        return result
    scene=trigger('Gaia first arrival',arrival_walk['trigger_bounds'],unowned,
                  gaia_first_arrival_steps(keeper,arrival_walk))
    row['NpcData']['Pages']=[p for p in row['NpcData']['Pages'] if p.get('Comments') not in
                            ('Quintar inside visit','Quintar outward gift','Gaia first arrival')]+[scene]
    return row
