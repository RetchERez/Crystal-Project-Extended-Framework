"""Populate broad expeditions with existing regional troops. By RetchERezzed."""
from campaign_events import encounter


def add_expedition_encounters(mod,world):
    expeditions=getattr(world,'dungeon_expeditions',{}).get('expeditions',[])
    if not expeditions:return []
    generated=[];troops={r['ID'] for r in mod['Troops']}
    for region_index,expedition in enumerate(expeditions):
        for index,placement in enumerate(expedition['encounters']):
            point=tuple(placement['point']);strong=index%4==3
            troop=placement['regional_troop_id']+int(strong)
            if troop not in troops or not world.is_walkable(point):
                raise ValueError('Expedition encounter lacks native troop or clear floor')
            row=encounter(118000+region_index*10+index,(0,0),troop,
                expedition['region']+' expedition room '+str(placement['room_id']+1),1800 if strong else 1801)
            row['Coord']=dict(zip('XYZ',point));row['BiomeID']=world.biome_at(*point)
            generated.append(row)
    ids={r['ID'] for r in generated};prior={r['ID']:r for r in mod['Entities'] if r['ID'] in ids}
    if prior:
        if len(prior)==len(generated) and all(prior.get(r['ID'])==r for r in generated):return []
        raise ValueError('Expedition encounter IDs collide; use a clean campaign build')
    points={tuple(r['Coord'][a] for a in 'XYZ') for r in mod['Entities']}
    if len(ids)!=len(generated) or len({tuple(r['Coord'][a] for a in 'XYZ') for r in generated})!=len(generated):
        raise ValueError('Duplicate expedition encounter placement')
    if any(tuple(r['Coord'][a] for a in 'XYZ') in points for r in generated):
        raise ValueError('Expedition encounter overlaps an existing actor or treasure')
    mod['Entities'].extend(generated)
    return [dict(entity_id=r['ID'],point=[r['Coord'][a] for a in 'XYZ']) for r in generated]


def add_expedition_rest_points(mod,world):
    """Local recovery without extra warp/bookmark crystals or save slots."""
    from campaign_events import inn
    from entity_authoring import action,ask,branch,cond_number,entity
    expeditions=getattr(world,'dungeon_expeditions',{}).get('expeditions',[])
    if not expeditions:return []
    generated=[]
    for index,expedition in enumerate(expeditions):
        for offset,room_id in enumerate((10,)):
            room=expedition['rooms'][room_id];cx,y,cz=room['center'];point=(cx+8,y,cz+6)
            if not world.is_walkable(point):raise ValueError('Expedition rest floor is obstructed')
            key='HS_ExpeditionCamp_'+expedition['region']+'_'+str(room_id)
            answer=key+'_Answer'
            row=entity(119000+index*10+offset,point,key,'Free Rest Lantern',[
                action(0),ask("Rest here for free to restore the whole party's HP and MP?",[('Rest',1),('Leave',0)],answer),
                branch(cond_number(answer,1),[inn()]),action(2)],biome=world.biome_at(*point))
            row['NpcData']['Outfits'][0].update(TextureKey=None,VoxelID=6,ShadowType=0,PlayerCollision=0,NpcCollision=0)
            row['Comments']='Free local expedition recovery; no warp, bookmark, quest reward or gameplay voice'
            generated.append(row)
    ids={r['ID'] for r in generated};prior={r['ID']:r for r in mod['Entities'] if r['ID'] in ids}
    if prior:
        if len(prior)==len(generated) and all(prior.get(r['ID'])==r for r in generated):return []
        raise ValueError('Expedition camp IDs collide')
    occupied={tuple(r['Coord'][a] for a in 'XYZ') for r in mod['Entities']}
    for row in generated:
        point=tuple(row['Coord'][a] for a in 'XYZ')
        if point in occupied:raise ValueError('Expedition camp overlaps an actor or cache')
        occupied.add(point)
    mod['Entities'].extend(generated)
    return [dict(entity_id=r['ID'],point=[r['Coord'][a] for a in 'XYZ']) for r in generated]
