"""Two coastal mount discoveries, with forgiving landings. By RetchERezzed."""
from __future__ import annotations
import json


def build_mount_exploration(world):
    previous=getattr(world,'mount_exploration',None)
    if previous is not None:return previous
    from seamless_world import word,AIR_WORD
    original=dict(world.blocks);old_ramps=set(world.ramps)
    stable={key:json.dumps(getattr(world,key),sort_keys=True) for key in
            ('trees','buildings','poi','quest_points','castle','fall_cave','gaia_design')}
    by_column={}
    for p,value in original.items():by_column.setdefault((p[0],p[2]),[]).append((p,value))
    changed=set();retired={};cleared_decor={}
    clearable={0,37,80,81,82,86,95,97,99}

    def ground(x,z,height,tile):
        # These small coast parcels were reserved before the section road pass.
        # Ordinary automatically authored coast treads are retired explicitly;
        # rooms, trees, actors and architectural blocks cannot be overwritten.
        if (x,z) in world.routes:raise ValueError('Mount branch touches an existing route: '+str((x,z)))
        if (x,z) not in changed:
            for p,value in by_column.get((x,z),[]):
                material=value&255
                if p in old_ramps and material in (112,216,217):
                    retired[p]=value;world.ramps.discard(p)
                elif material not in clearable:
                    raise ValueError('Mount coast would change protected geometry: '+str((p,material)))
                elif material:cleared_decor[p]=value
                world.blocks.pop(p,None)
        else:
            for y in range(96,149):world.blocks.pop((x,y,z),None)
            world.ramps.difference_update((x,y,z) for y in range(96,149))
        world.surface[x,z]=(height,tile);changed.add((x,z))
        for y in range(height+1,149):world.blocks[x,y,z]=AIR_WORD

    def ocean(x,z):
        ground(x,z,118,246)
        world.blocks[x,110,z]=word(9)
        for y in range(111,119):world.blocks[x,y,z]=word(246)

    def tread(x,z,height,facing):
        p=x,height+1,z;world.blocks[p]=word(217,facing=facing);world.ramps.add(p)

    # A low sand islet, surrounded by a genuinely swimmable cove. The shore's
    # broad diagonal contour becomes a seven-wide native stair instead of a cliff.
    for x in range(0,36):
        for z in range(572,599):ocean(x,z)
    for x in range(6,19):
        for z in range(580,591):
            h=119 if 8<=x<=16 and 582<=z<=588 else 118
            ground(x,z,h,20 if h==119 else 2)
    for z in range(582,589):
        tread(7,z,118,1);tread(17,z,118,3)
    for x in range(8,17):
        tread(x,581,118,2);tread(x,589,118,0)
    for x in range(35,57):
        h=min(132,118+x-35)
        for z in range(582,589):ground(x,z,h,2 if h<132 else 20)
    for x in range(35,49):
        for z in range(582,589):tread(x,z,118+x-35,1)
    swim_return=[(x,min(132,118+x-35)+1,585) for x in range(35,57)]
    swim=dict(id='SaltlightCove',name='Saltlight Cove',requires='swimming',
        bounds_xz=[0,570,58,600],entry=[56,133,585],reward_entity_id=110077,reward_point=[12,120,585],
        island_rect=[6,580,18,590],reward_floor_rect=[8,582,16,588],water_gap_tiles=16,water_gap_rect=[19,582,34,588],
        walking_return=swim_return,beach=[35,119,585],water_surface_y=118,
        cue='An open sand beach faces a low green islet across a broad sheltered cove.',
        safe_return='Swim back to the seven-wide beach and walk up the gradual stair.')

    # The native profile proves this fourteen-tile span with a four-tile drop
    # across a3.2tile launch window at60..100percent analog speed. A plain
    # Golden jump fails the same matched trajectories. Water catches misses.
    gap=[]
    for x in range(991,1005):
        for z in range(416,449):
            ocean(x,z)
            if 427<=z<=433:gap.append((x,z))
    for x in range(978,991):
        for z in range(427,434):ground(x,z,132,68)
    for x in range(1005,1018):
        for z in range(427,434):ground(x,z,128,68)
    # An ordinary wide return goes from the sea to the mainland. It never
    # reaches the high islet, so swimming alone cannot substitute for gliding.
    for x in range(974,979):
        for z in range(427,447):ground(x,z,132,68)
    for x in range(974,981):
        for z in range(440,447):ground(x,z,132,68)
    for x in range(981,995):
        h=132-(x-980)
        for z in range(440,447):ground(x,z,h,2 if h<132 else 68)
    for x in range(981,995):
        for z in range(440,447):tread(x,z,132-(x-980),3)
    glide_return=[(x,132-(x-980)+1,443) for x in range(994,979,-1)]
    glide_return.extend((x,133,443) for x in range(979,975,-1))
    glide_return.extend((976,133,z) for z in range(442,429,-1))
    glide=dict(id='StarwindLedge',name='Starwind Ledge',requires='gliding',
        bounds_xz=[974,416,1023,448],entry=[978,133,430],reward_entity_id=110037,reward_point=[1013,129,430],
        takeoff=[990,133,430],landing=[1005,129,430],gap_tiles=14,landing_drop_tiles=4,
        launch_rect=[978,427,990,433],landing_rect=[1005,427,1017,433],launch_window_tiles=3.2,
        gap_columns=gap,water_surface_y=118,walking_return=glide_return,beach=[994,119,443],
        unlock='Any one actual restored regional Star-Seal; all Quintar appearances share the skill.',
        native_envelope=dict(unlocked_successes=378,unlocked_cases=378,locked_successes=0,locked_cases=378,
            analog_speeds=[.6,.8,1.0],takeoff_distance_range=[.2,3.4]),
        cue='A broad green shelf slopes toward a lower sea stack across clear open water.',
        safe_return='A miss lands in swimmable water; the mainland beach has a seven-wide walking stair.')
    for key,before in stable.items():
        if json.dumps(getattr(world,key),sort_keys=True)!=before:raise ValueError('Mount pass changed '+key)
    protected_changes=0
    for p,value in original.items():
        if world.blocks.get(p)==value:continue
        if p in retired or p in cleared_decor or value&255==0:continue
        protected_changes+=1
    if protected_changes:raise ValueError('Mount pass changed protected authored blocks')
    land=[h for p,(h,t) in world.surface.items() if t!=246 and p not in world.building_footprint]
    relief=sum(h!=132 for h in land)/len(land)
    if relief>.25:raise ValueError('Mount discoveries exceeded outdoor elevation ceiling')
    report=dict(author='By RetchERezzed',branches=[swim,glide],new_rewards=0,new_bosses=0,
        protected_content_changes=protected_changes,outdoor_elevation_ratio=relief,
        retired_terrain_steps=[dict(point=p,old_word=v) for p,v in sorted(retired.items())],
        cleared_noncolliding_decor=[dict(point=p,old_word=v) for p,v in sorted(cleared_decor.items())],
        changed_surface_columns=len(changed),
        traversal_budget=dict(baseline_routes=35,swimming_branches=1,gliding_branches=1,authored_routes=37,
            routes_with_jumps_or_gliding=8,ratio=8/37,
            definition='Three formal courses, four natural hops and one glide branch; swimming adds a separate nonjump route.'),
        native_live_verified=False,limits='Actual native envelope proven separately; final water collision, map, camera and chest placements require combined-binary checks.')
    world.mount_exploration=report
    return report
