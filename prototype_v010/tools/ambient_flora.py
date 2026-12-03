"""Small biome habitats and peripheral cave growth, never blocked walk lanes.

By RetchERezzed. All added materials are native noncolliding decorations.
"""
from collections import Counter
import json
from pathlib import Path
from seamless_world import CENTERS,word
from visual_map_polish import noise,NATURAL

PALETTES={
 'Thornwake':(80,80,81,83,95), 'Glasswind':(86,86,97,95,42),
 'Astravale':(91,96,212,81), 'Bellsunder':(80,80,81,93,95),
 'Sunchasm':(86,97,40), 'Emberfall':(99,97,40),
 'Gloamfen':(82,82,83,84,211), 'Duskwater':(80,80,81,95,37),
}

def add_flora(w,mod):
    if hasattr(w,'ambient_flora'):return [],w.ambient_flora
    changes={};regions=Counter();habitats=[];underground=Counter()
    actor_clear=set()
    for e in mod['Entities']:
        c=e['Coord'];actor_clear.update((c['X']+dx,c['Y'],c['Z']+dz)for dx in range(-5,6)for dz in range(-5,6))
    wildlife=Path(__file__).resolve().parents[2]/'work/ambient_wildlife_20261122/report.json'
    wildlife_clear=set()
    if wildlife.exists():
        for row in json.loads(wildlife.read_text())['placements']:
            x,y,z=row['point'];wildlife_clear.update((x+dx,z+dz)for dx in range(-8,9)for dz in range(-8,9))
    protected={(p[0],p[1],p[2])for ex in w.dungeon_expeditions['expeditions']for p in ex['walkable_floor']}
    protected.update(w.underground_walk)
    contract=json.loads((Path(__file__).resolve().parents[2]/'work/dungeon_architecture_20261119/Geometry/seamless_geometry.json').read_text())
    path_band=set()
    def protect_path(path):
        for x,y,z in path:
            protected.add((x,y,z))
            path_band.update((x+dx,z+dz)for dx in range(-3,4)for dz in range(-3,4))
    for row in contract['independent_region_paths'].values():
        for key in ('main','secondary'):protect_path(row[key])
    for row in w.outdoor_exploration['regions'].values():
        for key in ('loop','shortcut'):protect_path(row[key])
    for source,key in (('jump_sections','courses'),('natural_hops','hops'),('landscape_landmarks','features'),
                       ('world_secrets','secrets'),('mount_exploration','branches')):
        for row in getattr(w,source,{}).get(key,[]):
            if 'bounds_xz'in row:
                x0,z0,x1,z1=row['bounds_xz']
                path_band.update((x,z)for x in range(x0-5,x1+6)for z in range(z0-5,z1+6))
            for path in row.get('paths',{}).values():protect_path(path)
    for row in w.world_zones['links']:
        x0,z0,x1,z1=row['arrival_pad_bounds']
        path_band.update((x,z)for x in range(x0-4,x1+5)for z in range(z0-4,z1+5))
    def valid(x,y,z):
        if (x,y,z)in actor_clear or (x,y,z)in protected or (x,z)in wildlife_clear or (x,z)in path_band:return False
        if (x,z)in w.building_footprint or 435<=x<=550 and 480<=z<=577:return False
        if any((x+dx,z+dz)in w.routes for dx in range(-3,4)for dz in range(-3,4)):return False
        return w.voxel(x,y-1,z)&255 not in (0,246,249)and w.voxel(x,y,z)&255==0 and w.voxel(x,y+1,z)&255==0
    def place(x,y,z,tile,indoor=False):
        if not valid(x,y,z):return False
        value=word(tile,indoor=indoor);w.blocks[x,y,z]=value;changes[x,y,z]=value;return True
    def wall_growth(x,y,z,tile):
        if w.voxel(x,y,z)&255:return False
        if any(abs(e['Coord']['X']-x)<=5 and abs(e['Coord']['Z']-z)<=5 and abs(e['Coord']['Y']-y)<=6 for e in mod['Entities']):return False
        if not any(w.voxel(x+dx,y,z+dz)&255 in (9,17,24,28,29,34,49,119,122,126,129,143)
                   for dx,dz in ((1,0),(-1,0),(0,1),(0,-1))):return False
        value=word(tile,indoor=True);w.blocks[x,y,z]=value;changes[x,y,z]=value;return True
    for region,(cx,cz)in CENTERS.items():
        options=[]
        for x in range(cx-145,cx+146,11):
            for z in range(cz-145,cz+146,11):
                if not(5<x<w.size-5 and 5<z<w.size-5):continue
                h,t=w.surface[x,z]
                if t in NATURAL and valid(x,h+1,z):options.append((noise(x,z,79),x,h+1,z))
        chosen=[]
        for seed,x,y,z in sorted(options):
            if any((x-a)**2+(z-b)**2<22**2 for a,b in chosen):continue
            placed=0;palette=PALETTES[region]
            for dx,dz in ((0,0),(-2,-1),(2,1),(-1,2),(1,-2),(-3,1),(3,-1),(-2,3),(2,-3)):
                if w.surface.get((x+dx,z+dz),(None,None))[0]!=y-1:continue
                if place(x+dx,y,z+dz,palette[noise(x+dx,z+dz,seed)%len(palette)]):placed+=1
            if placed>=3:
                chosen.append((x,z));regions[region]+=placed;habitats.append(dict(region=region,point=[x,y,z],plants=placed))
            if len(chosen)>={'Thornwake':48,'Glasswind':32,'Astravale':40,'Bellsunder':48,'Sunchasm':24,'Emberfall':32,'Gloamfen':48,'Duskwater':48}[region]:break
    # Native room expansions provide recesses outside the original combat core.
    for ex in w.dungeon_architecture['regions']:
        for room in ex['rooms']:
            added=room.get('added_floor',[]);n=0
            for x,y,z in sorted(added,key=lambda p:noise(p[0],p[2],41)):
                if noise(x,z,61)%5:continue
                tile=(84,83,37)[noise(x,z,19)%3]
                if place(x,y,z,tile,True):underground[ex['region']]+=1;n+=1
                if n>=3:break
    for ex in w.dungeon_expeditions['expeditions']:
        for room in ex['rooms']:
            x0,z0,x1,z1=room['bounds_xz'];y=room['center'][1]+3;n=0
            tile=205 if ex['region']=='Astravale'else 92 if ex['region']in ('Glasswind','Emberfall','Sunchasm')else 85
            candidates=[(x,z)for x in range(x0,x1+1)for z in range(z0,z1+1)
                        if x in (x0,x0+1,x1-1,x1)or z in (z0,z0+1,z1-1,z1)]
            for x,z in sorted(candidates,key=lambda p:noise(*p,73)):
                if wall_growth(x,y,z,tile):underground[ex['region']]+=1;n+=1
                if n>=2:break
    # A few shaded fungi in the starting cavern; the spring and actors remain clear.
    for x in range(288,314,3):
        for z in range(552,582,3):
            if noise(x,z,12)%4==0 and place(x,117,z,(83,84)[noise(x,z)%2],True):underground['Fallen Star Cavern']+=1
    for x in range(276,325):
        for z in range(545,586):
            if noise(x,z,71)%19==0 and underground['Fallen Star Cavern']<12 and wall_growth(x,120,z,90):underground['Fallen Star Cavern']+=1
    # Peripheral castle growth, away from every actor and required route.
    b=w.castle['bounds'];count=0
    for x in range(b[0]+3,b[2]-2,3):
        for z in range(b[1]+3,b[3]-2,3):
            if noise(x,z,67)%9==0 and place(x,109,z,(84,82)[noise(x,z)%2],True):count+=1
    underground['Hollow Crown Castle']=count
    for x in range(b[0]+1,b[2]):
        for z in range(b[1]+1,b[3]):
            if underground['Hollow Crown Castle']>=12:break
            if noise(x,z,81)%97==0 and wall_growth(x,112,z,90):underground['Hollow Crown Castle']+=1
    report=dict(author='By RetchERezzed',regional_plants=dict(regions),habitats=habitats,
                underground_plants=dict(underground),total_plants=len(changes),actors_moved=0)
    assert len(regions)==8,report
    w.ambient_flora=report
    return list(changes.items()),report
