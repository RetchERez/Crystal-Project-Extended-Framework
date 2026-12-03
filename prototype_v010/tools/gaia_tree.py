"""Gaia's Spear is one inhabited giant tree. By RetchERezzed.

Six actual connected native floors, including a basement. The octagon
approximates a circular trunk using the game's cardinal voxel grammar.
"""
import json
import math
from collections import deque

LEVELS=(124,132,140,148,156,164)
TRUNK_BOUNDS=(470,510,505,545)
TRUNK_CENTER=(487.5,527.5)


def trunk_contains(x,z,inner=False):
    dx,dz=abs(x-487.5),abs(z-527.5)
    return max(dx,dz)<=(15.5 if inner else 17.5) and dx+dz<=(24 if inner else 27)


def promenade_distance(x,z):
    dx,dz=abs(x-487.5),abs(z-527.5)
    return max(dx,dz,(dx+dz)*17.5/27)


def crown_contains(x,y,z):
    """One rounded mature crown; no foreground slice or separate flat collar."""
    if not 150<=y<=220 or (y<173 and trunk_contains(x,z)):return False
    north=((x-487.5)/6)**2+((z-500.5)/4)**2
    if north<=1:
        lower=159+round(2*math.sin((x-487.5)/3))+int(2*abs(z-500.5)/4)
        if lower<=y<=189+int(2*(1-north)):return True
    dx,dz=x-487.5,(z-527.5)/.96
    angle=math.atan2(dz,dx)
    radius=38.5+1.1*math.sin(3*angle+.4)+.6*math.sin(5*angle-1)
    radial=math.hypot(dx,dz)/radius
    if radial>1:return False
    half_height=32*math.sqrt(max(0,1-radial*radial))
    lower=188-half_height
    if 21<=promenade_distance(x,z)<=23:lower=min(lower,164)
    return lower<=y<=188+half_height


def contour_edges(columns):
    return sum((x+dx,z+dz) not in columns for x,z in columns for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)))


def build_gaia_tree(world):
    from seamless_world import AIR_WORD, CANON, FLOOR, GAIA, word
    cx,cz=GAIA;levels=LEVELS
    old=[b for b in world.buildings if b['region']=="Gaia's Spear"]
    # Remove only the four former separate HQ houses. Every other settlement
    # and the starter cave are outside this local authoring footprint.
    for house in old:
        x0,z0,x1,z1=house['bounds']
        for x in range(x0-1,x1+2):
            for z in range(z0-1,z1+2):
                world.building_footprint.discard((x,z))
                world.surface[x,z]=(FLOOR,122 if (x,z) in world.routes else 17)
                for y in range(FLOOR,FLOOR+16):world.blocks.pop((x,y,z),None)
    footprint={(x,z) for x in range(470,506) for z in range(510,546) if trunk_contains(x,z)}
    room={(x,z) for x,z in footprint if trunk_contains(x,z,True)}
    shell=footprint-room
    window_cells=[]
    for x,z in footprint:
        world.building_footprint.add((x,z));world.surface[x,z]=(FLOOR,119)
        for y in range(levels[0],181):
            if (x,z) in shell or y>=173:
                value=word(49,indoor=True)
            elif y in (*levels,172):
                value=word(119,indoor=True)
            else:value=AIR_WORD
            world.blocks[x,y,z]=value
        for floor in levels:
            if (x,z) in room:world.underground_walk.add((x,floor+1,z))
    for floor in levels[1:]:
        panels=[(x,floor+3,z) for x in (480,495) for z in (510,545)]
        panels.extend((x,floor+3,z) for x in (470,505) for z in (520,535))
        for p in panels:world.blocks[p]=word(155,indoor=True);window_cells.append(p)
    # Sole exterior opening: broad enough for mounted entry/exit. The other
    # four floors and basement have a complete enclosing native bark shell.
    for x in range(486,489):
        for z in (544,545):
            for y in range(133,136):world.blocks[x,y,z]=AIR_WORD
            world.underground_walk.add((x,133,z))
    for x in range(484,491):
        for z in range(546,552):
            world.surface[x,z]=(FLOOR,122)
            for y in range(133,137):world.blocks.pop((x,y,z),None)
            world.routes.add((x,z))
    # The south landing rejoins the existing east road outside the bark.
    world._road([(487,551),(487,556),(512,556),(512,527),(552,527)],1)
    retired_stubs=[];promenade=[]
    for x in range(cx-29,cx+30):
        for z in range(cz-29,cz+30):
            distance=promenade_distance(x,z)
            landing=484<=x<=490 and 544<=z<=551
            if 17.5<distance<21 and (x,z) in world.routes and not landing:
                world.routes.remove((x,z));world.surface[x,z]=(FLOOR,17)
                retired_stubs.append((x,z))
            if 21<=distance<=23:
                world.surface[x,z]=(FLOOR,122);world.routes.add((x,z));promenade.append((x,z))
    # Four broad departures begin in the visible front clearing. The north
    # road first travels east, outside the foreground trunk and canopy, then
    # joins the existing northern spine. Regional roads are not redesigned.
    from seamless_world import line
    departure_specs={
        'North':{'polyline':[(500,556),(530,556),(530,527),(552,527),(552,477)],
                 'sign':(500,133,559),'hint':'North: Thornwake, Glasswind and the northern roads. Follow the east-side bypass around Gaia.'},
        'East':{'polyline':[(500,556),(552,556)],
                'sign':(507,133,559),'hint':'East: the eastern road network. Join the broad spine beyond Gaia.'},
        'West':{'polyline':[(487,556),(452,556),(452,580)],
                'sign':(477,133,559),'hint':'West: Lantern Court. This road meets the town approach.'},
        'South':{'polyline':[(487,556),(487,580),(552,580),(552,630)],
                 'sign':(490,133,562),'hint':'South: Emberfall, Gloamfen and Sunchasm by the southern road network.'},
    }
    for name,data in departure_specs.items():
        world._road(data['polyline'],2)
        centerline=[];columns=set()
        for a,b in zip(data['polyline'],data['polyline'][1:]):
            part=list(line(a,b));centerline.extend(part if not centerline else part[1:])
            for x,z in part:
                columns.update((x+dx,z+dz) for dx in range(-2,3) for dz in range(-2,3))
        for p in columns:world.surface[p]=(FLOOR,122)
        data.update(label=name,width=5,fork=(*data['polyline'][0][:1],133,data['polyline'][0][1]),
                    join=(*data['polyline'][-1][:1],133,data['polyline'][-1][1]),
                    road_path=[(x,133,z) for x,z in centerline],
                    bounds=(min(x for x,z in columns),min(z for x,z in columns),max(x for x,z in columns),max(z for x,z in columns)))
    # Buttresses rise from their own ground footing and stop before paths.
    # Short articulated limbs join the bark to the large irregular canopy.
    woody_details=set()
    root_recipes=((487,510,0,-1),(470,520,-1,0),(470,535,-1,0),
                  (505,520,1,0),(505,535,1,0),
                  (478,545,-1,1),(497,545,1,1))
    for sx,sz,dx,dz in root_recipes:
        for t in range(7):
            x,z=sx+dx*t,sz+dz*t
            if (x,z) in world.routes or (x,z) in room:continue
            for y in range(133,133+max(1,4-t//2)):
                p=x,y,z
                if p in window_cells:continue
                world.blocks[p]=word(49,indoor=True);woody_details.add(p)
    limb_recipes=((470,522,-1,0),(505,533,1,0),(482,510,0,-1),(493,545,0,1))
    for sx,sz,dx,dz in limb_recipes:
        for t in range(7):
            x,z=sx+dx*t,sz+dz*t;y=177+(t if dx else (3*t)//2)
            for yy in range(y-2,y+1):
                p=x,yy,z;world.blocks[p]=word(49,indoor=True);woody_details.add(p)
    # Upper boughs carry the user's wider oak-like crown. Existing lower
    # roots, windows, rooms and the southern terrace remain unchanged.
    for sx,sz,dx,dz in limb_recipes[:3]:
        for t in range(7,13):
            x,z=sx+dx*t,sz+dz*t;y=177+(t if dx else (3*t)//2)
            for yy in range(y-2,y+1):
                p=x,yy,z;world.blocks[p]=word(49,indoor=True);woody_details.add(p)
    floors=[]
    for index,y in enumerate(levels):
        floors.append({'label':('B1 Storage and workshop','G Nan and Concord hall',
                                '1 Services and free inn','2 Companion commons',
                                '3 Companion commons','4 Companion commons')[index],
                       'floor_y':y,'ceiling_y':y+8,'interior_columns':len(room)})
    stairs=[]
    for index,floor in enumerate(levels[:-1]):
        west=index%2==0
        start=(480,floor+1,532) if west else (495,floor+1,523)
        direction=(0,-1) if west else (0,1)
        world._site_stairs(start,direction,8,ascending=True)
        end=(start[0],floor+9,start[2]+direction[1]*8)
        stairs.append({'from_floor':floor,'to_floor':floor+8,'start':start,
                       'end':end,'width':3,'direction':direction})
        # Include all supported stair cells in the ordinary candidate graph.
        for t in range(9):
            for side in (-1,0,1):
                p=(start[0]+side,floor+1+t,start[2]+direction[1]*t)
                world.underground_walk.add(p)
    def put(x,y,z,tile,variant=0,facing=0):
        world.blocks[x,y,z]=word(tile,facing=facing,indoor=True,variant=variant)
        return x,y,z
    # Basement benches, storage and lamps sit against the perimeter, leaving
    # the complete central great room and both landing approaches open.
    basement_furniture=[]
    for x,z,t in ((476,518,194),(477,518,156),(478,518,156),
                  (497,518,195),(498,518,195),(499,518,150),
                  (476,537,150),(477,537,151),(499,537,195),
                  (477,515,215),(497,540,215)):
        basement_furniture.append(put(x,125,z,t))
    # Nan's reception uses a generous circular floor rather than house walls.
    reception_furniture=[]
    for x,z,t in ((483,526,156),(484,526,156),(485,526,156),
                  (492,525,150),(492,526,151),(476,517,215),(499,538,215)):
        reception_furniture.append(put(x,133,z,t))
    for x in (483,484,485):
        for z in (519,520):reception_furniture.append(put(x,133,z,156))
    for x,z,t in ((482,519,151),(486,519,215),(499,536,194),(500,536,150),
                  (486,541,156),(487,541,156),(488,541,156),(490,541,215)):
        reception_furniture.append(put(x,133,z,t))
    actor_sites={'HS_HeadquartersSteward':(487,133,529),
                 'HS_OriginGuide':(490,133,529)}
    service_specs=((480,519,'workshop'),(495,519,'office'),
                   (495,535,'shop'),(480,535,'inn'))
    fixture_specs={
        'workshop':((-4,-3,194),(-3,-3,156),(3,-4,150),(2,-4,150),(-4,3,215),(4,3,195)),
        'office':((-4,-4,151),(-3,-4,151),(-2,-4,151),(3,-3,156),(2,-3,156),(3,-4,150),(-4,3,215)),
        'shop':((2,-2,156),(3,-2,156),(4,-2,156),(-4,-4,150),(-3,-4,150),(2,-4,151),(-4,3,215)),
        'inn':((-4,-3,152),(-4,-2,153),(-1,-3,152),(-1,-2,153),(3,-3,152),(3,-2,153),(3,1,156),(3,-4,150),(-4,3,215)),
    }
    service_rooms=[]
    for index,(x,z,function) in enumerate(service_specs):
        house=old[index];bounds=(x-4,z-4,x+4,z+4)
        furniture=[put(x+dx,141,z+dz,t) for dx,dz,t in fixture_specs[function]]
        # Flush native rugs distinguish the four open service alcoves.
        for xx in range(x-4,x+5):
            for zz in range(z-4,z+5):world.blocks[xx,140,zz]=word(143,indoor=True,variant=1)
        record={**house,'bounds':bounds,'function':function,'floor_y':140,
                'ceiling_y':148,'embedded_tree':True,'open_alcove':True,
                'door':(x,141,z+4),'interior':(x,141,z+1),
                'npc_spots':[(x-2,141,z),(x+1,141,z+2),(x-2,141,z+2)],
                'furniture':furniture,'roof':[(xx,148,zz) for xx in range(x-4,x+5) for zz in range(z-4,z+5)]}
        world.buildings[world.buildings.index(house)]=record
        service_rooms.append(record)
        suffix=('Weapons','Armor','Items','Inn')[index]
        actor_sites['THS_GaiaUpgrade_'+suffix]=(x+1,141,z)
    actor_sites['HS_ClassTrainer']=(493,141,520)
    actor_sites['HS_AppearanceKeeper']=(493,141,536)
    # Eight individually furnished, partly screened perimeter alcoves on each
    # of three upper circular floors. Their fronts face the central commons.
    # They are private spaces within the commons, not a grid of closed boxes.
    bays=[(480,515),(495,515),(500,520),(500,535),
          (495,540),(480,540),(475,535),(475,520)]
    heroes=json.loads((CANON/'HERO_ROSTER_CANONICAL.json').read_text(encoding='utf-8'))
    heroes=sorted(heroes,key=lambda h:([9,4].index(h['job_id']) if h['job_id'] in (9,4) else 2+heroes.index(h)))
    companion_rooms=[]
    for index,hero in enumerate(heroes):
        floor=(148,156,164)[index//8];x,z=bays[index%8];y=floor+1
        facing=0 if z==515 else 1 if x==500 else 2 if z==540 else 3
        def rotate(dx,dz):return ((dx,dz),(-dz,dx),(-dx,-dz),(dz,-dx))[facing]
        def local(dx,dz,h=0):
            dx,dz=rotate(dx,dz);return x+dx,y+h,z+dz
        furniture=[put(*local(-1,-1),152,index%4),put(*local(-1,0),153,index%4),
                   put(*local(1,-1),150),put(*local(1,1),215)]
        privacy=[]
        for dx in range(-2,3):
            for h in (0,1):privacy.append(put(*local(dx,-2,h),49))
        for dz in (-1,0):privacy.append(put(*local(-2,dz),49))
        # Carpet stays flush, and the approach to every bed remains open.
        for xx in range(x-2,x+3):
            for zz in range(z-2,z+3):world.blocks[xx,floor,zz]=word(143,indoor=True,variant=1)
        spot=local(0,1);key=f"HS_GaiaCompanion_{hero['job_id']:02}"
        actor_sites[key]=spot
        companion_rooms.append({'name':hero['name']+"'s alcove",'hero':hero['name'],
                                'job_id':hero['job_id'],'floor_y':floor,'open_alcove':True,
                                'bounds':(x-2,z-2,x+2,z+2),'actor':spot,
                                'bed':[furniture[0],furniture[1]],
                                'bed_approach':local(0,-1),'furniture':furniture,
                                'privacy_panels':privacy,'open_front':local(0,2)})
    communal_furniture={124:basement_furniture,132:reception_furniture}
    for floor in (148,156,164):
        communal=[]
        for x in (485,486):
            for z in (522,523):communal.append(put(x,floor+1,z,156))
        for x in (488,489):
            for z in (533,534):communal.append(put(x,floor+1,z,156))
        for x,z,t in ((484,522,151),(488,522,215),(491,533,150),
                      (487,535,215),(483,517,151),(484,517,150)):
            communal.append(put(x,floor+1,z,t))
        communal_furniture[floor]=communal
    # Four compact switchbacks climb inside the crown. These are circulation
    # landings rather than additional inhabited floors; residents stay fixed.
    ascent_stairs=[];ascent_landings=[]
    for index in range(4):
        floor=164+8*index
        landing_z=521 if index%2==0 else 529
        for x in range(478,498):
            for z in range(landing_z-2,landing_z+3):
                p=x,floor+8,z;world.blocks[p]=word(119,indoor=True);ascent_landings.append(p)
                for y in range(floor+9,floor+12):world.blocks[x,y,z]=AIR_WORD
                world.underground_walk.add((x,floor+9,z))
    for index in range(4):
        floor=164+8*index;west=index%2==0
        start=(480,floor+1,529) if west else (495,floor+1,521)
        direction=(0,-1) if west else (0,1)
        world._site_stairs(start,direction,8,ascending=True)
        end=(start[0],floor+9,start[2]+direction[1]*8)
        ascent_stairs.append({'from_floor':floor,'to_floor':floor+8,'start':start,
                             'end':end,'width':3,'direction':direction})
    # A broad path emerges three-quarters up the tree, projecting south into a
    # wide rectangular open balcony. The old middle-height arch is retired.
    balcony_gate=(487,197,529)
    balcony_deck=[];balcony_rails=[];balcony_branch=[]
    path_columns={(x,z) for x in range(486,489) for z in range(529,567)}
    deck_columns={(x,z) for x in range(473,503) for z in range(566,578)}
    for x,z in sorted(path_columns|deck_columns):
        world.blocks[x,196,z]=word(119,indoor=True);balcony_deck.append((x,196,z))
        for y in range(197,200):world.blocks[x,y,z]=AIR_WORD
        world.underground_walk.add((x,197,z))
    for x,z in sorted(deck_columns):
        edge=x in (473,502) or z==577 or (z==566 and not 486<=x<=488)
        if edge:
            for y in (197,198):balcony_rails.append(put(x,y,z,49))
    for z in range(532,566):
        for x in (485,489):
            for y in (196,197,198):balcony_rails.append(put(x,y,z,49))
    for z in range(532,578):
        for x in range(485,491):
            for y in (194,195):balcony_branch.append(put(x,y,z,49))
    # Transverse timber beams distribute the broad east/west gathering deck
    # into the central continuous branch beam; the open middle stays clear.
    for x in range(473,503):
        for z in (568,569,574,575):
            for y in (194,195):
                p=x,y,z;world.blocks[p]=word(49,indoor=True)
                if p not in balcony_branch:balcony_branch.append(p)
    balcony_furniture=[]
    for x,facing in ((475,3),(500,1)):
        for z in range(570,575):balcony_furniture.append(put(x,197,z,62,facing=facing))
    for x,z,t in ((477,572,156),(478,572,156),(497,572,156),(498,572,156),
                  (475,568,215),(500,568,215),(475,575,215),(500,575,215)):
        balcony_furniture.append(put(x,197,z,t))
    # Continuous outer bark columns carry the large crown, with a solid cap
    # above the upper room. All structural crown vertices use indoor cutaway.
    crown=0;crown_min=[1024,256,1024];crown_max=[0,0,0]
    for x in range(446,531):
        for z in range(487,569):
            for y in range(150,221):
                if not crown_contains(x,y,z):continue
                p=x,y,z
                if p in world.blocks:continue
                cluster=math.sin((x-487.5+5*math.sin((z-527.5)/12))/9)+.7*math.cos((z-527.5)/11+y/19)
                world.blocks[p]=word(50 if cluster>.1 else 56,indoor=True);crown+=1
                for axis,value in enumerate(p):crown_min[axis]=min(crown_min[axis],value);crown_max[axis]=max(crown_max[axis],value)
    trunk_base=(470,125,527)
    world.trees.append({'region':"Gaia's Spear",'base':trunk_base,'height':56,
                        'crown_cells':crown,'hollow':True,'crown_center':(487.5,190,527.5)})
    keeper=(491,133,549)
    gift={'keeper':keeper,'biome':158,
          'exit_bounds':{'XNeg':485.5,'YNeg':132.75,'ZNeg':546.0,'XPos':489.5,'YPos':135.5,'ZPos':548.0},
          'inside_bounds':{'XNeg':485.5,'YNeg':132.75,'ZNeg':542.0,'XPos':489.5,'YPos':135.5,'ZPos':544.5}}
    walk_targets=[*actor_sites.values(),keeper,(487,133,546),
                  *(r['bed_approach'] for r in companion_rooms),
                  *((487,y+1,527) for y in levels)]
    world.gaia_design={'name':"Gaia's Spear, the inhabited First Tree",'bounds':(445,492,535,562),
                       'trunk_bounds':TRUNK_BOUNDS,'trunk_center':TRUNK_CENTER,'window_cells':window_cells,
                       'tree_base':trunk_base,'tree_height':56,'tree_crown_cells':crown,
                       'tree_top_y':crown_max[1],'floors':floors,'stairs':stairs,
                       'crown_bounds':(*crown_min,*crown_max),
                       'promenade':promenade,'retired_radial_stubs':retired_stubs,
                       'cardinal_departures':departure_specs,
                       'bark_details':sorted(woody_details),
                       'balcony_ascent':{'stairs':ascent_stairs,'landings':ascent_landings,'floor_y':196,'inhabited_floors_added':0,'purpose':'Circulation to the three-quarter-height branch balcony'},
                       'balcony':{'floor_y':196,'bounds':(473,566,502,577),
                                  'gate':balcony_gate,'entry_arch':balcony_gate,'always_open':True,
                                  'arrival':(487,197,568),'viewpoint':(488,197,575),
                                  'deck':balcony_deck,'rails':balcony_rails,
                                  'branch_cells':balcony_branch,'furniture':balcony_furniture,
                                  'open_sky_bounds':(474,567,501,576),'walkway_width':3,'dimensions':(30,12),'shape':'rectangle','walkway':[(487,197,z) for z in range(529,568)],'at_crown_apex':False,'relative_height':(196-132)/(220-132),'leaf_tunnel_height':3},
                       'door':(487,133,545),'door_width':3,'door_clearance':3,
                       'arrival':(487,133,534),'actor_sites':actor_sites,
                       'companion_rooms':companion_rooms,'service_rooms':service_rooms,
                       'basement_furniture':basement_furniture,
                       'reception_furniture':reception_furniture,
                       'communal_furniture':communal_furniture,
                       'quintar_gift':gift,'walk_targets':walk_targets,
                       'inn_building_index':3,'gardens':[],
                       'outdoor_decor':[],'porch_lamps':[],
                       'camera_validation':'Native indoor slabs and bark/crown carry cutaway flags; live camera appearance not witnessed.'}
    world.gaia_tree_interior={'nan':actor_sites['HS_HeadquartersSteward'],
                              'arrival':world.gaia_design['arrival'],
                              'door':world.gaia_design['door'],'keeper':keeper,
                              'exit_trigger':(487,133,546),'exit_bounds':gift['exit_bounds'],
                              'inside_bounds':gift['inside_bounds'],'biome':158}
    # Export real no-jump walking witnesses. Other residents are treated as
    # blockers, so a route may not quietly pass through another companion.
    animal_site=(keeper[0]-1,keeper[1],keeper[2])
    occupied=set(actor_sites.values())|{keeper,animal_site}|{data['sign'] for data in departure_specs.values()}
    world.gaia_design['quintar_gift']['animal_site']=animal_site
    candidates={p for p in world.walk_positions()
                if 445<=p[0]<=554 and 475<=p[2]<=632 and 125<=p[1]<=197}-occupied
    start=world.gaia_design['arrival'];previous={start:None};queue=deque([start])
    while queue:
        p=queue.popleft();x,y,z=p
        for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
            for dy in (0,-1,1):
                q=x+dx,y+dy,z+dz
                if q not in candidates or q in previous:continue
                if dy:
                    lower=q if dy<0 else p
                    if lower not in world.ramps:continue
                    tread=world.voxel(*lower)
                    if tread&255 not in (112,216,217):continue
                    facing=(tread>>12)&3
                    if ((0,-1),(1,0),(0,1),(-1,0))[facing]!=((-dx,-dz) if dy<0 else (dx,dz)):continue
                previous[q]=p;queue.append(q)
    if any((x,133,z) not in previous for x,z in promenade if (x,133,z) not in occupied):
        raise ValueError('An exterior promenade segment is not connected to the main entrance')
    def witness(goals):
        reached=[p for p in goals if p in previous]
        if not reached:raise ValueError('Unreachable giant-tree destination: '+str(goals))
        end=min(reached,key=lambda p:(abs(p[0]-start[0])+abs(p[1]-start[1])+abs(p[2]-start[2]),p))
        result=[]
        while end is not None:result.append(end);end=previous[end]
        return list(reversed(result))
    witnesses={}
    for key,p in actor_sites.items():
        goals={(p[0]+dx,p[1],p[2]+dz) for dx,dz in ((1,0),(-1,0),(0,1),(0,-1))}
        witnesses['actor:'+key]=witness(goals)
    for index,r in enumerate(companion_rooms):witnesses['bed:'+str(r['job_id'])]=witness({r['bed_approach']})
    for index,r in enumerate(service_rooms):witnesses['service:'+str(index)]=witness({r['interior']})
    for y in levels:witnesses['floor:'+str(y)]=witness({(487,y+1,527)})
    witnesses['exit']=witness({(487,133,547)})
    witnesses['crystal']=witness({(491,133,552)})
    world.gaia_design['crystal_site']=(491,133,552)
    witnesses['balcony']=witness({(488,197,575)})
    for name,data in departure_specs.items():
        approach=witness({data['fork']})
        for p in data['road_path']:
            if not world.is_walkable(p) or p in occupied:raise ValueError('Blocked marked '+name+' departure: '+str(p))
        data['approach_path']=approach;data['full_path']=approach+data['road_path'][1:]
    inside_start=(487,133,543);outside_end=(487,133,547)
    enter=list(reversed(witness({inside_start})));leave=witness({outside_end})
    def compressed(path):
        result=[path[0]]
        for index in range(1,len(path)-1):
            before=tuple(path[index][axis]-path[index-1][axis] for axis in (0,2))
            after=tuple(path[index+1][axis]-path[index][axis] for axis in (0,2))
            if before!=after:result.append(path[index])
        if path[-1]!=result[-1]:result.append(path[-1])
        return result
    world.gaia_design['first_arrival_walk']={
        'trigger_bounds':gift['inside_bounds'],'inside_start':inside_start,
        'nan_stop':start,'outside_end':outside_end,'keeper':keeper,
        'arrival_to_nan':enter,'nan_to_keeper':leave,
        'enter_waypoints':compressed(enter),'exit_waypoints':compressed(leave),
        'resident_blockers':sorted(occupied),'requires_script_control_until_gift':True}
    old_contour={(x,z) for x in range(465,510) for z in range(505,550) if abs(x-487)+abs(z-527)<=34}
    world.gaia_design['slimming']={'old_bounds':(465,505,509,549),'new_bounds':TRUNK_BOUNDS,
                                  'old_width':45,'new_width':36,
                                  'old_contour_edges':contour_edges(old_contour),'new_contour_edges':contour_edges(footprint),
                                  'circumference_ratio':contour_edges(footprint)/contour_edges(old_contour),
                                  'old_bark_height':48,'new_bark_height':56,
                                  'old_crown_width':73,'new_crown_width':crown_max[0]-crown_min[0]+1,
                                  'rounding':'The36-cell footprint uses a half-tile center; integer actor sites retain the existing world anchor.'}
    world.gaia_design['walking_witnesses']=witnesses
    world.gaia_design['navigation']={'reachable_local_cells':len(previous),
                                    'resident_blockers':len(occupied),
                                    'reachable_promenade_columns':sum((x,133,z) in previous for x,z in promenade),
                                    'promenade_resident_columns':sum((x,133,z) in occupied for x,z in promenade),
                                    'witness_count':len(witnesses)}
