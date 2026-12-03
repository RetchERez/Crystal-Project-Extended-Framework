"""Sixteen small trail-side landmarks with finite native caches. By RetchERezzed."""
from pathlib import Path
import json
from seamless_world import CENTERS,STYLES,word
from campaign_events import treasure
from world_secrets import source_view_clear

THEMES={
 'Thornwake':(('The Three Rootstones',[(9,-3,-3),(9,0,-4),(9,3,-3),(81,-4,-2)]),('The Loggers Pause',[(49,-3,-3),(49,-2,-3),(156,2,-3),(6,4,-3)])),
 'Glasswind':(('The Windward Cairns',[(24,-4,-3),(24,0,-4),(24,4,-3),(6,2,-3)]),('The Frozen Survey',[(156,-3,-3),(195,3,-3),(42,0,-4),(42,4,-4)])),
 'Astravale':(('The Broken Meridian Rest',[(28,-4,-3),(28,0,-4),(28,4,-3),(212,-2,-3)]),('The Last Stargazers Shelf',[(151,-3,-3),(156,0,-4),(6,3,-3),(96,4,-4)])),
 'Bellsunder':(('The Pilgrims Offering',[(158,-3,-3),(122,0,-4),(158,3,-3),(6,4,-4)]),('The Silent Mason Yard',[(122,-3,-3),(122,-2,-3),(156,2,-3),(195,4,-4)])),
 'Sunchasm':(('The Caravan Markers',[(126,-4,-3),(126,0,-4),(126,4,-3),(6,-2,-3)]),('The Unpacked Shade',[(195,-3,-3),(195,3,-3),(156,0,-4),(97,4,-4)])),
 'Emberfall':(('The Cold Workyard',[(28,-3,-3),(156,0,-4),(195,3,-3),(6,4,-4)]),('The Ashwatch Stones',[(34,-4,-3),(34,0,-4),(34,4,-3),(97,-2,-3)])),
 'Gloamfen':(('The Willow Keepings',[(49,-3,-3),(158,0,-4),(49,3,-3),(6,4,-4)]),('The Dry Shelf Camp',[(195,-3,-3),(156,0,-4),(195,3,-3),(83,-4,-4)])),
 'Duskwater':(('The Old Shore Stores',[(195,-3,-3),(195,3,-3),(156,0,-4),(6,4,-4)]),('The Tideward Posts',[(154,-4,-3),(154,0,-4),(154,4,-3),(81,-2,-3)])),
}


def add_micro_discoveries(w,mod):
    if hasattr(w,'micro_discoveries'):return [],w.micro_discoveries
    fixed=[e for e in mod['Entities']if not 125000<=e['ID']<=125015]
    if len(fixed)!=len(mod['Entities']):raise ValueError('Micro-discovery IDs already occupied')
    blocked=set();road_band=set()
    def reserve(x,z,r):blocked.update((x+dx,z+dz)for dx in range(-r,r+1)for dz in range(-r,r+1))
    for e in fixed:
        c=e['Coord'];reserve(c['X'],c['Z'],13 if 124000<=e['ID']<=124007 else 8 if 123000<=e['ID']<=123099 else 7)
    for x,z in w.building_footprint:reserve(x,z,3)
    for x,y,z in w.ramps:reserve(x,z,4)
    for source,key in(('jump_sections','courses'),('natural_hops','hops'),('landscape_landmarks','features'),('world_secrets','secrets'),('mount_exploration','branches')):
        for r in getattr(w,source,{}).get(key,[]):
            if 'bounds_xz'in r:
                a,b,c,d=r['bounds_xz'];blocked.update((x,z)for x in range(a-5,c+6)for z in range(b-5,d+6))
    for path,radius in(('work/ambient_wildlife_20261122/report.json',8),('work/atmosphere_scenes_20261122/report.json',13)):
        p=Path(__file__).resolve().parents[2]/path
        if p.exists():
            r=json.loads(p.read_text())
            for x in r.get('placements',r.get('scenes',[])):reserve(x['point'][0],x['point'][2],radius)
    trail=set(w.routes)
    for r in w.outdoor_exploration['regions'].values():
        for key in('loop','shortcut'):trail.update((x,z)for x,y,z in r[key])
    for x,z in trail:road_band.update((x+dx,z+dz)for dx in range(-2,3)for dz in range(-2,3))
    geometry=Path(__file__).resolve().parents[2]/'work/dungeon_architecture_20261119/Geometry/seamless_geometry.json'
    if geometry.exists():
        for r in json.loads(geometry.read_text())['independent_region_paths'].values():
            for key in('main','secondary'):
                for x,y,z in r[key]:
                    if y>=130:road_band.update((x+dx,z+dz)for dx in range(-3,4)for dz in range(-3,4))
    changes={};rows=[];found=[]
    for ri,(region,(cx,cz))in enumerate(CENTERS.items()):
        roadpoints=[(x,z)for x,z in trail if abs(x-cx)<=160 and abs(z-cz)<=160 and (abs(x-cx)>66 or abs(z-cz)>50)and(x*7+z*11)%13==0 and min(CENTERS,key=lambda n:(CENTERS[n][0]-x)**2+(CENTERS[n][1]-z)**2)==region]
        roadpoints.sort(key=lambda p:((p[0]-cx)**2+(p[1]-cz)**2,p))
        for local,(title,pattern)in enumerate(THEMES[region]):
            selected=None
            for ax,az in roadpoints:
                h,t=w.surface.get((ax,az),(0,0));y=h+1
                if y<130:continue
                for distance in(10,14,18,22,26):
                    for dx,dz in((1,0),(-1,0),(0,-1)):
                        x,z=ax+dx*distance,az+dz*distance
                        if 425<=x<560 and 470<=z<585:continue
                        if abs(x-cx)<=66 and abs(z-cz)<=50:continue
                        footprint={(x+a,z+b)for a in range(-4,5)for b in range(-4,5)}
                        if footprint&blocked or footprint&road_band:continue
                        def open_cell(q):
                            if q in blocked or not(3<q[0]<w.size-3 and 3<q[1]<w.size-3):return False
                            sh,st=w.surface.get(q,(-1,246))
                            return sh==h and st not in(246,249)and all(w.voxel(q[0],y+yy,q[1])&255==0 for yy in range(3))
                        if not all(open_cell(q)for q in footprint):continue
                        path=[(ax+dx*k,y,az+dz*k)for k in range(distance+1)]
                        apron={(a-dz*s,c+dx*s)for a,b,c in path for s in(-1,0,1)}
                        if not all(open_cell(q)for q in apron):continue
                        if not all(source_view_clear(w,p)for p in path):continue
                        if not all(source_view_clear(w,(x+a,y,z+b))for a,b in((0,0),(0,1),(1,0),(-1,0))):continue
                        selected=(x,y,z,path,footprint);break
                    if selected:break
                if selected:break
            if not selected:raise ValueError('No safe visible trail-side cache '+region+' '+str(local))
            x,y,z,path,footprint=selected;identifier=125000+ri*2+local;loot_type,loot_value=(3,25)if local==0 else(1,1800)
            row=treasure(identifier,(x,z),loot_type,loot_value,title+' / optional finite cache / By RetchERezzed');row['Coord']=dict(X=x,Y=y,Z=z);row['BiomeID']=STYLES[region][5]
            props=[]
            for tile,ox,oz in pattern:
                p=x+ox,y,z+oz;value=word(tile);changes[p]=value;props.append(dict(point=p,tile=tile))
            rows.append(row);found.append(dict(region=region,title=title,point=(x,y,z),entity_id=identifier,props=props,
                approach=path,approach_width=3,trail_connection=path[0],reward=dict(loot_type=loot_type,loot_value=loot_value),
                one_time_native_treasure=True,bounds_xz=(x-4,z-4,x+4,z+4)))
            reserve(x,z,16)
    if any(w.voxel(*p)&255 for p in changes):raise ValueError('Micro landmark would overwrite geometry')
    w.blocks.update(changes)
    if any(not source_view_clear(w,r['point'])for r in found):
        for p in changes:w.blocks.pop(p,None)
        raise ValueError('Micro landmark blocks its cache camera')
    mod['Entities']=fixed+rows
    report=dict(author='By RetchERezzed',discoveries=found,count=16,new_props=len(changes),gold_total=200,basic_tonic_total=8,
        item_id=1800,old_discoveries_preserved=True,old_entities_changed=0,old_terrain_changed=0,new_bosses=0,new_puzzles=0,new_jumps=0,
        native_live_verified=False,policy='Visible optional landmarks beside existing trails; flat clear three-wide approaches; native one-time treasures only.')
    w.micro_discoveries=report
    return list(changes.items()),report
