"""Four small optional stories, discovered through people and readable places."""
from __future__ import annotations

import copy
import json

from campaign_data import CANON, QUEST
from entity_authoring import (action, ask, branch, cond_flag, cond_global_number,
                              cond_number, entity, flag, global_number, say)
from world_preview import FLOOR, HEADQUARTERS, coord

HERO_IDS = {row['name']: row['job_id'] for row in json.loads(
    (CANON / 'HERO_ROSTER_CANONICAL.json').read_text(encoding='utf-8'))}


def state(name):
    return f'THS_Discovery_{name}'


def loot(value, count=1, kind=1):
    return action(8, {'LootType':kind, 'LootValue':value, 'Count':count, 'Redirect':True})


def lines(*messages):
    return [say(message) for message in messages]


def recruited(name):
    return cond_flag(f'HS_Recruited_{HERO_IDS[name]:02d}')


def keepsake_records(items):
    """Inventory mementos: no stats, ability, sale value or progression effect."""
    keepsakes = (
        (2800, "Maren's Supper Recipe", 'Serves one more than you expected. Maren has underlined that part twice.'),
        (2801, "Mira's Care Notes", 'Care instructions in a firm hand. A small, freely shed feather marks the page.'),
        (2802, "Nell's Bread Note", 'A loaf for the courier. Pike gets the recipe when he returns the bread tin.'),
        (2803, 'The Unfinished Tune', 'A score in two hands. The title is crossed out, but neither musician has suggested another.'),
    )
    records=[]
    for identifier,name,description in keepsakes:
        row=copy.deepcopy(items[172])
        row.update(ID=identifier,Name=name,Description=description,Flavor=None,
                   Comments='The Hollow Star optional story keepsake. No combat effect.',
                   SortOrder=identifier,ScaledOrder=identifier,LocationBiomeID=None,Cost=0,MaxCapacity=1,
                   IsConsumable=False,IsCombat=False,IsSellable=False,AutoLostAndFound=False,
                   AbilityID=None,MapForBiomeID=None,IncreaseMaxCapacityForItemID=None,
                   IncreaseMaxCapacityBy=None,SpecialBonus=0)
        records.append(row)
    return records


def before_dialogue(record, steps):
    actions=record['NpcData']['Pages'][0]['Actions']
    actions[1:1]=steps


def after_rest(actions, steps):
    """Attach the supper to the accepted inn action, without another menu."""
    count=0
    for index in range(len(actions)-1,-1,-1):
        row=actions[index]
        if row['ActionType']==15:
            actions[index+1:index+1]=copy.deepcopy(steps)
            count+=1
        elif row['ActionType']==3:
            for branch_key in ('ConditionActionsTrue','ConditionActionsFalse'):
                count+=after_rest(row['Data'][branch_key],steps)
    return count


def clear_point(world, origin, occupied):
    """Open sky, level public ground, beside a landmark; never behind a prop."""
    x,z=origin
    candidates=sorted(((x+dx,z+dz) for dx in range(-7,8) for dz in range(-7,8)
                       if 2<=abs(dx)+abs(dz)<=8),
                      key=lambda p: ((p[0]-x)**2+(p[1]-z)**2,p))
    for point in candidates:
        px,pz=point
        if (point in occupied or point in world.props or point in world.routes
                or point not in world.surface or world.surface[point][0]!=FLOOR
                or world.surface[point][1]==246 or world.biome_at(px,pz)!=world.biome_at(x,z)):
            continue
        # No canopy or near-face clutter to conceal the animal from normal play.
        if any(world.voxel(px,y,pz)&255 for y in range(FLOOR+1,150)):
            continue
        approaches=[(px+dx,pz+dz) for dx,dz in ((0,1),(1,0),(0,-1),(-1,0))]
        if not any(p not in occupied and p in world.surface and world.surface[p][0]==FLOOR
                   and world.surface[p][1]!=246
                   and all(world.voxel(p[0],y,p[1])&255==0 for y in range(FLOOR+1,150))
                   for p in approaches):
            continue
        occupied.add(point)
        return point
    raise ValueError(f'Optional animal needs an open, level clearing near {origin}')


def add_discoveries(world, records):
    npcs={row['NpcData']['Key']:row for row in records if row.get('NpcData')}
    required=('HS_CourtResident_0','HS_CourtResident_2','THS_Resident_Thornwake_1_1',
              'THS_Resident_Duskwater_4_1','THS_Resident_Duskwater_5_1',
              'HS_GaiaCompanion_23','HS_GaiaCompanion_09','HS_GaiaCompanion_04')
    if any(key not in npcs for key in required):
        raise ValueError('Optional stories need their authored residents and companions')

    # A seat at the table is earned by returning with company, not by saving the world.
    count=state('SupperGuests')
    guests=[global_number(count,0)]
    for job_id in range(24):
        add=global_number(count,1);add['ActionType']=16
        guests.append(branch(cond_flag(f'HS_Recruited_{job_id:02d}'),[add]))
    supper=[branch(cond_flag(QUEST),[
        branch(cond_flag(state('Supper'),False),[
            *guests,branch(cond_global_number(count,0,negate=True),[
                *lines('Maren: Hold on. You are not eating that standing up. Timo, another bowl.',
                       'Timo: The good one?',
                       'Maren: They all hold soup, dear. That is what makes them good.',
                       'Nell sets a warm loaf between you and your companion. Nobody asks about Heaven.',
                       'Maren: There. A place for you, and a place for whoever comes next.'),
                flag(state('Supper')),loot(2800),loot(1800,3),
            ])
        ])
    ])]
    maren=npcs['HS_CourtResident_0']
    before_dialogue(maren,lines("Maren: I keep a spare bowl on the back table. Come rest when you've found someone to share the road."))
    if after_rest(maren['NpcData']['Pages'][0]['Actions'],supper)!=1:
        raise ValueError('Maren needs exactly one accepted rest action')

    # A personal delivery, independent of the required lost-boat investigation.
    before_dialogue(npcs['THS_Resident_Duskwater_4_1'],[
        branch(cond_flag(state('LetterDone'),False),lines(
            'Leah: Pike has been carrying a letter for Nell Vale at Lantern Court. He can cross an ocean and still miss the post boat.'))])
    before_dialogue(npcs['THS_Resident_Duskwater_5_1'],[
        branch(cond_flag(QUEST),[
            branch(cond_flag(state('LetterDone')),lines(
                'Pike: Nell got it? Good. Now I can stop checking that pocket every time it rains.'),[
                branch(cond_flag(state('LetterCarried')),lines(
                    'Pike: Nell Vale. Bread House, Lantern Court. Tell her the tin is safe. I am less sure about the biscuits.'),[
                    *lines('Pike: Going through Lantern Court? Nell Vale lent me a bread tin. This letter explains why she has not seen it since spring.',
                           'Pike: She is at the Bread House. You will smell it before you read the sign.'),
                    flag(state('LetterCarried')),
                ])
            ])
        ])])
    before_dialogue(npcs['HS_CourtResident_2'],[
        branch(cond_flag(state('LetterDone')),lines(
            'Nell: Pike wrote six lines about the sea and one about my tin. At least I know what has been on his mind.'),[
            branch(cond_flag(state('LetterCarried')),lines(
                'Nell reads the letter twice. Then she laughs so hard she has to sit on the flour sack.',
                'Nell: He has been using my tin to keep the signal matches dry. Well. Better than biscuits, I suppose.',
                'Nell: Here. For the road. Tell him he can keep it until he comes home for a proper loaf.')+
                [flag(state('LetterDone')),loot(2802),loot(50,kind=3)])
        ])])

    # The owl is visible beside a named nursery landmark, not concealed in scenery.
    occupied={(row['Coord']['X'],row['Coord']['Z']) for row in records if row['Coord']['Y']==FLOOR+1}
    hollow=next(site['point'] for site in world.sites if site['name']=="The Deer King's Hollow")
    field_point=clear_point(world,hollow,occupied)
    home_point=clear_point(world,HEADQUARTERS,occupied)
    before_dialogue(npcs['THS_Resident_Thornwake_1_1'],[
        branch(cond_flag(state('OwlDone'),False),[
            branch(cond_flag(state('OwlCarried')),lines(
                "Perrin: Keep the cloak loose, all right? Mira can help at Gaia's Spear once she has joined you."),lines(
                "Perrin: There's a little owl in the open clearing beside the Deer King's Hollow nursery. It lets me get close, but it won't fly.",
                "Perrin: Mira knows birds. If she has joined you, take it to her at Gaia's Spear."))
        ])])
    owl_key='THS_Discovery_Owl'
    owl=entity(105500,tuple(coord(field_point).values()),owl_key,'Little Wing',[
        action(0),branch(cond_flag(state('OwlDone')),lines(
            'Little Wing opens both wings, hops onto a low root, and watches you with considerable dignity.'),[
            branch(cond_flag(QUEST),[
                *lines('The little owl holds one wing stiffly. It settles into your folded cloak.',
                       "Mira can help at Gaia's Spear. If she has not joined yet, find her at the Glass-Pollen Grotto in Thornwake."),
                flag(state('OwlCarried')),
                action(2),action(48,{'NpcKey':owl_key,'RefreshCurrentOutfit':True}),
            ],lines('The little owl watches you. Someone who knows birds may be able to help.'))
        ]),action(2)],'Actor/Animal_OwlA',world.biome_at(*field_point))
    owl['NpcData']['Outfits'][0]['Condition']=cond_flag(state('OwlCarried'),False)
    released=copy.deepcopy(owl['NpcData']['Outfits'][0]);released['Condition']=cond_flag(state('OwlReleased'))
    owl['NpcData']['Outfits'].append(released)
    home=entity(105501,tuple(coord(home_point).values()),'THS_Discovery_GaiaOwl','Little Wing',[
        action(0),*lines('Little Wing has rearranged the straw into a bowl. One of Finn\'s socks is in the middle.'),action(2)
    ],'Actor/Animal_OwlA',world.biome_at(*home_point))
    home['NpcData']['Outfits'][0]['Condition']=cond_flag(state('OwlStayed'))
    for row in (owl,home):
        row['Comments']='Optional Little Wing story. Open clearing, level approach, no camera puzzle.'
    records.extend((owl,home))
    answer=state('OwlAnswer')
    endings=[]
    for value,flag_name,text in (
        (1,'OwlReleased',"Mira: Back to the hollow, then. I'll take it along on my next round. No grand goodbye. Birds have enough to worry about."),
        (2,'OwlStayed',"Mira: A perch by the tree, then. It can come and go. That is the difference between a home and a cage.")):
        endings.append(branch(cond_number(answer,value),[
            say(text),flag(state(flag_name)),flag(state('OwlDone')),loot(2801),loot(1801,2),
            say('Mira tucks a little feather into her care notes and hands them to you. Little Wing will be settled by your next visit.'),
        ]))
    before_dialogue(npcs['HS_GaiaCompanion_23'],[
        branch(cond_flag(state('OwlCarried')),[branch(recruited('Mira'),[
            branch(cond_flag(state('OwlDone'),False),[
                *lines('Mira: A sprain. Nothing broken. Hold the cloak while I bind it. Gently. It has opinions about your thumbs.',
                       'After a rest, the little owl tests its wing. Mira watches without reaching for it.'),
                ask('Where should Little Wing recover?',[
                    ('Back at the hollow',1),("A perch at Gaia's Spear",2),('Decide later',0)],answer),
                *endings,
            ])
        ])])])

    # A personal duet, separate from the already automatic battle Unite system.
    answer=state('DuetAnswer')
    before_dialogue(npcs['HS_GaiaCompanion_09'],[
        branch(recruited('Cato'),[branch(recruited('Maris'),[
            branch(cond_flag('THS_Activity_Bellsunder_Done'),[
                branch(cond_flag(state('Duet')),lines(
                    'Cato: Maris says the tune needs a new name. I suggested The Finished Tune. She has stopped asking me.'),[
                    *lines('Cato: The bell is working, Maris is here, and I have run out of excuses for not finishing this song.'),
                    ask('Stay for the tune?',[('Listen',1),('Another time',0)],answer),
                    branch(cond_number(answer,1),[
                        *lines('Maris: You always rush the second bar.',
                               'Cato: I have spent three months on the second bar.',
                               'Maris: Then it can spare one more breath.',
                               'Cato taps the opening softly. This time, he waits. Maris carries the melody through the pause.',
                               'For a while, the courtyard keeps its own quiet.',
                               'Cato: There. Finished.',
                               'Maris: Again. You rushed the last bar.'),
                        flag(state('Duet')),loot(2803),loot(1804),
                    ])
                ])
            ],lines('Cato: Maris has the other half of a tune I started. When the bells at Hymnfall are working, we should try it here.'))
        ],lines('Cato: I wrote half a tune. Maris would know where it goes. You can find her at Hymnfall in Bellsunder.'))])])
