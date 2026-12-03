"""Eight small optional stories told by native objects. By RetchERezzed."""
from pathlib import Path
import json
from seamless_world import CENTERS,STYLES,word
from entity_authoring import entity,say

PREFIX='HS_AtmosphereScene_'
SCENES={
 'Thornwake':('The Waiting Table',156,195,6,'Two places are worn smooth on the tabletop. One side has been cleaned recently.'),
 'Glasswind':('The Weathered Shelf',151,195,6,'The lower books are swollen shut. The upper ones have been wrapped against the damp.'),
 'Astravale':('The Last Reading Place',151,156,6,'Several book spines face the wall. A loose page lists names, each crossed out in the same handwriting.'),
 'Bellsunder':('The Quiet Offering',158,156,6,'The soil is damp. Somebody is still tending this little pot.'),
 'Sunchasm':('The Unpacked Rest',195,156,6,'The travel barrel is still sealed. Sand has collected around its base, but the table was wiped clean.'),
 'Emberfall':('The Clean Worktable',156,195,6,'Tool marks cover one edge of the table. Everything has been left within easy reach.'),
 'Gloamfen':('The Tended Corner',158,195,6,'A wilted stem has been tied upright. The string is new.'),
 'Duskwater':('The Shore Table',156,195,6,'The barrel smells of salt and old rope. Scratches on the table trace the same stretch of coast, again and again.'),
}


def add_atmosphere_scenes(w,mod):
    """Return (new voxel edits, receipt); no old voxels or content are replaced."""
    if hasattr(w,'atmosphere_scenes'):return [],w.atmosphere_scenes
    fixed=[e for e in mod['Entities']if not(e.get('NpcData')or{}).get('Key','').startswith(PREFIX)]
    used={e['ID']for e in fixed}
    if used&set(range(124000,124008)):raise ValueError('Environmental scene ID collision')
    reserve=set()
    def protect(x,z,r):reserve.update((x+dx,z+dz)for dx in range(-r,r+1)for dz in range(-r,r+1))
    for x,z in w.routes:protect(x,z,3)
    for x,y,z in w.ramps:protect(x,z,3)
    for e in fixed:protect(e['Coord']['X'],e['Coord']['Z'],7)
    for x,z in w.building_footprint:protect(x,z,3)
    for source,key in(('jump_sections','courses'),('natural_hops','hops'),('landscape_landmarks','features'),('world_secrets','secrets'),('mount_exploration','branches')):
        for r in getattr(w,source,{}).get(key,[]):
            if 'bounds_xz'in r:
                a,b,c,d=r['bounds_xz'];reserve.update((x,z)for x in range(a-4,c+5)for z in range(b-4,d+5))
    for row in w.outdoor_exploration['regions'].values():
        for key in('loop','shortcut'):
            for x,y,z in row[key]:protect(x,z,3)
    geometry=Path(__file__).resolve().parents[2]/'work/dungeon_architecture_20261119/Geometry/seamless_geometry.json'
    if geometry.exists():
        for r in json.loads(geometry.read_text())['independent_region_paths'].values():
            for key in('main','secondary'):
                for x,y,z in r[key]:
                    if y>=130:protect(x,z,3)
    wildlife=Path(__file__).resolve().parents[2]/'work/ambient_wildlife_20261122/report.json'
    if wildlife.exists():
        for r in json.loads(wildlife.read_text())['placements']:protect(r['point'][0],r['point'][2],8)
    changes={};new=[];scenes=[]
    for index,region in enumerate(CENTERS):
        title,main,left,right,text=SCENES[region];found=None
        discoveries=[p for p in w.outdoor_exploration['discoveries']if p['region']==region]
        for discovery in discoveries:
            cx,cy,cz=discovery['point']
            offsets=sorted(((dx,dz)for dx in range(-28,29)for dz in range(-28,29)if 10**2<=dx*dx+dz*dz<=28**2),key=lambda p:(p[0]**2+p[1]**2,p))
            for dx,dz in offsets:
                x,z=cx+dx,cz+dz;y=w.surface.get((x,z),(0,0))[0]+1
                if y<130 or abs(y-cy)>1 or(x,z)in reserve or 425<=x<560 and 470<=z<585:continue
                # The actor's whole two-cell interaction apron remains empty.
                apron={(x+a,z+b)for a in range(-2,3)for b in range(-2,3)}
                prop_sites=[(x-3,z-2),(x+3,z-2)]
                cells=apron|set(prop_sites)
                if any(q in reserve or w.surface.get(q,(None,0))[0]!=y-1 or w.surface[q][1]in(246,249) or any(w.voxel(q[0],y+h,q[1])&255 for h in(0,1,2))for q in cells):continue
                found=(x,y,z,discovery,prop_sites);break
            if found:break
        if not found:raise ValueError('No safe quiet environmental story site '+region)
        x,y,z,discovery,sites=found;key=PREFIX+region
        e=entity(124000+index,(x,y,z),key,title,[say(text)],texture=None,biome=STYLES[region][5])
        e['NpcData']['Outfits'][0].update(VoxelID=main,ShadowType=0,PlayerCollision=0,NpcCollision=0,KeepSpawned=False)
        e['Comments']='Optional inspectable environmental story / '+region+' / By RetchERezzed'
        props=[]
        for(qx,qz),tile in zip(sites,(left,right)):
            p=qx,y,qz;changes[p]=word(tile);props.append(dict(point=p,tile=tile))
        new.append(e);scenes.append(dict(region=region,title=title,point=(x,y,z),entity_id=e['ID'],npc_key=key,
            native_object_voxel=main,props=props,near_discovery=discovery['name'],discovery_point=discovery['point'],text=text))
        protect(x,z,10)
    # Single commit after every site validates; existing entity/voxel records stay intact.
    if any(w.voxel(*p)&255 for p in changes):raise ValueError('Scene prop would replace geometry')
    w.blocks.update(changes);mod['Entities']=fixed+new
    report=dict(author='By RetchERezzed',scenes=scenes,scene_count=8,new_props=len(changes),new_inventory_items=0,
        new_rewards=0,new_flags=0,new_battles=0,old_entities_moved=0,old_voxels_replaced=0,
        story_policy='Optional single typed object observations; no character claims to remember; no voice or quest gating.',native_live_verified=False)
    w.atmosphere_scenes=report
    return list(changes.items()),report
