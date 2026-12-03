"""Existing finite rewards and peaceful discovery pockets. By RetchERezzed."""


def _discoveries(world):
    return getattr(world, 'outdoor_exploration', {}).get('discoveries', [])


def _courses(world):
    return getattr(world, 'jump_sections', {}).get('courses', [])


def is_quiet_outdoor_point(world, point):
    """Exclude nearby surface wildlife without suppressing caves below it."""
    x,y,z=point
    for link in getattr(world,'world_zones',{}).get('links',[]):
        px,py,pz=link['arrival']
        if abs(y-py)<=2 and (x-px)**2+(z-pz)**2<=144:return True
    for branch in getattr(world,'mount_exploration',{}).get('branches',[]):
        left,top,right,bottom=branch['bounds_xz']
        if left-8<=x<=right+8 and top-8<=z<=bottom+8:return True
    for place in _discoveries(world):
        px,py,pz=place['point']
        radius=place.get('quiet_radius_tiles',12)
        if abs(y-py)<=2 and (x-px)**2+(z-pz)**2<=radius**2:
            return True
    areas=[*_courses(world),*getattr(world,'natural_hops',{}).get('hops',[])]
    for course in areas:
        left,top,right,bottom=course['bounds_xz']
        floor=course.get('floor_y',132)+1
        if abs(y-floor)<=2 and left-8<=x<=right+8 and top-8<=z<=bottom+8:
            return True
    return False


def place_outdoor_rewards(mod, world):
    """Move authored chests only, validating the entire batch before mutation."""
    targets=[(p['existing_cache_entity_id'],tuple(p['reward_point'])) for p in _discoveries(world)]
    targets.extend((p['reward_entity_id'],tuple(p['reward_point'])) for p in _courses(world))
    for feature in getattr(world,'landscape_landmarks',{}).get('features',[]):
        secret=feature.get('secret_chamber')
        if secret:targets.append((secret['reward_entity_id'],tuple(secret['reward_point'])))
    targets.extend((p['reward_entity_id'],tuple(p['reward_point'])) for p in getattr(world,'world_secrets',{}).get('secrets',[]))
    targets.extend((p['reward_entity_id'],tuple(p['reward_point'])) for p in getattr(world,'mount_exploration',{}).get('branches',[]))
    for expedition in getattr(world,'dungeon_expeditions',{}).get('expeditions',[]):
        targets.extend((p['existing_entity_id'],tuple(p['point'])) for p in expedition['cache_targets'])
    ids=[i for i,_ in targets]
    points=[p for _,p in targets]
    if len(ids)!=len(set(ids)) or len(points)!=len(set(points)):
        raise ValueError('Outdoor reward IDs and destinations must be unique')
    rows=mod['Entities']; by_id={row['ID']:row for row in rows}
    if len(by_id)!=len(rows):raise ValueError('Duplicate campaign entity ID')
    fixed={tuple(r['Coord'][axis] for axis in 'XYZ') for r in rows if r['ID'] not in ids}
    planned=[]
    for entity_id,point in targets:
        row=by_id.get(entity_id)
        if row is None or not row.get('TreasureData'):
            raise ValueError('Missing outdoor treasure: '+str(entity_id))
        if point in fixed or not world.is_walkable(point):
            raise ValueError('Outdoor reward floor occupied or unwalkable: '+str(point))
        before=tuple(row['Coord'][axis] for axis in 'XYZ')
        biome=world.biome_at(*point)
        if before!=point or row['BiomeID']!=biome:
            planned.append((row,point,biome,dict(entity_id=entity_id,before=before,after=point)))
    for row,point,biome,_ in planned:
        row['Coord']=dict(zip('XYZ',point));row['BiomeID']=biome
    return [receipt for *_,receipt in planned]
