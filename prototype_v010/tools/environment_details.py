"""Small, supported regional planting beside discovery trails. By RetchERezzed."""

# Verified native alpha-cutout plants: no collision, light occlusion or hazards.
PALETTES={'Thornwake':(81,80),'Glasswind':(81,86),'Astravale':(81,95),
          'Bellsunder':(81,80),'Sunchasm':(81,97),'Emberfall':(99,97),
          'Gloamfen':(82,95),'Duskwater':(81,80)}


def add_environment_details(world):
    previous=getattr(world,'environment_details',None)
    if previous is not None:return previous
    from seamless_world import word
    protected=set()
    def reserve(x,z,radius):
        protected.update((x+dx,z+dz) for dx in range(-radius,radius+1) for dz in range(-radius,radius+1))
    for x,z in world.routes:reserve(x,z,2)
    for p in world.ramps:reserve(p[0],p[2],2)
    design=getattr(world,'outdoor_exploration',{})
    for data in design.get('regions',{}).values():
        for key in ('loop','shortcut'):
            for x,y,z in data[key]:reserve(x,z,2)
    areas=[*getattr(world,'jump_sections',{}).get('courses',[]),
           *getattr(world,'natural_hops',{}).get('hops',[])]
    for course in areas:
        x0,z0,x1,z1=course['bounds_xz']
        protected.update((x,z) for x in range(x0-3,x1+4) for z in range(z0-3,z1+4))
    features=[*getattr(world,'landscape_landmarks',{}).get('features',[]),*getattr(world,'world_secrets',{}).get('secrets',[])]
    for feature in features:
        x0,z0,x1,z1=feature['bounds_xz']
        protected.update((x,z) for x in range(x0-3,x1+4) for z in range(z0-3,z1+4))
    for place in design.get('discoveries',[]):
        for key in ('point','reward_point'):
            x,y,z=place[key];reserve(x,z,3)
    original=dict(world.blocks);placements=[];patches=[]
    # Asymmetric clusters, separated by open ground instead of evenly dotted plants.
    cluster=((-2,0),(-1,-1),(0,0),(1,1),(2,-1),(0,2))
    for place in design.get('discoveries',[]):
        px,py,pz=place['point'];palette=PALETTES[place['region']];count=0
        offsets=[(dx,dz) for dz in (-10,10,-14,14) for dx in (-10,0,10)]
        for ox,oz in offsets:
            candidates=[]
            for index,(dx,dz) in enumerate(cluster):
                x,z=px+ox+dx,pz+oz+dz
                if not(1<=x<world.size-1 and 1<=z<world.size-1):continue
                if (x,z) in protected or (x,z) in world.building_footprint:continue
                height,tile=world.surface[x,z];p=x,height+1,z
                if tile in (246,249) or abs(p[1]-py)>1:continue
                if any(world.voxel(x,y,z)&255 for y in range(p[1],min(256,p[1]+12))):continue
                if p in world.blocks:continue
                candidates.append((p,palette[index%2]))
            if len(candidates)<3:continue
            for p,tile in candidates:
                world.blocks[p]=word(tile);placements.append(dict(point=p,tile=tile,region=place['region']))
            patches.append(dict(discovery=place['name'] if 'name' in place else place['region'],points=[p for p,_ in candidates]))
            reserve(px+ox,pz+oz,4);count+=1
            if count==2:break
    assert all(world.blocks[p]==v for p,v in original.items()),'Detail pass changed existing geometry'
    result=dict(author='By RetchERezzed',patches=patches,placements=placements,
                existing_voxel_changes=0,main_routes_changed=0,plant_materials=sorted({p['tile'] for p in placements}),
                limits='Supported native plants only; no new collision, loot, quest, hazard or live-render claim.')
    world.environment_details=result
    return result
