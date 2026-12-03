"""Regional scenery/composition pass over the verified final world.

By RetchERezzed. Preserves terrain heights, routes, stairs, events and combat
floors. Reuses native atlas materials; no new textures, puzzles or hazards.
"""
from collections import Counter
import json,math
from pathlib import Path
from seamless_world import CENTERS,STYLES,FLOOR,word

PLANTS={
 'Thornwake':(80,81,83,95), 'Glasswind':(86,42,97,37),
 'Astravale':(91,95,96,81), 'Bellsunder':(80,81,93,95),
 'Sunchasm':(97,37,86,58), 'Emberfall':(99,97,88,40),
 'Gloamfen':(82,84,95,97), 'Duskwater':(80,81,48,61),
}
NATURAL={2,17,19,20,21,24,34,36,68}


def noise(x,z,salt=0):
    n=(x*73856093 ^ z*19349663 ^ salt*83492791)&0xffffffff
    n^=n>>13;n=n*1274126177&0xffffffff
    return n^(n>>16)


def apply_visual_polish(w,mod):
    if hasattr(w,'visual_polish'):return w.visual_polish
    objects=[];changed_words={};floor_edits=0;regions=Counter();clusters=0;tree_count=0;rocks=0
    routes=w.routes;ramps={(p[0],p[2])for p in w.ramps}
    traversal_reserve=set(routes)|ramps
    reserved=set(w.building_footprint)
    # Preserve all actors, door triggers and caches with broad foreground room.
    for e in mod['Entities']:
        x,y,z=(e['Coord'][k]for k in ('X','Y','Z'))
        for dx in range(-5,6):
            for dz in range(-5,6):reserved.add((x+dx,z+dz))
    for source,key in (('jump_sections','courses'),('natural_hops','hops'),('landscape_landmarks','features'),('world_secrets','secrets')):
        for row in getattr(w,source,{}).get(key,[]):
            if 'bounds_xz'not in row:continue
            x0,z0,x1,z1=row['bounds_xz']
            reserved.update((x,z)for x in range(x0-4,x1+5)for z in range(z0-4,z1+5))
    for row in getattr(w,'mount_exploration',{}).get('branches',[]):
        x0,z0,x1,z1=row['bounds_xz']
        reserved.update((x,z)for x in range(x0-4,x1+5)for z in range(z0-4,z1+5))
    for row in w.outdoor_exploration['regions'].values():
        for key in ('loop','shortcut'):
            for x,y,z in row[key]:
                cells={(x+dx,z+dz)for dx in range(-2,3)for dz in range(-2,3)}
                reserved.update(cells);traversal_reserve.update(cells)
    # Some certified witnesses intentionally cross unpainted open ground.
    # Preserve those complete approaches, not only the painted route set.
    contract=json.loads((Path(__file__).resolve().parents[2]/'work/dungeon_architecture_20261119/Geometry/seamless_geometry.json').read_text())
    witnesses=[path for row in contract['independent_region_paths'].values()for key,path in row.items()if key in ('main','secondary')]
    witnesses.extend(row['road_path']for row in w.gaia_design['cardinal_departures'].values())
    for path in witnesses:
        for x,y,z in path:
            if y>=130:
                cells={(x+dx,z+dz)for dx in range(-3,4)for dz in range(-3,4)}
                reserved.update(cells);traversal_reserve.update(cells)
    for link in w.world_zones['links']:
        x0,z0,x1,z1=link['arrival_pad_bounds']
        cells={(x,z)for x in range(x0-4,x1+5)for z in range(z0-4,z1+5)}
        reserved.update(cells);traversal_reserve.update(cells)
    # Entire inhabited First Tree and its four visible departures stay intact.
    reserved.update((x,z)for x in range(435,550)for z in range(480,575))

    def place(p,tile,*,indoor=False,facing=0,variant=0):
        if w.voxel(*p)&255:return False
        v=word(tile,facing,indoor,variant);w.blocks[p]=v;objects.append((p,v));changed_words[p]=v;return True

    def plant_for(region,index,x,z):
        tile=PLANTS[region][index%len(PLANTS[region])]
        if tile in (48,61):
            shore=w.surface[x,z][1]==2 and any(w.surface.get((x+dx,z+dz),(0,0))[1]==246
                for dx in range(-6,7)for dz in range(-6,7))
            if not shore:tile=(80,81)[index%2]
        return tile

    def near_route(x,z,radius):
        return any((x+dx,z+dz)in routes or (x+dx,z+dz)in ramps
                   for dx in range(-radius,radius+1)for dz in range(-radius,radius+1))

    def open_ground(x,z,radius=2,tall=False):
        if not(radius<x<w.size-radius-1 and radius<z<w.size-radius-1):return False
        h,t=w.surface[x,z]
        if t not in NATURAL or (x,z)in reserved or near_route(x,z,4 if tall else 2):return False
        if tall and any((x+dx,z+dz)in routes for dx in range(-6,7)for dz in range(-14,4)):
            return False
        for dx in range(-radius,radius+1):
            for dz in range(-radius,radius+1):
                q=x+dx,z+dz
                if q in reserved or w.surface[q][0]!=h or w.surface[q][1]not in NATURAL:return False
                if any(w.voxel(q[0],h+dy,q[1])&255 for dy in range(1,8 if tall else 3)):return False
        return True

    # Replace hard nearest-center color seams with a broken, coherent band of
    # local sediment. Collision and actual regional biome ownership are stable.
    transition_count=0
    for (x,z),(h,t)in list(w.surface.items()):
        if t not in NATURAL or (x,z)in routes or (x,z)in w.building_footprint or (x,h,z)in w.blocks:continue
        if not(14<x<1024-14 and 14<z<1024-14):continue
        r=w.region_at(x,z)
        other=next((w.region_at(x+dx,z+dz)for dx,dz in ((12,0),(-12,0),(0,12),(0,-12))if w.region_at(x+dx,z+dz)!=r),None)
        if other and math.sin(x/8.7+math.sin(z/15.1))+.7*math.cos(z/11.3)>.1:
            tile=24 if 'Glasswind'in (r,other)else 21
            if t!=tile:
                w.surface[x,z]=(h,tile);changed_words[x,h,z]=word(tile);transition_count+=1

    # New woods are clustered by an organic low-frequency envelope. Trunks
    # retain continuous support; small crowns never overhang reserved routes.
    tree_quotas={'Thornwake':500,'Glasswind':140,'Astravale':200,'Bellsunder':360,
                 'Sunchasm':0,'Emberfall':160,'Gloamfen':390,'Duskwater':350}
    for gx in range(18,w.size-18,10):
        for gz in range(18,w.size-18,10):
            seed=noise(gx,gz,7);x=gx+seed%5-2;z=gz+(seed>>4)%5-2;r=w.region_at(x,z)
            if tree_quotas[r]<=0:continue
            envelope=math.sin(x/37+math.sin(z/61))+.6*math.cos(z/29)
            if envelope<-.05 or not open_ground(x,z,3,tall=True):continue
            h,t=w.surface[x,z];height=3+seed%2
            variant=2 if r=='Glasswind'else 3 if r=='Astravale'else 1 if r in ('Emberfall','Gloamfen')else 0
            for yy in range(h+1,h+height+1):place((x,yy,z),49,variant=variant)
            canopy,leaf_variant={'Thornwake':(50,0),'Glasswind':(56,2),'Astravale':(56,1),
                'Bellsunder':(50,1),'Emberfall':(36,0),'Gloamfen':(50,0),'Duskwater':(56,0)}[r]
            crown=[]
            for dy,rad in ((-1,1),(0,2),(1,2),(2,1)):
                for dx in range(-rad,rad+1):
                    for dz in range(-rad,rad+1):
                        if dx*dx+dz*dz>rad*rad+1:continue
                        p=x+dx,h+height+dy,z+dz
                        if place(p,canopy,variant=leaf_variant):crown.append(p)
            w.trees.append(dict(region=r,base=(x,h+1,z),height=height,crown_cells=crown))
            tree_count+=1;tree_quotas[r]-=1;regions[r]+=len(crown)+height

    # Wind-shaped boulder groups, dune cacti and volcanic clinkers add skyline
    # detail without moving any traversable terrain or creating mandatory jumps.
    for gx in range(28,w.size-28,29):
        for gz in range(28,w.size-28,29):
            seed=noise(gx,gz,13);x=gx+seed%9-4;z=gz+(seed>>4)%9-4;r=w.region_at(x,z)
            if r not in ('Glasswind','Sunchasm','Emberfall','Astravale') or not open_ground(x,z,3,tall=True):continue
            if seed%3==0:continue
            h,t=w.surface[x,z];tile=24 if r=='Glasswind'else 34 if r=='Emberfall'else 2 if r=='Sunchasm'else 28
            for dx,dz,height in ((0,0,3),(-1,0,2),(1,0,2),(0,1,1),(1,1,1)):
                for yy in range(h+1,h+height+1):place((x+dx,yy,z+dz),tile)
            rocks+=1;regions[r]+=9

    # Plant after woods/outcrops so a six-flower patch cannot accidentally
    # reserve an entire clearing needed by the larger composition.
    quotas=Counter()
    for gx in range(20,w.size-20,13):
        for gz in range(20,w.size-20,13):
            seed=noise(gx,gz);x=gx+seed%7-3;z=gz+(seed>>4)%7-3
            r=w.region_at(x,z)
            if quotas[r]>=340 or not open_ground(x,z,2):continue
            palette=PLANTS[r];placed=0
            for i,(dx,dz)in enumerate(((-2,0),(-1,-1),(0,0),(1,1),(2,-1),(0,2))):
                if (seed>>(i+7))&3==0:continue
                q=x+dx,z+dz;h,t=w.surface[q]
                tile=plant_for(r,seed+i,*q)
                if t==19 and tile==81:tile=97
                if place((q[0],h+1,q[1]),tile):placed+=1
            if placed>=2:clusters+=1;quotas[r]+=1;regions[r]+=placed

    # Settlement function becomes visible in courtyards and interior finishes.
    buildings=0;courtyards=0;chimneys=0;lights=0;covered_entries=0;facade_columns=0
    actor_cells={(e['Coord']['X'],e['Coord']['Z'])for e in mod['Entities']}
    for b in w.buildings:
        if b['region']=="Gaia's Spear":continue
        buildings+=1;x0,z0,x1,z1=b['bounds'];cx=(x0+x1)//2;cz=(z0+z1)//2
        r=b['region'];palette=PLANTS.get(r,PLANTS['Thornwake'])
        carpet=134 if b['function']in ('inn','shrine','clinic','home')else 143
        variant=({'Glasswind':2,'Astravale':1,'Bellsunder':3,'Sunchasm':1,'Emberfall':0,'Gloamfen':2,'Duskwater':1}.get(r,0))
        trim={'Glasswind':24,'Astravale':129,'Bellsunder':122,'Sunchasm':126,
              'Emberfall':34,'Gloamfen':119,'Duskwater':119}.get(r,49)
        # Wall-attached corner piers break up long repeated facades. Existing
        # windows, door openings and roof words remain byte-for-byte intact.
        for x in (x0-1,x1+1):
            z=z1
            if (x,z)in traversal_reserve or (x,z)in actor_cells or w.surface[x,z][0]!=FLOOR:continue
            if any(w.voxel(x,y,z)&255 for y in range(FLOOR+1,FLOOR+5)):continue
            for y in range(FLOOR+1,FLOOR+5):place((x,y,z),trim,indoor=True)
            facade_columns+=1
        # Supported five-tile-clear porches identify inns and shops. Roofs use
        # native indoor flags and sit four tiles above the ground, so entry and
        # cutaway remain open. No false upper-story door or inaccessible room.
        if b['function']in ('inn','shop','clinic','workshop'):
            posts=[(cx-3,z1+3),(cx+3,z1+3)]
            roof=[(x,FLOOR+5,z)for x in range(cx-3,cx+4)for z in range(z1+1,z1+4)]
            safe=all((x,z)not in traversal_reserve and (x,z)not in actor_cells and w.surface[x,z][0]==FLOOR
                     and all(w.voxel(x,y,z)&255==0 for y in range(FLOOR+1,FLOOR+6))for x,z in posts)
            safe=safe and all(w.voxel(*p)&255==0 for p in roof)
            if safe:
                for x,z in posts:
                    for y in range(FLOOR+1,FLOOR+5):place((x,y,z),trim,indoor=True)
                for p in roof:place(p,119,indoor=True,variant=1)
                for x in range(cx-2,cx+3):
                    for z in range(z1+1,z1+4):
                        p=x,FLOOR,z
                        if w.voxel(*p)&255 in (17,19,20,21,24,68,122,143):
                            w.blocks[p]=word(119,indoor=True);changed_words[p]=w.blocks[p];floor_edits+=1
                covered_entries+=1
        # Flat floor inlays preserve native indoor/cutaway bits and every
        # furniture placement. Keep a broad plain border around the rug.
        for x in range(cx-2,cx+3):
            for z in range(cz-2,cz+3):
                p=x,FLOOR,z;v=w.voxel(*p)
                if v&255 in (119,143,134,136):
                    w.blocks[p]=word(carpet,indoor=True,variant=variant);changed_words[p]=w.blocks[p];floor_edits+=1
        # Light sources touch a retained wall, above actor head clearance.
        for x,z in ((x0+1,z0+2),(x1-1,z0+2)):
            if place((x,FLOOR+3,z),73,indoor=True):lights+=1
        # Planted frontage pockets flank rather than obscure the entry aisle.
        for side in (-1,1):
            for dx,dz in ((0,0),(1,0),(0,1)):
                x,z=(x0-3 if side<0 else x1+2)+dx,z1+1+dz
                if (x,z)not in w.surface or (x,z)in reserved or near_route(x,z,1):continue
                h,t=w.surface[x,z]
                if h!=FLOOR or t not in NATURAL:continue
                tile=plant_for(r,dx+dz,x,z)if r in PLANTS else palette[(dx+dz)%len(palette)]
                if place((x,h+1,z),tile):courtyards+=1
        if b['function']in ('inn','kitchen','workshop','home'):
            x,z=x0+2,z0+2
            roof=[p[1]for p in b['roof']if p[0]==x and p[2]==z]
            if roof:
                top=max(roof)
                if all(not(w.voxel(x,y,z)&255)for y in range(top+1,top+4)):
                    for y in range(top+1,top+4):place((x,y,z),122,indoor=True)
                    chimneys+=1

    # Hand-built room inlays differ by region and role. Only full, supported
    # floor words are recolored; no combat clearance or corridor is occupied.
    rooms=0
    for e in w.dungeon_expeditions['expeditions']:
        r=e['region'];accent={'Thornwake':119,'Glasswind':122,'Astravale':129,'Bellsunder':129,
                             'Sunchasm':129,'Emberfall':122,'Gloamfen':143,'Duskwater':126}[r]
        for room in e['rooms']:
            rooms+=1;cx,fy,cz=room['center'];seed=noise(cx,cz,room['id']);y=fy-1
            for dx in range(-8,9):
                for dz in range(-6,7):
                    shape=abs(dx)+abs(dz)
                    use=(shape==6 and abs(dx)>1)if r in ('Thornwake','Astravale')else (
                        abs(dz)==4 and abs(dx)<=7 if r in ('Glasswind','Bellsunder')else
                        abs(dx)==6 and abs(dz)<=4 if r in ('Emberfall','Duskwater')else
                        shape in (5,6)and (dx+dz+room['id'])%3!=0)
                    if not use:continue
                    p=cx+dx,y,cz+dz;old=w.voxel(*p)
                    if old&255 in (2,9,24,28,29,34,49,119,122,126,129,143):
                        w.blocks[p]=(old&~255)|accent;changed_words[p]=w.blocks[p];floor_edits+=1

    # All six Gaia floors receive a modest inset around the central commons;
    # the existing stairs, Nan positions, balcony and trunk/crown stay intact.
    gaia=0
    for level in w.gaia_design['floors']:
        y=level['floor_y'];gaia+=1
        for dx in range(-5,6):
            for dz in range(-4,5):
                if abs(dx)+abs(dz)not in (5,6):continue
                p=487+dx,y,527+dz;old=w.voxel(*p)
                if old&255==119:
                    w.blocks[p]=word(143,indoor=True,variant=1);changed_words[p]=w.blocks[p];floor_edits+=1

    from natural_slopes import match_slopes
    slope_edits,slopes=match_slopes(w)
    for p,value in slope_edits:changed_words[p]=value

    from render_readability import add_canopy_lights
    canopy=add_canopy_lights(w,mod)
    for p,value in canopy:objects.append((p,value));changed_words[p]=value
    from interior_layouts import arrange_interiors
    interior_edits,interiors=arrange_interiors(w,mod)
    for p,value in interior_edits:
        changed_words[p]=value
        if value&255:objects.append((p,value))
    from dungeon_flow import enhance_dungeon_flow
    flow=enhance_dungeon_flow(w,mod)
    for row in flow['edits']:changed_words[tuple(row['point'])]=row['value']
    from ambient_flora import add_flora
    flora_edits,flora=add_flora(w,mod)
    for p,value in flora_edits:changed_words[p]=value;objects.append((p,value))

    from atmosphere_scenes import add_atmosphere_scenes
    scene_edits,scenes=add_atmosphere_scenes(w,mod)
    for p,value in scene_edits:changed_words[p]=value;objects.append((p,value))

    from micro_discoveries import add_micro_discoveries
    micro_edits,micro=add_micro_discoveries(w,mod)
    for p,value in micro_edits:changed_words[p]=value;objects.append((p,value))

    from settlement_props import add_settlement_props
    prop_edits,props=add_settlement_props(w,mod)
    for p,value in prop_edits:changed_words[p]=value;objects.append((p,value))

    from liftable_pots import add_liftable_pots
    pot_edits,pots=add_liftable_pots(w,mod)
    for p,value in pot_edits:changed_words[p]=value;objects.append((p,value))
    objects=[(p,w.voxel(*p))for p,v in objects]
    report=dict(author='By RetchERezzed',version=2,regions=dict(regions),new_trees=tree_count,
        plant_clusters=clusters,new_rock_groups=rocks,buildings_polished=buildings,
        frontage_plants=courtyards,chimneys=chimneys,covered_entries=covered_entries,facade_columns=facade_columns,new_interior_lights=lights,
        dungeon_rooms_polished=rooms,gaia_floors_polished=gaia,transition_ground_cells=transition_count,
        floor_inlay_cells=floor_edits,new_objects=objects,changed_words=list(changed_words.items()),entity_changes=scenes['scene_count']+micro['count']+pots['count'],required_jumps_added=0,
        liftable_pots=pots,settlement_props=props,micro_discoveries=micro,atmosphere_scenes=scenes,dungeon_flow={k:v for k,v in flow.items()if k!='edits'},natural_slope_skins=slopes,canopy_lanterns=len(canopy),interior_arrangements=interiors,ambient_flora=flora,terrain_height_changes=0,route_changes=0,
        limitations='Geometry checked independently; targeted native background renders recorded in work/render_review_20261122.')
    w.visual_polish=report
    return report
