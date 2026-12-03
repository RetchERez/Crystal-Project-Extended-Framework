"""Readable optional island exploration with restrained existing campaign content."""
from campaign_data import lore
from campaign_events import encounter
from entity_authoring import entity


def add_coastal_exploration(mod,world):
    if any(122000<=r['ID']<122500 for r in mod['Entities']):
        raise ValueError('Coastal exploration IDs already occupied')
    occupied={tuple(r['Coord'][a]for a in 'XYZ')for r in mod['Entities']}
    regions=list(lore()['realms']);receipt=[]
    for index,island in enumerate(world.coastal_expansion['islands']):
        region=island['region'];base=122000+index*50;placed=[]
        def place(row,target):
            def dry_spot(anchor):
                for distance in range(11):
                    for dx in range(-distance,distance+1):
                        for dz in range(-distance,distance+1):
                            if max(abs(dx),abs(dz))!=distance:continue
                            x,z=anchor[0]+dx,anchor[2]+dz
                            if (x,z)not in world.surface:continue
                            height,tile=world.surface[x,z];p=x,height+1,z
                            if tile in(246,249)or p in occupied or p in world.ramps:continue
                            if world.is_walkable(p):return p
                return None
            p=dry_spot(target)
            if p is None:
                nearest=min(island['loop'],key=lambda q:(q[0]-target[0])**2+(q[2]-target[2])**2)
                p=dry_spot(nearest)
            if p is None:raise ValueError('No safe dry coastal placement: '+island['name'])
            row['Coord']=dict(zip('XYZ',p));row['BiomeID']=world.biome_at(*p)
            occupied.add(p);mod['Entities'].append(row);placed.append(row['ID'])
            return p
        for n,site in enumerate(island['discoveries']):
            x,y,z=site['point'];row=entity(base+n,(x,y,z),None,site['label'],[])
            row.update(EntityType=1,NpcData=None,Comments='Optional outer-coast discovery. By RetchERezzed.',
                SignData=dict(Title=site['label'],Facing=5,SignType=0,
                    Message=island['name']+'. The broad trail circles this island and returns to both beach landings. Your Quintar can swim back to the mainland.'))
            place(row,(x+5,y,z))
        # Two well-spaced ordinary groups, reusing the region's actual scaling.
        for n,point in enumerate(island['encounter_anchors'][:2]):
            x,y,z=point
            row=encounter(base+10+n,(0,0),1900+regions.index(region)*10,region+' outer-coast patrol')
            place(row,(x,y,z+5))
        # One finite supply cache per island; no added gold, gear or boss rewards.
        # Basic recovery remains useful and cannot accelerate regional equipment.
        point=island['chest_anchors'][index%3];x,y,z=point
        chest=entity(base+20,(x,y,z),None,island['name']+' supply cache',[])
        chest.update(EntityType=5,NpcData=None,Comments='Finite optional coastal recovery supply.',
            TreasureData=dict(Facing=5,LootType=1,LootValue=1801 if index%2 else 1800,Style=None))
        place(chest,(x+4,y,z))
        receipt.append(dict(island=island['name'],region=region,entities=placed,
                            ordinary_encounters=2,finite_supply_caches=1))
    world.coastal_campaign=dict(islands=receipt,new_entities=sum(len(r['entities'])for r in receipt),
        new_bosses=0,new_gold=0,new_equipment=0,new_story_gates=0)
    return world.coastal_campaign
