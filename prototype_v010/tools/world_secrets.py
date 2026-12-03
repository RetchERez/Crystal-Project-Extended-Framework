"""Three bounded, finite optional secret spaces. By RetchERezzed.

Geometry only: campaign integration relocates existing chest payloads. Native
room/stair materials and supported own-column roofs retain ordinary cutaway.
"""
from __future__ import annotations


def source_view_clear(world,point):
    """Default native-camera rays; only a real own-column roof grants cutaway."""
    from outdoor_exploration import _NONCOLLIDING,_VIEW_RAY
    x,y,z=point
    own_roof=any((v:=world.voxel(x,h,z))&255 not in _NONCOLLIDING and v&0x300==0x300
                 for h in range(y+1,min(256,y+32)))
    return any(all((v:=world.voxel(x+side,y+dy,z+dz))&255 in _NONCOLLIDING
                   or own_roof and v&0x300==0x300 for dy,dz in _VIEW_RAY)
               for side in (0,1))


def build_world_secrets(world):
    previous=getattr(world,'world_secrets',None)
    if previous is not None:return previous
    from landscape_landmarks import _Landscape
    from outdoor_exploration import outdoor_step_allowed,_VIEW_RAY
    from seamless_world import word,AIR_WORD

    # Reuse the landscape stage's column/actor/road/tree/camera reservation
    # policy. Its allocator reserves before mutation and never moves content.
    guard=_Landscape(world)
    for feature in getattr(world,'landscape_landmarks',{}).get('features',[]):
        left,top,right,bottom=feature['bounds_xz']
        guard.protected.update((x,z) for x in range(left-4,right+5) for z in range(top-4,bottom+5))
        for path in feature.get('paths',{}).values():
            for x,y,z in path:
                for _,dz in _VIEW_RAY:
                    for side in (0,1):guard.protected.add((x+side,z+dz))
    original_underground=set(world.underground_walk)
    secrets=[];displaced=[]

    def put(x,y,z,tile,indoor=False,facing=0):
        p=x,y,z
        old=guard.original_blocks.get(p)
        if old is not None and old&255 not in (0,37):
            raise ValueError('Secret tried to overwrite existing authored solid: '+str(p))
        world.blocks[p]=word(tile,facing,indoor)

    requests=(
        ('ropewell','The Old Ropewell','Thornwake','well',110003,(300,317)),
        ('rootwash','The Rootwash Cellar','Gloamfen','root_cellar',110063,(190,773)),
        ('saltwind','Saltwind Rock Recess','Duskwater','coastal_alcove',110073,(88,454)),
    )
    for key,name,region,kind,cache,preference in requests:
        bounds=guard.find(21,33,[(region,*preference)],130)
        if bounds is None:raise ValueError('No protected optional-secret footprint near '+region)
        left,top,right,bottom=bounds;cx,cz=left+10,top+11;floor=125
        # The9x9room extends north from the shaft/maintenance stair. The
        # complete south camera corridor lies inside the reserved footprint.
        room_bounds=(cx-4,cz-7,cx+4,cz+1)
        for p,old in guard.original_blocks.items():
            if old&255==37 and left<=p[0]<=right and top<=p[2]<=bottom:
                displaced.append(dict(point=p,tile=37,old_word=old));world.blocks.pop(p,None)
        before_walk=set(world.underground_walk)
        world._room(cx,cz-3,floor,4,4,'rect',tile=119,ceiling=9)
        # Mark every natural rock layer above the supported chamber, not just
        # its lowest ceiling. Adjacent foreground rock is real supported soil.
        for x in range(cx-6,cx+7):
            for z in range(cz-9,cz+7):
                for y in range(floor+1,133):
                    old=world.voxel(x,y,z);tile=old&255
                    if tile and tile not in (37,246,249):put(x,y,z,tile,True)
        # Existing native3-wide stairs ascend south. Sky clearance makes both
        # the shaft landing and every dry return tread readable without a mount.
        stair_start=(cx,126,cz+1)
        stair=[]
        # One proven native riser followed by a flat landing. The gentler
        # spacing also keeps the next stair voxel below the56degree camera ray.
        for rise in range(7):
            start=(cx,126+rise,cz+1+rise*2)
            world._site_stairs(start,(0,1),1,ascending=True,sky=True)
            for t in (0,1):
                x,y,z=cx,126+rise+t,cz+1+rise*2+t;stair.append((x,y,z))
                for side in (-1,0,1):
                    world.surface[x+side,z]=(y-1,119)
                    world.underground_walk.add((x+side,y,z))
        landing=(cx,126,cz)
        if kind=='well':
            # Three actual open columns in each direction; the south edge
            # connects to the old maintenance stair, so the7-tile drop is optional.
            mouth=(cx-1,cz-1,cx+1,cz+1)
            for x in range(cx-1,cx+2):
                for z in range(cz-1,cz+2):
                    world.surface[x,z]=(floor,119)
                    for y in range(126,136):
                        if (x,y,z) not in world.ramps:put(x,y,z,0)
            for x in range(cx-2,cx+3):
                for z in range(cz-2,cz+3):
                    if x in (cx-2,cx+2) or z==cz-2:
                        put(x,132,z,119,True)
                        if x in (cx-2,cx+2) and z<=cz+1:put(x,133,z,119,True)
        else:
            mouth=None
            # A real low arch at the head of the buried room, supported by
            # the earth on either side. Bark distinguishes the root cellar.
            material=49 if kind=='root_cellar' else 9
            for x in (cx-2,cx+2):
                for y in range(126,131):put(x,y,cz+2,material,True)
            for x in range(cx-2,cx+3):put(x,130,cz+2,material,True)
        reward=(cx+2,126,cz-5)
        path=[reward,(cx+1,126,cz-5),(cx,126,cz-5)]
        path.extend((cx,126,z) for z in range(cz-4,cz+1))
        path.extend(stair)
        entry=stair[-1]
        walk=world.underground_walk-before_walk
        # Source rooms do not enumerate the surrounding surface; include the
        # final3-wide landing explicitly in each finite return witness.
        walk.update((cx+side,133,cz+14) for side in (-1,0,1))
        viewpoints=[entry,reward,landing]
        if kind=='well':viewpoints.append((cx,133,cz-2))
        secret=dict(id=key,name=name,region=region,kind=kind,bounds_xz=bounds,
            entry=entry,reward_entity_id=cache,reward_point=reward,landing=landing,
            room=dict(bounds_xz=room_bounds,floor_y=floor,clear_width=9,clear_depth=9,clear_height=5),
            paths={'walking_return':path},walkable_floor=sorted(walk),viewpoints=viewpoints,
            minimum_passage_width=3,new_required_jumps=0,
            hint=('A worn stone ring and an open dry shaft; broad maintenance steps lead back to daylight.' if kind=='well' else
                  'Exposed old roots frame dry steps descending beneath the bank.' if kind=='root_cellar' else
                  'A split stone lip frames a dry recess with a broad walking stair.'),
            source_visibility='Physical own-column ceilings only; open well landing looks along its open stair.',
            native_live_verified=False)
        if mouth:secret.update(mouth_bounds_xz=mouth,drop_tiles=7)
        for a,b in zip(path,path[1:]):
            dx,dz=b[0]-a[0],b[2]-a[2]
            for side in (-1,0,1):
                aa=a[0]-dz*side,a[1],a[2]+dx*side;bb=b[0]-dz*side,b[1],b[2]+dx*side
                if not outdoor_step_allowed(world,aa,bb) or not outdoor_step_allowed(world,bb,aa):
                    raise ValueError('Secret has no reversible3-wide return: '+str((name,aa,bb)))
        for p in [*viewpoints,*walk]:
            if not source_view_clear(world,p):raise ValueError('Secret hint/landing is hidden: '+str((name,p)))
        secrets.append(secret)

    preservation=dict(
        existing_authored_solids_changed=sum(world.blocks.get(p)!=v for p,v in guard.original_blocks.items() if v&255 not in (0,37)),
        existing_ramps_changed=sum(p not in world.ramps or world.voxel(*p)!=v for p,v in guard.original_ramps.items()),
        existing_route_surfaces_changed=sum(world.surface[p]!=v for p,v in guard.original_routes.items()),
        existing_actor_anchors_changed=sum((world.voxel(p[0],p[1]-1,p[2]),world.voxel(*p),world.voxel(p[0],p[1]+1,p[2]))!=v for p,v in guard.anchor_words.items()),
        trees_removed=len(guard.original_trees)-len(world.trees))
    if any(preservation.values()):raise ValueError('Secrets changed protected authored content: '+str(preservation))
    land=[h for p,(h,tile) in world.surface.items() if tile not in (246,249) and p not in world.building_footprint]
    ratio=sum(h!=132 for h in land)/len(land)
    if ratio>.25:raise ValueError('Secret spaces exceed25percent elevation budget')
    for row in displaced:row['new_word']=world.voxel(*row['point'])
    result=dict(author='By RetchERezzed',secrets=secrets,preservation=preservation,
        displaced_noncolliding_scenery=displaced,outdoor_elevation_ratio=ratio,outdoor_elevation_maximum=.25,
        new_rewards=0,new_bosses=0,new_encounters=0,new_quests=0,new_jump_sections=0,new_required_jumps=0,
        new_underground_floor_tiles=len(world.underground_walk-original_underground),
        limits='Optional finite geometry and existing chest relocation metadata; final decoded native rooms, cutaway and well landing remain to be checked. No new runtime patch.')
    world.world_secrets=result
    return result
