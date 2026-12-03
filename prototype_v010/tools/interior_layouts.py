"""Purpose-led, region-specific arrangements within existing house shells.

By RetchERezzed. Bed halves stay paired; doors and resident interaction lanes
stay clear. Roofs, walls, actors, services and exterior routes do not move.
"""
from collections import Counter
import random,zlib
from seamless_world import AIR_WORD,word,CENTERS

BED_LAYOUTS=(
 ((-4,-4),(-1,-4),(3,-4)),
 ((-4,-4),(-4,-1),(3,-4)),
 ((3,-4),(3,-1),(-4,-4)),
 ((-4,-4),(-1,-4),(3,1)),
 ((-4,-4),(-4,1),(3,-4)),
 ((-4,-4),(-1,-4),(3,-2)),
 ((-4,-2),(3,-4),(3,1)),
 ((-4,-4),(-4,1),(3,-2)),
)

def arrange_interiors(w,mod):
    if hasattr(w,'interior_arrangements'):return [],w.interior_arrangements
    changes={};rows=[];regions=list(CENTERS)
    for b in w.buildings:
        if b.get('embedded_tree')or b['region']=="Gaia's Spear":continue
        x0,z0,x1,z1=b['bounds'];cx=(x0+x1)//2;cz=(z0+z1)//2;y=b['interior'][1]
        seed=zlib.crc32((b['name']+'|'+b['function']).encode());rng=random.Random(seed)
        region=regions.index(b['region'])if b['region']in regions else 8+b['index']
        old=[(tuple(p),w.voxel(*p))for p in b['furniture']]
        actors=[e['Coord']for e in mod['Entities']if e['EntityType']==0 and x0<e['Coord']['X']<x1 and z0<e['Coord']['Z']<z1 and e['Coord']['Y']==y]
        reserve={(c['X']+dx,c['Z']+dz)for c in actors for dx in (-1,0,1)for dz in (-1,0,1)}
        # Three-wide entry spine and all authored resident sites remain open.
        reserve.update((cx+dx,z)for dx in (-1,0,1)for z in range(cz-1,z1+1))
        reserve.update((p[0],p[2])for p in b['npc_spots'])
        reserve.update((x,z)for x,z in w.routes if x0<=x<=x1 and z0<=z<=z1 and w.is_walkable((x,y,z)))
        reserve.update((p[0],p[2])for p in w.ramps if x0<=p[0]<=x1 and z0<=p[2]<=z1)
        for p,value in old:w.blocks[p]=AIR_WORD;changes[p]=AIR_WORD
        placed=[]
        def valid(x,z):
            return x0<x<x1 and z0<z<z1 and (x,z)not in reserve and w.voxel(x,y,z)&255==0 and w.voxel(x,y+1,z)&255==0
        def put(x,z,value):
            p=x,y,z;w.blocks[p]=value;changes[p]=value;placed.append(p)
        heads=[(p,v)for p,v in old if v&255==152]
        feet={p:v for p,v in old if v&255==153}
        desired=BED_LAYOUTS[region%8]
        options=list(desired)+[(x,z)for x in (x0-cx+1,x1-cx-1)for z in range(z0-cz+1,z1-cz-1,3)]
        for n,(p,value)in enumerate(heads):
            ordered=options[n:n+1]+options[:n]+options[n+1:]
            for dx,dz in ordered:
                x,z=cx+dx,cz+dz
                if valid(x,z)and valid(x,z+1):
                    put(x,z,value);put(x,z+1,feet[p[0],p[1],p[2]+1]);break
            else:raise AssertionError(('No accessible bed site',b['name']))
        for p,value in old:
            tile=value&255
            if tile in (152,153):continue
            if tile in (150,151,194):
                candidates=[(x,z0+1)for x in range(x0+1,x1)]
                candidates +=[(edge,z)for edge in (x0+1,x1-1)for z in range(z0+2,cz)]
            elif tile in (201,215):
                candidates=[(x,z)for x in (x0+1,x1-1)for z in (z0+1,z1-1)]
                candidates +=[(x,z)for x in range(x0+1,x1)for z in range(z0+1,z1)
                              if min(x-x0,x1-x,z-z0,z1-z)<=2]
            elif tile==156:
                candidates=[(x,z)for x in (x0+2,x1-2)for z in range(cz-3,z1-1)]
            else:
                candidates=[(x,z)for x in (x0+1,x1-1)for z in range(z0+1,z1)]
            rng.shuffle(candidates)
            candidates.append((p[0],p[2]))
            for x,z in candidates:
                if valid(x,z):put(x,z,value);break
            else:raise AssertionError(('No furnishing site',b['name'],tile))
        b['furniture']=placed
        rows.append(dict(region=b['region'],name=b['name'],function=b['function'],
            beds=len(heads),furniture=len(placed),layout=[(p[0]-cx,p[2]-cz,w.voxel(*p)&255)for p in placed]))
    report=dict(author='By RetchERezzed',buildings=len(rows),layouts=rows,
        roles=dict(Counter(r['function']for r in rows)),actors_moved=0,doors_moved=0)
    w.interior_arrangements=report
    return list(changes.items()),report
