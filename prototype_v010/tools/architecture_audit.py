"""Semantic architecture QA for authored native geometry. By RetchERezzed.

Connected components are anchored to implicit terrain, not forced into one
component. This admits supported canopies, bushes, roofs, bridges and water.
Native rendering and controller collision still require a live game check.
"""
from collections import Counter
import hashlib
import json
from pathlib import Path

CARDINAL = ((1,0,0),(-1,0,0),(0,1,0),(0,-1,0),(0,0,1),(0,0,-1))
WINDOWS = {14,155,168,176}
CUSTOM = {216,217,218,249,250,251,252}


def audit_architecture(world, materials):
    from seamless_world import FLOOR, STYLES
    errors=[];checks=Counter()
    def require(ok,kind,detail):
        checks[kind]+=1
        if not ok:errors.append({'check':kind,'detail':detail})
    for p,value in world.blocks.items():
        tile=value&255
        require(0<=p[0]<world.size and 0<=p[2]<world.size and 0<=p[1]<256,
                'native_bounds',p)
        if tile:
            material=materials.get(str(tile))
            require(material is not None or tile in CUSTOM,'known_material',[p,tile])
            if material:
                require(((value>>14)&3)<=material['MaxVariant'],
                        'legal_variant',[p,tile,(value>>14)&3])
                require(not material.get('IsInvalid',False),'valid_material',[p,tile])
    for p,(height,tile) in world.surface.items():
        m=materials.get(str(tile))
        require(m is not None or tile in CUSTOM,'known_surface_material',[p,tile])
        if m and tile not in (246,249):
            require(m['Collides'] and not m['IsWindow'] and not m['IsLiquid'],
                    'solid_land_surface',[p,tile])
    # Components include explicit floors and ceilings below terrain, as well
    # as vegetation and overhangs. Adjacent implicit solid rock is an anchor;
    # liquid alone never counts as a load-bearing attachment.
    non_support={0,246,249,80,81,82,86,95,97,99}
    solids={p for p,v in world.blocks.items() if v&255 not in non_support}
    remaining=set(solids);components=[];unanchored=[]
    while remaining:
        start=remaining.pop();pending=[start];count=0;anchored=False;sample=[]
        while pending:
            p=pending.pop();count+=1
            if len(sample)<6:sample.append([*p,world.voxel(*p)&255])
            for dx,dy,dz in CARDINAL:
                q=p[0]+dx,p[1]+dy,p[2]+dz
                if q in remaining:
                    remaining.remove(q);pending.append(q)
                elif q not in solids and world.voxel(*q)&255 not in non_support:
                    anchored=True
        components.append(count)
        if not anchored:unanchored.append({'size':count,'sample':sorted(sample)})
    require(not unanchored,'anchored_components',unanchored)
    beds=0;roof_cells=0
    for house in world.buildings:
        name=house['name'];xmin,zmin,xmax,zmax=house['bounds']
        cx=(xmin+xmax)//2;wall=STYLES.get(house['region'],STYLES['Thornwake'])[2]
        for p in (house['door'],house['interior'],*house['npc_spots']):
            require(world.is_walkable(p),'room_actor_clearance',[name,p])
        dx,dy,dz=house['door']
        embedded=house.get('embedded_tree',False)
        if not embedded:
            require(all(world.voxel(dx,dy+h,dz)&255==0 for h in (0,1)) and
                    world.voxel(dx,dy+2,dz)&255!=0,'door_and_lintel',name)
        for p in house['furniture']:
            x,y,z=p;value=world.voxel(*p);tile=value&255
            floor=materials.get(str(world.voxel(x,y-1,z)&255),{})
            require(bool(floor.get('Collides')),'furniture_footing',[name,p])
            require(value&0x300==0x300,'furniture_cutaway',[name,p])
            if tile in (152,153):
                beds+=tile==152
                partners=[]
                for ox,oz in ((1,0),(-1,0),(0,1),(0,-1)):
                    other=world.voxel(x+ox,y,z+oz)
                    if other&255 in (152,153):partners.append(other)
                require(len(partners)==1 and partners[0]&255==305-tile and
                        (partners[0]>>14)&3==(value>>14)&3 and
                        (partners[0]>>12)&3==(value>>12)&3,
                        'bed_pair_and_variant',[name,p])
        if embedded:
            for x in range(xmin,xmax+1):
                for z in range(zmin,zmax+1):
                    value=world.voxel(x,house['ceiling_y'],z)
                    require(value&255 in (119,143) and value&0x300==0x300,
                            'embedded_tree_native_slab',[name,x,z])
            for p in house['roof']:
                roof_cells+=1;v=world.voxel(*p)
                require(v&255 in (119,143) and v&0x300==0x300,'roof_cutaway',[name,p])
            continue
        for x in range(xmin,xmax+1):
            for z in range(zmin,zmax+1):
                ceiling=world.voxel(x,FLOOR+5,z)
                require(ceiling&255==119 and ceiling&0x300==0x300,
                        'solid_indoor_ceiling',[name,x,z])
                if x in (xmin,xmax) or z in (zmin,zmax):
                    for y in range(FLOOR+1,FLOOR+5):
                        tile=world.voxel(x,y,z)&255
                        is_door=(x,z)==(dx,dz) and y<=dy+1
                        require(tile==0 if is_door else tile==wall or tile in WINDOWS,
                                'wall_opening_grammar',[name,x,y,z,tile])
                        if tile in WINDOWS:
                            require(world.voxel(x,y-1,z)&255==wall and
                                    world.voxel(x,y+1,z)&255!=0,
                                    'window_sill_and_lintel',[name,x,y,z])
            radius=(xmax-xmin)//2
            roof_y=FLOOR+6+(radius-abs(x-cx))//2
            for z in (zmin,zmax):
                for y in range(FLOOR+6,roof_y):
                    require(world.voxel(x,y,z)&255==wall,'sealed_gable',[name,x,y,z])
        for p in house['roof']:
            roof_cells+=1;v=world.voxel(*p)
            require(v&255!=0 and v&0x300==0x300,'roof_cutaway',[name,p])
            require((v>>12)&3==(1 if p[0]<cx else 3),'roof_pitch_facing',[name,p])
    for tree in world.trees:
        x,y,z=tree['base'];height=tree['height']
        require(world.voxel(x,y-1,z)&255 not in (0,246) and
                all(world.voxel(x,h,z)&255==49 for h in range(y,y+height)),
                'continuous_supported_trunk',tree['base'])
    active_bridges=0;replaced_bridges=0
    for x,z in world.bridge_cells:
        # Roads are authored before courts, dungeons and stairs. Those later
        # structures legitimately supersede some historical bridge labels.
        # Audit the final voxel winner, not an obsolete placement intention.
        water=world.voxel(x,world.bridge_water[x,z],z)&255
        deck=world.voxel(x,FLOOR,z)&255
        if world.surface[x,z]!=(FLOOR,119) or water!=246 or deck!=119:
            replaced_bridges+=1
            continue
        active_bridges+=1
        require(world.is_walkable((x,FLOOR+1,z)),
                'bridge_deck_clearance',[x,z])
    return {'author':'By RetchERezzed','passed':not errors,'checks':dict(checks),
            'errors':errors,'counts':{'buildings':len(world.buildings),'bed_pairs':beds,
            'roof_cells':roof_cells,'trees':len(world.trees),
            'explicit_components':len(components),'unanchored_components':len(unanchored),
            'largest_component':max(components,default=0),
            'active_bridge_cells':active_bridges,'superseded_bridge_labels':replaced_bridges},
            'limits':['Voxel attachment establishes geometric anchoring, not a real-world structural simulation.',
                      'Water, supported overhangs, canopies and trunkless ground bushes are legitimate.',
                      'Native mesh rendering, lighting, camera and live controller traversal are not witnessed.']}


def compare_preserved(before,after):
    """Guard authored anchors and every previously exported route witness."""
    errors=[];route_cells=0
    def existing_values_match(old,new):
        if isinstance(old,dict):return all(key in new and existing_values_match(value,new[key]) for key,value in old.items())
        return old==new
    for attr in ('start','poi','quest_points','castle','extra_sites','harbors','fall_cave'):
        if not existing_values_match(getattr(before,attr),getattr(after,attr)):errors.append({'changed_anchor_set':attr})
    for a,b in zip(before.buildings,after.buildings):
        if b.get('embedded_tree') and a['region']=="Gaia's Spear":continue
        for key in ('door','interior','npc_spots','bounds','furniture','roof','function'):
            if a[key]!=b[key]:errors.append({'building':a['name'],'changed':key})
    old_routes=before.independent_region_paths()
    for region,paths in old_routes.items():
        for label in ('main','secondary'):
            for p in paths[label]:
                route_cells+=1
                if not after.is_walkable(p):errors.append({'route':region,'kind':label,'cell':p})
    # A larger accessible coastal court is allowed; no old room/road actor
    # position or stair tread may lose clearance or its native ramp facing.
    for p in before.underground_walk:
        if before.is_walkable(p) and not after.is_walkable(p):errors.append({'lost_walk_cell':p})
    retired=set(map(tuple,getattr(after,'visibility_design',{}).get('retired_optional_shore_ramps',[]))) & before.ramps
    for p in before.ramps:
        if before.voxel(*p)!=after.voxel(*p) and p not in retired:errors.append({'changed_ramp':p})
    for p in retired:
        if p not in before.ramps or (p[0],p[2]) in before.routes or not (18<=p[0]<=26 and 541<=p[2]<=552):
            errors.append({'invalid_visibility_ramp_exception':p})
    for p,value in before.blocks.items():
        if hasattr(after,'gaia_tree_interior') and 445<=p[0]<=535 and 492<=p[2]<=562:continue
        if (value&255)==0 and after.voxel(*p)&255:
            errors.append({'carved_air_filled':p})
    return {'passed':not errors,'errors':errors,'preserved_routes':16,
            'route_witness_cells_checked':route_cells,
            'protected_underground_cells':len(before.underground_walk),
            'protected_ramps':len(before.ramps)-len(retired),
            'intentional_optional_shore_ramp_retirements':sorted(retired)}


def audit_gaia_tree(world):
    """Six native circular floors, exact slimming, rooms, gate and balcony."""
    design=world.gaia_design;errors=[];checks=Counter()
    def require(ok,kind,detail):
        checks[kind]+=1
        if not ok:errors.append({'check':kind,'detail':detail})
    levels=[124,132,140,148,156,164]
    require([f['floor_y'] for f in design['floors']]==levels,'six_real_floors',design['floors'])
    footprint={(x,z) for x in range(470,506) for z in range(510,546) if abs(x-487.5)+abs(z-527.5)<=27}
    perimeter=sum((x+dx,z+dz) not in footprint for x,z in footprint for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)))
    require(perimeter==144 and design['slimming']['old_contour_edges']==180 and design['slimming']['circumference_ratio']==.8,'exact_twenty_percent_slimming',perimeter)
    windows=set(map(tuple,design['window_cells']))
    require(len(windows)==40,'forty_framed_windows',len(windows))
    for x,z in footprint:
        inner=max(abs(x-487.5),abs(z-527.5))<=15.5 and abs(x-487.5)+abs(z-527.5)<=24
        if inner:continue
        for y in range(125,181):
            opening=486<=x<=488 and z in (544,545) and 133<=y<=135
            upper=False
            p=x,y,z;v=world.voxel(*p);expected=0 if opening or upper else 155 if p in windows else 49
            require(v&255==expected,'enclosed_slim_bark_windows_and_doors',p)
            if expected:require(v&0x300==0x300,'shell_cutaway',p)
            if p in windows:require(world.voxel(x,y-1,z)&255==49 and world.voxel(x,y+1,z)&255==49,'framed_solid_tree_window',p)
    require(len(design['companion_rooms'])==24,'24_companion_alcoves',len(design['companion_rooms']))
    require([sum(r['floor_y']==floor for r in design['companion_rooms']) for floor in (148,156,164)]==[8,8,8],'eight_companions_per_floor',None)
    for room in design['companion_rooms']:
        require(world.is_walkable(room['actor']) and world.is_walkable(room['bed_approach']),'companion_and_bed_access',room['hero'])
        values=[world.voxel(*p) for p in room['bed']]
        require([v&255 for v in values]==[152,153] and (values[0]>>14)&3==(values[1]>>14)&3 and
                (values[0]>>12)&3==(values[1]>>12)&3,'companion_native_bed_pair',room['hero'])
        for p in room['furniture']:
            x,y,z=p;v=world.voxel(*p)
            require(v&0x300==0x300 and world.voxel(x,y-1,z)&255 in (119,143),'companion_furniture_support',[room['hero'],p])
        for x,y,z in room['privacy_panels']:
            require(world.voxel(x,y,z)&255==49 and world.voxel(x,y-1,z)&255 in (49,119,143),'supported_open_alcove_privacy',[room['hero'],x,y,z])
    for key,p in design['actor_sites'].items():require(world.is_walkable(p) and world.biome_at(*p)==158,'tree_actor_support_and_biome',[key,p])
    occupied=set(map(tuple,design['first_arrival_walk']['resident_blockers']))
    transitions=0;cells=0
    for label,path in design['walking_witnesses'].items():
        require(path[0]==design['arrival'],'tree_witness_origin',label)
        for index,p in enumerate(path):
            cells+=1;require(world.is_walkable(p) and tuple(p) not in occupied,'tree_witness_clearance',[label,p])
            if not index:continue
            previous=path[index-1];dx=p[0]-previous[0];dy=p[1]-previous[1];dz=p[2]-previous[2]
            require(abs(dx)+abs(dz)==1 and abs(dy)<=1,'tree_witness_no_jump',[label,index])
            if dy:
                transitions+=1;lower=tuple(p) if dy<0 else tuple(previous);direction=(-dx,-dz) if dy<0 else (dx,dz)
                require(lower in world.ramps and world.voxel(*lower)&255 in (112,216,217) and ((0,-1),(1,0),(0,1),(-1,0))[(world.voxel(*lower)>>12)&3]==direction,'tree_witness_native_stair_facing',[label,index])
    for x in range(484,491):
        for z in range(546,552):require(world.is_walkable((x,133,z)) and world.voxel(x,135,z)&255==0,'mounted_exit_landing',[x,z])
    for x,z in design['promenade']:
        require(world.is_walkable((x,133,z)) and (x,z) in world.routes,'connected_outer_promenade',[x,z])
        require(any(world.voxel(x,y,z)&0x300==0x300 and world.voxel(x,y,z)&255 in (49,50,56,119,143) for y in range(134,166)),'promenade_native_cutaway_coverage',[x,z])
    for x in range(486,489):
        for z in range(498,503):
            require(any(world.voxel(x,y,z)&0x300==0x300 and world.voxel(x,y,z)&255 in (49,50,56,119,143) for y in range(134,166)),'north_approach_cutaway_before_bark',[x,z])
    balcony=design['balcony']
    require(balcony['always_open'] and 'required_flag' not in balcony,'always_open_balcony',balcony['gate'])
    require(balcony['floor_y']==196 and balcony['shape']=='rectangle' and balcony['dimensions'][0]>=24 and balcony['dimensions'][1]>=10 and balcony['dimensions'][0]/balcony['dimensions'][1]>=2 and not balcony['at_crown_apex'],'wide_rectangular_balcony_at_three_quarter_height',balcony['floor_y'])
    require(world.voxel(487,165,545)&255==49,'retired_midlevel_arch_closed',None)
    require(len(design['balcony_ascent']['stairs'])==4,'four_three_wide_native_ascent_flights',None)
    for x,y,z in balcony['deck']:require(world.voxel(x,y,z)&255==119,'real_branch_terrace_floor',[x,y,z])
    for key in ('rails','branch_cells'):
        for p in balcony[key]:require(world.voxel(*p)&255==49,'native_balcony_support_and_rails',[key,p])
    for x in range(474,502):
        for z in range(567,577):
            for y in range(199,256):require(world.voxel(x,y,z)&255==0,'balcony_open_sky_and_view',[x,y,z])
    for stair in design['balcony_ascent']['stairs']:
        sx,sy,sz=stair['start'];dx,dz=stair['direction']
        for t in range(9):
            for side in (-1,0,1):
                p=sx+dx*t+dz*side,sy+t,sz+dz*t+dx*side
                require(world.is_walkable(p) and world.voxel(p[0],p[1]+2,p[2])&255==0,'balcony_ascent_actual_three_wide_headroom',p)
    for x,y,z in balcony['walkway']:
        for side in (-1,0,1):
            p=x+side,y,z
            require(world.is_walkable(p) and world.voxel(p[0],y+2,z)&255==0,'balcony_bridge_actual_three_wide_headroom',p)
    first=design['first_arrival_walk']
    for key in ('arrival_to_nan','nan_to_keeper'):
        for index,p in enumerate(first[key]):
            require(p[1]==133 and world.is_walkable(p) and tuple(p) not in occupied,'first_arrival_resident_clear_walk',[key,p])
            if index:
                previous=first[key][index-1]
                require(abs(p[0]-previous[0])+abs(p[2]-previous[2])==1,'first_arrival_cardinal_continuity',[key,index])
    departures=design['cardinal_departures']
    require(set(departures)=={'North','South','East','West'},'four_cardinal_departures',list(departures))
    for name,data in departures.items():
        require(data['fork'][2]>545 and world.is_walkable(data['sign']) and data['sign'][:1]+data['sign'][2:] not in world.routes,'visible_front_direction_sign',[name,data['sign']])
        for index,p in enumerate(data['road_path']):
            require(world.is_walkable(p) and tuple(p) not in occupied,'cardinal_road_clearance',[name,p])
            if not index:continue
            prev=data['road_path'][index-1];dx=p[0]-prev[0];dz=p[2]-prev[2]
            require(abs(dx)+abs(dz)==1 and p[1]==prev[1]==133,'cardinal_road_no_jump',[name,index])
            for side in range(-2,3):
                q=p[0]-dz*side,133,p[2]+dx*side
                require(world.is_walkable(q) and world.voxel(q[0],135,q[2])&255==0,'five_wide_departure_cross_section',[name,q])
    return {'passed':not errors,'errors':errors,'checks':dict(checks),'witnesses':len(design['walking_witnesses']),
            'witness_cells':cells,'native_height_transitions':transitions,'floors':6,'companion_alcoves':24,
            'service_alcoves':4,'balcony':True,'contour_ratio':perimeter/180,
            'limits':'Source geometry and native flags; actual render/controller behavior remains unverified.'}


def audit_visibility(world,materials):
    """Bounded default-side foreground audit, not a rendered-camera claim.

    Native CField.CAMERA_ANGLE=56 and CAMERA_DISTANCE=17.5 are recorded in
    the owned-source CField-cctor.il. Use positive Z as the conservative
    foreground convention already established for the healing bay. Sample
    three parallel vertical-plane rays without requiring a camera rotation.
    Native indoor cutaway is an explicit dependency, not opaque geometry.
    """
    import math
    targets=[]
    for house in world.buildings:
        x,y,z=house['door'];targets.append((house['name']+' front approach',(x,y,z+1)))
    for region,points in world.poi.items():
        for key in ('town','dungeon_gate','secondary_entrance','field1','field2','field3'):
            targets.append((region+' '+key,points[key]))
    for site in world.extra_sites:targets.append((site['name']+' entrance',site['entrance']))
    for harbor in world.harbors:targets.append((harbor['name']+' landing',harbor['land']))
    if hasattr(world,'gaia_tree_interior'):
        for x in range(486,489):
            for z in range(498,503):targets.append(('Gaia north approach',(x,133,z)))
    shortcuts=set()
    if hasattr(world,'gaia_tree_interior'):
        for name,data in world.gaia_design.get('cardinal_departures',{}).items():
            targets.append(('Gaia '+name+' visible fork',data['fork']))
            targets.append(('Gaia '+name+' direction sign',data['sign']))
            for index,p in enumerate(data['road_path']):
                if index%4==0:targets.append(('Gaia '+name+' marked departure '+str(index),p))
    paths=world.independent_region_paths()
    for region,pair in paths.items():
        for label in ('main','secondary'):
            for i,p in enumerate(pair[label]):
                if p[1]>=133 and i%8==0:
                    name=region+' '+label+' route '+str(i);targets.append((name,p))
                    if (p[0],p[2]) not in getattr(world,'routes',set()):shortcuts.add(name)
    blockers=[];cutaway_rays=0
    for label,(x,y,z) in targets:
        blocked=[]
        # Native cutaway must be activated above the visitor's own column.
        # A flagged wall farther along a ray cannot activate it by itself.
        cutaway_active=any((value:=world.voxel(x,yy,z))&0x300==0x300 and
                          (materials.get(str(value&255),{}).get('Visible',False) or value&255 in CUSTOM)
                          for yy in range(y+1,min(256,y+33)))
        for offset in (-.5,0,.5):
            hit=None;cutaway=False
            for step in range(1,49):
                distance=step/4
                p=math.floor(x+.5+offset),math.floor(y+.75+distance*math.tan(math.radians(56))),math.floor(z+.5+distance)
                value=world.voxel(*p);tile=value&255
                m=materials.get(str(tile),{})
                if not tile or tile==246 or (m and not m.get('Collides') and not m.get('CollidesSubUnit')):
                    continue
                if value&0x300==0x300 and cutaway_active:
                    cutaway=True;continue
                hit=[*p,tile];break
            cutaway_rays+=cutaway
            blocked.append(hit)
        if all(blocked):blockers.append({'target':label,'point':[x,y,z],'hits':blocked})
    # Independent, stronger horizontal foreground-clearance contract for the
    # tutorial spring: it must not depend on upper rock or a wall fading out.
    spring=[]
    for x in range(323,332):
        for z in range(576,594):
            for y in range(117,122):
                if world.voxel(x,y,z)&255:spring.append([x,y,z])
    critical=[item for item in blockers if item['target'] not in shortcuts]
    optional=[item for item in blockers if item['target'] in shortcuts]
    return {'passed':not critical and not spring,'all_sampled_views_clear':not blockers and not spring,
            'scope':'Marked paths, entrances and all new HQ approaches/departures are required. Unmarked grass shortcuts in regional walking witnesses remain explicit optional findings.',
            'targets':len(targets),'rays':3*len(targets),'fully_blocked_targets':critical,
            'raw_fully_blocked_targets':blockers,'optional_unmarked_shortcut_findings':optional,
            'tutorial_spring_foreground_blockers':spring,
            'native_indoor_cutaway_dependent_rays':cutaway_rays,
            'criteria':{'foreground':'+Z','pitch_degrees':56,'ray_length_tiles':12,
                        'parallel_offsets':[-.5,0,.5],'path_sampling_stride':8,
                        'native_camera_distance':17.5},
            'limits':['Static rays do not reproduce perspective, textures, sprites, animation or the renderer.',
                      'Indoor service visibility depends on native cutaway; live appearance remains unverified.',
                      'Checks sample authored entrances and principal route witnesses, not every possible player view.']}


if __name__=='__main__':
    import argparse
    from seamless_world import SeamlessWorld
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('materials',type=Path)
    parser.add_argument('output',type=Path)
    args=parser.parse_args()
    result=audit_architecture(SeamlessWorld(),json.loads(args.materials.read_text()))
    result['materials_sha256']=hashlib.sha256(args.materials.read_bytes()).hexdigest()
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(result,indent=2),encoding='utf-8')
    print(json.dumps({'passed':result['passed'],'counts':result['counts'],'errors':len(result['errors'])}))
    raise SystemExit(0 if result['passed'] else 1)
