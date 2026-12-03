"""Place the existing Hollow Star campaign inside the continuous native world."""
from __future__ import annotations

import argparse
import copy
import json
from pathlib import Path

from campaign_data import CANON, FINALE_OPEN, QUEST, outer_flag, lore, SUPPLY_IDS, gear_id
from campaign_events import RESIDENT_OUTFITS, encounter, treasure, issue_chart
from entity_authoring import action, branch, cond_flag, entity, say
from seamless_sidequests import sidequest_entities, QUESTS
from seamless_world import SeamlessWorld, CENTERS, FLOOR, GAIA, LANTERN


def walk_records(value):
    if isinstance(value,dict):
        yield value
        for child in value.values():yield from walk_records(child)
    elif isinstance(value,list):
        for child in value:yield from walk_records(child)


def xyz(point):return dict(zip('XYZ',point))


def key_of(row):return (row.get('NpcData') or {}).get('Key','') or ''


def plain_page(row,text):
    row['NpcData']['Pages'][0]['Actions']=[action(0),say(text),action(2)]


def rewrite_text(value):
    if isinstance(value,list):return [rewrite_text(x) for x in value]
    if not isinstance(value,dict):return value
    if value.get('ActionType')==51:
        return say('Follow the marked walking road. The districts and their passages connect through the same landscape.')
    result={k:rewrite_text(v) for k,v in value.items()}
    for field in ('Message','Text','Description'):
        text=result.get(field)
        if not isinstance(text,str):continue
        text=text.replace('world map','open roads').replace('World map','Open roads')
        text=text.replace('overworld','countryside').replace('Overworld','Countryside')
        text=text.replace('Return to Lantern Court','Road to Lantern Court')
        text=text.replace('The south gate leads to the open roads.', 'The east road leads out of town.')
        text=text.replace('take the south gate to the open roads','follow the east road out of town')
        text=text.replace('the great tree is just north','the great tree is northeast')
        result[field]=text
    return result


def adapt_campaign(base,world):
    from world_preview import Overworld as LegacyLayout
    oldworld=LegacyLayout()
    mod=copy.deepcopy(base)
    roster=json.loads((CANON/'HERO_ROSTER_CANONICAL.json').read_text(encoding='utf-8'))
    heroes={hero['job_id']:hero for hero in roster}
    established=json.loads((CANON/'SETTLEMENTS.json').read_text(encoding='utf-8'))
    extras=json.loads((CANON/'SEAMLESS_SETTLEMENTS.json').read_text(encoding='utf-8'))
    buildings={(b['region'],b['index']):b for b in world.buildings}
    gaia_design=world.gaia_design
    gaia_actors=gaia_design.get('actor_sites',{})
    used=set(); records=[]

    def place(row,point):
        point=gaia_actors.get(key_of(row),point)
        point=tuple(map(int,point))
        if point in used or not world.is_walkable(point) or point in world.ramps:
            point=world.clear_spot(point,used|world.ramps,radius=18)
        row['Coord']=xyz(point);row['BiomeID']=world.biome_at(*point)
        used.add(point);records.append(row)
        return row

    def house_point(region,index,person=0):
        b=buildings[region,index]
        if person<len(b['npc_spots']):return b['npc_spots'][person]
        x,y,z=b['interior'];return (x-2+person%4,y,z-2+person//4)

    # Door cells stay free of NPCs and treasure. Native doors occupy their own
    # entity rather than pretending a gap in a wall is a finished building.
    for b in world.buildings:
        if not b.get('embedded_tree'):used.add(tuple(b['door']))
    for p in world.poi.values():used.add(tuple(p['inner_gate']))
    castle_gate=tuple(world.castle['gate'])
    used.update((castle_gate[0],castle_gate[1],castle_gate[2]+offset) for offset in (-1,0,1))
    for departure in gaia_design.get('cardinal_departures',{}).values():used.add(tuple(departure['sign']))

    old_biomes={i:key for key,i in oldworld.local_map_ids.items()}
    old_regions={i:name for name,i in oldworld.realm_biome_ids.items()}
    old_sites={s['name']:s for s in oldworld.sites}
    hero_landmarks={}
    for hero in roster:
        fields=[s for s in oldworld.sites if s['realm']==hero['realm'] and s['kind'] in ('Expedition','Landmark')]
        target=world.site_points[hero['name']]
        closest=min(fields,key=lambda s:sum((a-b)**2 for a,b in zip(world.site_points[s['name']],target)))
        hero_landmarks[hero['job_id']]=closest['name']
    realm_order=tuple(lore()['realms'])
    counters={}
    def around(point,amount=0):
        x,y,z=point
        return x+(amount%5-2)*2,y,z+(amount//5%5-2)*2

    def destination(row):
        key=key_of(row);identifier=row['ID']
        if key in gaia_actors:return gaia_actors[key]
        if key.startswith('HS_CourtResident_'):
            return house_point('Lantern Court',int(key.rsplit('_',1)[1]))
        if key in ('HS_Ledger','HS_StartingTownGate'):
            return (LANTERN[0]+(4 if key=='HS_Ledger' else 9),FLOOR+1,LANTERN[1])
        if key.startswith('HS_Hero_'):
            hero=heroes[int(key.rsplit('_',1)[1])]
            return world.site_points[hero['name']]
        if key.startswith('HS_GaiaCompanion_'):
            # Put Cato and Maris in the same common room for their duet.
            order=[9,4]+[i for i in range(24) if i not in (9,4)]
            n=order.index(int(key.rsplit('_',1)[1]));return house_point("Gaia's Spear",n//6,n%6)
        if key.startswith('THS_GaiaUpgrade_'):
            n=('Weapons','Armor','Items','Inn').index(key.rsplit('_',1)[1])
            return house_point("Gaia's Spear",n,7)
        if key in ('HS_ClassTrainer','HS_AppearanceKeeper'):
            return house_point("Gaia's Spear",1 if key=='HS_ClassTrainer' else 2,8)
        if key in ('HS_HeadquartersSteward','HS_OriginGuide'):
            return GAIA[0],FLOOR+1,GAIA[1]+3
        if key.startswith('THS_Resident_'):
            _,_,realm,index,person=key.split('_')
            return house_point(realm,int(index),int(person))
        if key.startswith('HS_TownHost_'):
            return house_point(key.removeprefix('HS_TownHost_'),0)
        if key.startswith('THS_Pet_'):
            realm=key.removeprefix('THS_Pet_');x,y,z=world.poi[realm]['town'];return x-5,y,z+4
        for prefix,field in (('THS_First_','outer_boss'),('THS_Inner_','inner_boss'),
                             ('THS_Threshold_','inner_gate'),('THS_Return_','inner_exit')):
            if key.startswith(prefix):
                point=world.poi[realm_order[int(key.removeprefix(prefix))]][field]
                return around(point,2) if field=='inner_gate' else point
        if key in ('THS_HeartBelow','THS_HeartDoor','THS_HeartReturn','THS_KeepersLedger'):
            return around(world.castle['arrival'],4) if key=='THS_KeepersLedger' else world.castle[{'THS_HeartBelow':'boss','THS_HeartDoor':'entrance','THS_HeartReturn':'exit'}[key]]
        if identifier in (100303,100304,100305):return world.castle['patrol'][identifier-100303]
        if identifier in (100330,100331,100332):
            return around(world.castle[('arrival','arrival','boss')[identifier-100330]],8+identifier-100330)
        if identifier==100311:return around(world.castle['entrance'],11)
        if identifier==100312:return GAIA[0]+7,FLOOR+1,GAIA[1]-3
        if identifier==100313:return around(world.castle['arrival'],9)
        if identifier==100314:return around(world.castle['arrival'],7)
        if key.startswith('THS_QuintarStable_'):
            n=int(key.rsplit('_',1)[1]);c=GAIA if n==0 else CENTERS[tuple(CENTERS)[n-1]]
            return c[0]+65,FLOOR+1,c[1]+5
        if key.startswith('THS_Activity_'):
            realm,role=key.removeprefix('THS_Activity_').split('_',1)
            from campaign_region_quests import ACTIVITIES
            site=ACTIVITIES[realm]['npcs'][role][0]
            return world.site_points[site]
        if key.startswith('THS_StrongholdGuide_'):
            oldsite=min((s for s in oldworld.sites if s['kind']=='Dungeon'),
                        key=lambda s:sum((row['Coord'][a]-s['point'][i])**2 for i,a in enumerate(('X','Z'))))
            return around(world.poi[oldsite['realm']]['dungeon_gate'],4)
        if key=='THS_Discovery_Owl':return world.site_points["The Deer King's Hollow"]
        if key=='THS_Discovery_GaiaOwl':return GAIA[0]-5,FLOOR+1,GAIA[1]+5
        if key.startswith('THS_UniteTutor_'):
            from campaign_unites import load_unites
            # Original tutor location determines the corresponding settlement.
            realm=min(CENTERS,key=lambda n:sum((row['Coord'][a]-oldworld.realm_centers[n][i])**2 for i,a in enumerate(('X','Z'))))
            return house_point(realm,min(3,len(established[realm])-1),2)
        if key.startswith('THS_Reunion') or 'reunion' in row.get('Comments','').lower():
            return house_point('Lantern Court',0,3)
        area=old_biomes.get(row['BiomeID'])
        if area and (area.startswith('dungeon_') or area.startswith('inner_')):
            realm=next(n for n in CENTERS if area.endswith('_'+n.lower()))
            count=counters.get(area,0);counters[area]=count+1
            p=world.poi[realm]
            anchor=(p['inner_enemies'][count%len(p['inner_enemies'])] if area.startswith('inner_') else
                    p['inner_treasure'] if row['EntityType']==5 else p['outer_boss'])
            return around(anchor,count)
        if area=='heart_below' or 100311<=identifier<=100315:return around(world.castle['cache'],identifier%11)
        if area=='headquarters':return around((GAIA[0],FLOOR+1,GAIA[1]),identifier%15)
        if area=='starting_town':return house_point('Lantern Court',4+identifier%4,identifier%3)
        realm=old_regions.get(row['BiomeID'])
        if not realm:
            realm=min(CENTERS,key=lambda n:sum((row['Coord'][a]-oldworld.realm_centers[n][i])**2 for i,a in enumerate(('X','Z'))))
        candidates=[s for s in oldworld.sites if s['realm']==realm and s['kind']!='Origin']
        closest=min(candidates,key=lambda s:sum((row['Coord'][a]-s['point'][i])**2 for i,a in enumerate(('X','Z'))))
        if row['EntityType']==2:
            return around(world.poi[realm]['field'+str(1+identifier%3)],8+identifier%6)
        return world.site_points[closest['name']]

    from campaign_events import CROWN_PASSAGE, final_boss_steps, main_boss_steps, steward_steps
    from entity_authoring import flag
    for original in mod['Entities']:
        key=key_of(original)
        if key.startswith(('THS_TravelEntry_','THS_TravelExit_','THS_TravelPier_','THS_OwlRoost_','THS_Inner_')):
            continue
        row=rewrite_text(original)
        if key.startswith('THS_First_'):
            realm=realm_order[int(key.rsplit('_',1)[1])]
            row['NpcData']['Pages'][0]['Actions']=[action(0),*main_boss_steps(lore(),realm),action(2)]
        elif key=='THS_HeartBelow':
            row['NpcData']['Pages'][0]['Actions']=[action(0),*final_boss_steps(lore()),action(2)]
        elif key=='HS_HeadquartersSteward':
            from world_preview import HEADQUARTERS
            row['NpcData']['Pages'][0]['Actions']=[action(0),*rewrite_text(steward_steps(lore(),HEADQUARTERS,oldworld)),action(2)]
        elif row['ID']==100303:
            row=entity(100303,tuple(original['Coord'][a] for a in 'XYZ'),'THS_CrownPassageKeeper','Courtyard Keeper',[
                action(0),branch(cond_flag(FINALE_OPEN),[flag(CROWN_PASSAGE),say('The eight seals have opened the throne road. Follow the gallery lamps.')],
                    [say('The Crown Gate opens after the eight regional Star-Seals are returned to Nan.')]),action(2)],'Actor/Npc_OldManA')
        elif key.startswith('THS_Archive_'):
            # The old archive was also a menu of hundreds of optional trials.
            # It is now a harmless reading service; none of those encounters is
            # reachable through a hidden page or submenu.
            for page in row['NpcData']['Pages']:
                page['Actions']=[action(0),say('These shelves keep field sketches and old route notes. I can help you find a name in the index.'),action(2)]
        elif key.startswith('THS_StrongholdGuide_'):
            from campaign_region_guides import stronghold_direction_steps
            site=min((s for s in oldworld.sites if s['kind']=='Dungeon'),
                     key=lambda s:sum((original['Coord'][a]-s['point'][i])**2 for i,a in enumerate(('X','Z'))))
            realm=site['realm']
            row['NpcData']['Pages'][0]['Actions']=[action(0),say(lore()['realms'][realm]['dungeon_intro']),
                issue_chart(oldworld,'dungeon_'+realm.lower()),*stronghold_direction_steps(lore(),realm),action(2)]
        elif key=='HS_StartingTownGate':
            plain_page(row,"Gatekeeper Lio: The east road leads out of Lantern Court. Follow its signs northeast to Nan at Gaia's Spear. The town is safe.")
        elif key=='THS_GaiaUpgrade_Inn':
            from campaign_headquarters import free_inn_steps
            for page in row['NpcData']['Pages']:page['Actions']=free_inn_steps()
        elif key.startswith('THS_Threshold_'):
            realm=realm_order[int(key.rsplit('_',1)[1])]
            for outfit in row['NpcData']['Outfits']:outfit['Name']='Gallery Passage'
            row['NpcData']['Pages'][0]['Actions']=[action(0),
                issue_chart(oldworld,'inner_'+realm.lower()),
                say('The gallery joins the second stair from the field. Follow the lamps to the old record table.'),action(2)]
        elif key.startswith('THS_Return_'):
            plain_page(row,'The stairway climbs back to daylight. Follow the lamps uphill to the stronghold entrance.')
        elif key=='THS_HeartDoor':
            row['NpcData']['Pages'][0]['Actions']=[action(0),branch(cond_flag(FINALE_OPEN),[
                issue_chart(oldworld,'heart_below'),say('The inner gate is open. Take this castle chart and follow the stairs beneath these walls.')],[
                say("The castle's inner gate opens after all eight Star-Seals are returned to Nan. Its stairs descend beneath these walls.")]),action(2)]
        elif key=='THS_HeartReturn':plain_page(row,'Follow the great stair upward to the castle courtyard and the road to Gaia\'s Spear.')
        elif key.startswith('THS_QuintarStable_'):
            from campaign_mounts import stable_steps
            stable_index=int(key.rsplit('_',1)[1])
            region=None if stable_index==0 else tuple(CENTERS)[stable_index-1]
            for page in row['NpcData']['Pages']:page['Actions']=[action(0),*stable_steps(region),action(2)]
            for node in walk_records(row):
                if isinstance(node.get('Message'),str):node['Message']=node['Message'].replace('All Quintars prevent random countryside battles.','Ride the open roads. Wildlife still lives beyond the trails.')
        if row['ID'] in (100311,100312,100313,100314):
            row['SignData']['Message']={
                100311:'Hollow Crown Castle. The courtyard stairs descend toward the sealed inner gate.',
                100312:"Gaia's Spear. Follow the marked north road to Hollow Crown Castle, or the southwest road to Lantern Court.",
                100313:'Siege Gallery. Follow the lamps to the throne. Side rooms hold the archive and supplies.',
                100314:'East Archive. Read the recovered ledger here before continuing along the gallery to the throne.',
            }[row['ID']]
        place(row,destination(original))

    # Physical building doors and story gates use the stock native door type.
    for index,b in enumerate(world.buildings):
        if b.get('embedded_tree'):continue
        p=tuple(b['door']);used.discard(p)
        row=entity(108000+index,p,None,b['name'],[])
        row.update(EntityType=3,NpcData=None,DoorData={'DoorType':0,'IsLocked':False,'RequiredItemID':None,
            'RequiredGlobalFlag':None,'RequiredGlobalFlagIsNegation':False},Comments='Physical entrance: '+b['name'])
        place(row,p)
    # Regional wing crossings are ordinary open stone arches in the terrain.
    # Only the final castle and the opening tutorial retain story-locked doors.
    gate_records=[('Hollow Crown Castle',castle_gate,FINALE_OPEN),
                  ('Hollow Crown Castle left', (castle_gate[0],castle_gate[1],castle_gate[2]-1),FINALE_OPEN),
                  ('Hollow Crown Castle right',(castle_gate[0],castle_gate[1],castle_gate[2]+1),FINALE_OPEN)]
    for index,(name,p,required) in enumerate(gate_records):
        used.discard(p)
        row=entity(108100+index,p,None,name+' gate',[])
        row.update(EntityType=3,NpcData=None,DoorData={'DoorType':3,'IsLocked':True,'RequiredItemID':None,
            'RequiredGlobalFlag':required,'RequiredGlobalFlagIsNegation':False},Comments='Story gate: '+name)
        place(row,p)

    quests=sidequest_entities(world)
    givers={r['NpcData']['Outfits'][0]['Name']:r for r in quests if key_of(r).endswith('_giver')}
    for realm,additions in extras.items():
        first=len(established[realm])
        for extra_index,building in enumerate(additions):
            for person,npc in enumerate(building['residents']):
                name=npc['name'];point=house_point(realm,first+extra_index,person)
                acts=[say(text) for text in npc['lines']]
                if name in givers:
                    row=givers.pop(name)
                    row['NpcData']['Pages'][0]['Actions'][1:1]=acts
                else:
                    role=npc['role'];texture='Animal_DogA' if role in ('dog','cat') else RESIDENT_OUTFITS[role]
                    row=entity(109000+list(CENTERS).index(realm)*100+extra_index*2+person,point,
                        f'THS_ExpandedResident_{realm}_{extra_index}_{person}',name,[action(0),*acts,action(2)],'Actor/'+texture)
                if building['kind']=='shop' and person==0:
                    from campaign_shops import shop
                    from entity_authoring import ask,cond_number
                    row['NpcData']['Pages'][0]['Actions'][-1:-1]=[
                        ask('Would you like to browse the traveling stock?',[('Browse Stock',1),('Leave',0)],'THS_NewShopAnswer'),
                        branch(cond_number('THS_NewShopAnswer',1),[shop()])]
                row['Comments']='Resident of '+building['name']+' / '+realm
                place(row,point)
    if givers:raise ValueError('Side quest giver has no authored household: '+str(list(givers)))
    for row in quests:
        if key_of(row).endswith('_giver'):continue
        # Existing place names retain their actual landmark positions. New
        # cellar/adit names lead to the independent short cave below field1.
        realm=next(n for n in CENTERS if key_of(row).startswith('THS_SideQuest_'+n+'_'))
        role=key_of(row).rsplit('_',1)[1]
        site=QUESTS[realm].get('site2' if role=='site2' else 'site')
        point=world.site_points.get(site,tuple(row['Coord'][a] for a in 'XYZ'))
        place(row,point)

    # Populate the opening district's remaining homes with ordinary people.
    court=(('Ressa','woman','I mend cloaks. If the patch lasts longer than the cloak, I count that as good work.'),
           ('Pell','boy','Granddad says the gate squeaks in B flat. I think he just likes saying B flat.'),
           ('Master Ven','elder_man','I teach letters in the morning and lose at stones in the afternoon. A full education.'),
           ('Nima','girl','The small shelf is ours. Adults can borrow a book if they ask nicely.'),
           ('Corin','worker','I build the shelves before I count the books. My sister says this explains our house.'),
           ('Edda Moss','elder_woman','My windows face the road. Nothing to do with gossip. The light is excellent.'),
           ('Brenna','healer','Clean hands, clean water, then we can discuss miraculous cures.'),
           ('Cobb','farmer','The soup tastes better with my onions. Maren insists the onions need her soup.'))
    for i,(name,role,line) in enumerate(court):
        p=house_point('Lantern Court',4+i//2,i%2)
        place(entity(109900+i,p,'THS_CourtNeighbor_'+str(i),name,[action(0),say(line),action(2)],'Actor/'+RESIDENT_OUTFITS[role]),p)

    # Side loops offer finite supplies and useful equipment, with visible chests.
    # Spread surface wildlife along traveled country roads rather than piling
    # every encounter into the three landmark clearings.
    road_candidates={realm:set() for realm in CENTERS}
    from campaign_outdoors import is_quiet_outdoor_point
    for x,z in sorted(world.routes):
        for dx,dz in ((4,0),(-4,0),(0,4),(0,-4)):
            p=x+dx,FLOOR+1,z+dz
            if p in used or p in world.ramps or not world.is_walkable(p):continue
            if is_quiet_outdoor_point(world,p):continue
            if world.voxel(p[0],p[1]-1,p[2])&255==246:continue
            if world.biome_at(*p) in set(range(167,175))|{158,183}:continue
            if (p[0],p[2]) in world.routes:continue
            realm=world.region_at(p[0],p[2]);road_candidates[realm].add(p)
    roadside={}
    for realm,points in road_candidates.items():
        chosen=[];cx,cz=CENTERS[realm]
        while points and len(chosen)<10:
            p=max(points,key=lambda p:(min((p[0]-q[0])**2+(p[2]-q[2])**2 for q in chosen) if chosen else
                                       (p[0]-cx)**2+(p[2]-cz)**2,p))
            chosen.append(p)
            points={q for q in points if (p[0]-q[0])**2+(p[2]-q[2])**2>=24**2}
        roadside[realm]=chosen
    for index,realm in enumerate(CENTERS):
        p=world.poi[realm]
        targets=[p['field1'],p['field2'],p['field3'],world.quest_points[realm]['site'],
                 p['inner_treasure'],p['outer_boss'],p['inner_arrival'],p['field2']]
        for n,target in enumerate(targets):
            kind,value=(1,SUPPLY_IDS[(index+n)%3]) if n%3 else (2,gear_id((index*3+n)%19,tier=1))
            row=treasure(110000+index*10+n,(0,0),kind,value,realm+' exploration cache '+str(n+1))
            place(row,around(target,n+8))
        # Visible monsters patrol wilderness and caves, outside town safety.
        for n in range(14):
            target=p['field'+str(1+n%3)] if n<10 else world.quest_points[realm]['site']
            first=1900+realm_order.index(realm)*10
            # Four separated cave encounters replace six clumped sentries.
            # Three sentries + one existing inner pair preserve the previous
            # 54 gold total and almost the same early XP, with less repetition.
            strong=n==13
            row=encounter(111000+index*20+n,(0,0),first+int(strong),
                          realm+(' cave patrol' if n>=10 else ' wilderness patrol'),1800 if strong else 1801)
            if n>=10:
                x,y,z=world.quest_points[realm]['site']
                dx,dz=((-4,-18),(6,-12),(-2,-8),(4,3))[n-10]
                target=x+dx,y,z+dz
            else:
                target=roadside[realm][n] if n<len(roadside[realm]) else around(target,9+n)
            place(row,target)
            if row['BiomeID'] in set(range(167,175))|{158,183}:
                raise ValueError('Monster entered a safe settlement')

    # Substantial secondary destinations: real tower floors, crypts, quarry,
    # chapel and cistern geometry. Their clues and rewards are in plain sight.
    lore_lines=(
        ('Keeper Orla','The old foresters counted seedlings from this tower, not enemy banners. The charcoal marks on the sill are a planting calendar.'),
        ('Signalman Peto','Three lamps meant a cart was late. Four meant we should stop waiting and go help. We are putting that fourth lamp back.'),
        ('Surveyor Lune','The orrery has one wheel nobody labels. It records the nights the keeper went home early. Useful data, if you ask me.'),
        ('Bellwright Tessa','This bell was never cast to ring. Apprentices practiced repairing it so the village could sleep. Read the names inside the rim.'),
        ('Caretaker Hami','They stored water under the guest rooms. The old jars have each family\'s mark, so nobody had to argue about whose turn it was.'),
        ('Quarryman Osric','That seam looks like a road because it was one. We cut the stone around the old cart track and kept the way open.'),
        ('Sister Velde','The water took the front pews. We carried the names upstairs and kept the doors facing the road.'),
        ('Wreckkeeper Ansa','The lower marks record storms; the upper ones record boats that returned. We kept both. A harbor needs the whole account.'),
    )
    extra_actors=[]
    for i,(site,(name,text)) in enumerate(zip(world.extra_sites,lore_lines,strict=True)):
        p=site['objective'];done='THS_ExtraSite_'+site['region']
        row=entity(112000+i,p,'THS_ExtraSite_'+site['region'],name,[action(0),
            say(text),branch(cond_flag(done,False),[
                action(6,{'Scope':2,'EntityKey':None,'VariableKey':done,'VariableType':0,'Flag':True,'Number':0,
                          'SourceVariableScope':0,'SourceVariableKey':None,'LootType':0,'LootValue':0}),
                action(8,{'LootType':3,'LootValue':35,'Count':1,'Redirect':True}),
                say('Thank you for walking the whole route. Take this toward your next journey.')]),action(2)],'Actor/Npc_OldManA')
        row['Comments']='Optional destination: '+site['name']
        extra_actors.append(place(row,p))
        place(treasure(112100+i,(0,0),2,gear_id((i*2+3)%19,tier=1),site['name']+' exploration cache'),site['cache'])
        sign=entity(112200+i,site['entrance'],None,site['name'],[])
        sign.update(EntityType=1,NpcData=None,SignData={'Title':site['name'],
            'Message':site['name']+'. Follow the stairs and open passages. The route returns here.',
            'Facing':5,'SignType':0},Comments=site['name']+' entrance sign')
        place(sign,around(site['entrance'],6))

    # Ships board at an adjacent physical harbor, never on a separate travel map.
    from entity_authoring import ask,cond_number,teleport_from
    from campaign_mounts import mount
    from travel_overworld import SKY_UNLOCKED
    for i,harbor in enumerate(world.harbors):
        p=tuple(harbor['land']);water=tuple(harbor['water'])
        land=world.clear_spot((p[0]+(1 if i==0 else 0),p[1],p[2]+(0 if i==0 else -1)),used|{p},radius=4)
        row=entity(112300+i,p,'THS_SeamlessHarbor_'+str(i),harbor['name']+' Harbormaster',[
            action(0),branch(cond_flag(QUEST),[
                ask('The harbor boat is ready. What would you like to do?',[
                    ('Sail',1),('Disembark',2),('Leave',0)],'THS_HarborChoice'),
                branch(cond_number('THS_HarborChoice',1),[mount(5),teleport_from(xyz(p),xyz(water))]),
                branch(cond_number('THS_HarborChoice',2),[mount(0),teleport_from(xyz(p),xyz(land))]),
            ],[say("Nan can arrange the Concord's passage. Visit her at Gaia's Spear first.")]),action(2)],'Actor/Npc_SailorCaptain')
        row['Comments']='Local boat boarding at '+harbor['name']
        place(row,p)
    for i,p in enumerate(world.owl_roosts):
        row=entity(112310+i,p,'THS_SeamlessOwl_'+str(i),'Owl Keeper',[
            action(0),branch(cond_flag(SKY_UNLOCKED),[
                say('The owl can cross the country. Land on open plains; forest, desert and mountain ground need a walking approach.'),
                ask('Take flight?',[('Fly',1),('Stay',0)],'THS_OwlChoice'),
                branch(cond_number('THS_OwlChoice',1),[mount(3)])
            ],[say('Restore four Star-Seals and the keepers will lend you an owl.')]),action(2)],'Actor/Npc_WandererFemaleA')
        place(row,p)

    # Scaled turn-ins preserve one-time flags and never add battle XP.
    from quest_rewards import scale_optional_actions
    discovery_keys={'HS_CourtResident_0','HS_CourtResident_2','HS_GaiaCompanion_23','HS_GaiaCompanion_09'}
    for row in records:
        key=key_of(row)
        if key.startswith(('THS_Activity_','THS_SideQuest_','THS_ExtraSite_')) or key in discovery_keys:
            for page in row['NpcData']['Pages']:
                page['Actions']=scale_optional_actions(page['Actions'])

    # Directions describe the new placements, and signs name every field trail
    # and the two new cellar/adit entrances instead of relying on camera angles.
    for row in records:
        for node in walk_records(row):
            text=node.get('Message')
            if not isinstance(text,str):continue
            for hero in roster:
                if text.startswith(('Look for '+hero['name']+' at ','Recruit '+hero['name']+' at ')):
                    verb='Recruit' if text.startswith('Recruit ') else 'Look for'
                    node['Message']=f"{verb} {hero['name']} near {hero_landmarks[hero['job_id']]}, in {hero['realm']}. Follow the named trail signs."
                    break
            if 'find her at the Glass-Pollen Grotto in Thornwake' in text:
                node['Message']=text.replace('find her at the Glass-Pollen Grotto in Thornwake',
                    'find her near '+hero_landmarks[23]+' in Thornwake')
            if 'You can find her at Hymnfall in Bellsunder.' in text:
                node['Message']=text.replace('You can find her at Hymnfall in Bellsunder.',
                    'Look for Maris near '+hero_landmarks[4]+', in Bellsunder.')
    for i,(name,point) in enumerate((item for item in world.site_points.items()
                                   if item[0] in old_sites and old_sites[item[0]]['kind'] in ('Expedition','Landmark'))):
        people=[h['name'] for h in roster if hero_landmarks[h['job_id']]==name]
        text=name+'. Marked walking paths return to the settlement.'
        if people:text+=' Travelers nearby: '+', '.join(people)+'.'
        # Two field names coincide with their towns. Keep one readable marker
        # and its combined directions instead of duplicate signs two tiles apart.
        nearby=next((r for r in records if r.get('SignData') and r['SignData']['Title']==name
                     and abs(r['Coord']['Y']-point[1])<=1
                     and abs(r['Coord']['X']-point[0])+abs(r['Coord']['Z']-point[2])<=3),None)
        if nearby is not None:
            nearby['SignData']['Message']+=' '+text
            continue
        sign=entity(112400+i,point,None,name,[])
        sign.update(EntityType=1,NpcData=None,SignData={'Title':name,'Message':text,'Facing':5,'SignType':0},Comments='Named exploration trail')
        place(sign,around(point,7))
    for i,realm in enumerate(('Sunchasm','Emberfall')):
        name=QUESTS[realm]['site'];point=world.poi[realm]['field1']
        sign=entity(112450+i,point,None,name,[])
        sign.update(EntityType=1,NpcData=None,SignData={'Title':name,'Message':name+'. The stairs descend beside this trail. Return the same way.',
                    'Facing':5,'SignType':0},Comments='Independent side-cave entrance')
        place(sign,around(point,10))

    for index,direction in enumerate(('North','South','East','West')):
        departure=gaia_design.get('cardinal_departures',{}).get(direction)
        if departure is None:continue
        p=tuple(departure['sign']);used.discard(p)
        sign=entity(112500+index,p,None,direction+' road',[])
        sign.update(EntityType=1,NpcData=None,SignData={'Title':direction+' road','Message':departure['hint'],
                    'Facing':5,'SignType':0},Comments='Gaia front-clearing cardinal road sign: '+direction)
        place(sign,p)
        assert tuple(sign['Coord'][a] for a in 'XYZ')==p,'Cardinal sign moved onto a route or actor'

    from campaign_radiant import journal_steps,objective_steps
    destinations=[{'name':r['NpcData']['Outfits'][0]['Name'],'site':s['name'],'region':s['region']}
                  for r,s in zip(extra_actors,world.extra_sites,strict=True)]
    nan=next(row for row in records if key_of(row)=='HS_HeadquartersSteward')
    # The main interaction stays compact; the original seven Concord choices
    # remain intact on their own page.
    for node in nan['NpcData']['Pages'][0]['Actions']:
        if node['ActionType']==3 and (node.get('Data',{}).get('Condition',{}).get('Data') or {}).get('VariableKey')==QUEST:
            existing=node['Data']['ConditionActionsTrue']
            node['Data']['ConditionActionsTrue']=[
                ask('Nan: What brings you in, dear?',[("Concord matters",1),("Local requests",2),("Leave",0)],'THS_NanPage'),
                branch(cond_number('THS_NanPage',1),existing),
                branch(cond_number('THS_NanPage',2),journal_steps(destinations))]
    for i,row in enumerate(extra_actors):
        row['NpcData']['Pages'][0]['Actions'][-1:-1]=objective_steps(i)

    mod['Entities']=records
    mod['Description']='Explore a continuous world of eight connected regions, furnished towns, caves and the Hollow Crown Castle. By RetchERezzed.'
    mod['Timestamp']='2026-11-18T00:00:00Z'
    for point in mod['System']['TeleportPoints']:
        if point is not None:
            point['Name']='Lantern Court'
            point['Coord']=xyz((world.start[0],world.start[1],world.start[2]+1))
    mod['Biomes']=[b for b in mod['Biomes'] if b['ID']!=185]
    # The world map is a normal atlas of actual terrain, never a travel plane.
    for b in mod['Biomes']:
        b['MapCenterXOverride']=None;b['MapCenterYOverride']=None
    from seamless_checkpoints import add_checkpoints
    from campaign_pacing import apply_paid_inns
    apply_paid_inns(records,world)
    add_checkpoints(mod,world)
    from campaign_prologue import add_prologue
    add_prologue(mod,world)
    from campaign_mounts import add_quintar_exit_gift
    add_quintar_exit_gift(mod,**gaia_design['quintar_gift'],arrival_walk=gaia_design['first_arrival_walk'])
    from campaign_region_guides import add_region_guides
    add_region_guides(mod,world)
    from campaign_memory_shops import apply_regional_shop_gates
    apply_regional_shop_gates(records,world)
    from campaign_memory import apply_memory_restoration
    apply_memory_restoration(mod,world)
    from campaign_maps import apply_automatic_maps
    apply_automatic_maps(mod)
    from campaign_cache_loot import apply_basic_regional_cache_loot
    apply_basic_regional_cache_loot(mod)
    from campaign_outdoors import place_outdoor_rewards
    place_outdoor_rewards(mod,world)
    from campaign_expeditions import add_expedition_encounters,add_expedition_rest_points
    add_expedition_encounters(mod,world)
    add_expedition_rest_points(mod,world)
    from campaign_zone_transitions import add_zone_transitions
    add_zone_transitions(mod,world)
    from campaign_companion_stories import add_companion_stories
    add_companion_stories(mod,world)
    assert len({r['ID'] for r in records})==len(records)
    assert len({key_of(r) for r in records if key_of(r)})==sum(bool(key_of(r)) for r in records)
    return mod


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('legacy',type=Path);parser.add_argument('output',type=Path)
    args=parser.parse_args();world=SeamlessWorld()
    mod=adapt_campaign(json.loads(args.legacy.read_text(encoding='utf-8')),world)
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(mod,indent=2,ensure_ascii=False)+'\n',encoding='utf-8')
    print(json.dumps({'entities':len(mod['Entities']),'size':world.size,'output':str(args.output)}))


if __name__=='__main__':main()
