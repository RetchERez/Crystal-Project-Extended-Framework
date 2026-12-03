"""Widen existing dungeon links into irregular galleries. By RetchERezzed.

Geometry-only: no new graph edges, content, gates, jumps, or changed old floors.
"""
from collections import deque
import math
from seamless_world import word,AIR_WORD,DUNGEON_FLOORS
from outdoor_exploration import _VIEW_RAY,_NONCOLLIDING

NATURAL={'Thornwake','Gloamfen','Duskwater'}
RUINS={'Astravale','Glasswind'}


def enhance_dungeon_flow(w,mod):
    if hasattr(w,'dungeon_flow'):return w.dungeon_flow
    from world_secrets import source_view_clear
    original_walk=set(w.underground_walk)
    protected={}
    for x,y,z in original_walk:
        protected.setdefault((x,z),[]).append((y-1,y+5))
    reserve=set()
    def block(x,z,r):reserve.update((x+dx,z+dz)for dx in range(-r,r+1)for dz in range(-r,r+1))
    for e in mod['Entities']:
        p=e['Coord']
        if 100<=p['Y']<=114:block(p['X'],p['Z'],3)
    for region in w.dungeon_architecture['regions']:
        for room in region['rooms']:
            for f in room['fixtures']:block(f['point'][0],f['point'][2],2)
    changes={};receipts=[];planned=set();new_by_region={}
    for e in w.dungeon_expeditions['expeditions']:
        name=e['region'];tile=DUNGEON_FLOORS[name]
        desired=3 if name in NATURAL else 2 if name in RUINS else 1
        links=[(key,path)for key,path in e['paths'].items()if key.startswith('room_')and int(key.split('_')[-1])!=11]
        # Existing links only; separated choices avoid converting every hall.
        links=links[1::4][:desired]
        own={tuple(p)for p in e['walkable_floor']};new=set();galleries=[]
        for li,(key,path)in enumerate(links):
            a,b=map(int,key.split('_')[1:]);allowed_rooms=[e['rooms'][i]['bounds_xz']for i in(a,b)]
            own_link={(x+dx,z+dz)for x,y,z in path for dx in range(-2,3)for dz in range(-2,3)}
            # Unequal overlapping hollows replace the corridor throat, retaining
            # the original centerline and every old room interior verbatim.
            wanted=set();middle=path[len(path)//3:2*len(path)//3+1]
            radius=8 if name in NATURAL else 6 if name in RUINS else 5
            for j,(cx,y,cz)in enumerate(middle):
                rx=radius+(j//4+li)%2;rz=radius-1+(j//6)%2
                for dx in range(-rx,rx+1):
                    for dz in range(-rz,rz+1):
                        if (dx/rx)**2+(dz/rz)**2<=1:wanted.add((cx+dx,cz+dz))
            candidate=set()
            for x,z in wanted:
                if (x,z)in reserve or(x,105,z)in own or(x,z)in planned:continue
                if not(2<x<w.size-2 and 2<z<w.size-2):continue
                if any(104<=hi and lo<=110 for lo,hi in protected.get((x,z),())):continue
                if any(w.voxel(x,y,z)&255!=9 for y in range(104,111)):continue
                # Do not introduce a new connection to unrelated corridors/rooms.
                near=[(x+dx,105,z+dz)for dx,dz in ((1,0),(-1,0),(0,1),(0,-1))if(x+dx,105,z+dz)in own]
                if any((p[0],p[2])not in own_link and not any(l<=p[0]<=r and t<=p[2]<=d for l,t,r,d in allowed_rooms)for p in near):continue
                candidate.add((x,z))
            # Keep only cells connected through this existing link's floor.
            seeds={(x,z)for x,y,z in own if y==105};seen=set(seeds);q=deque(seeds)
            while q:
                x,z=q.popleft()
                for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
                    p=x+dx,z+dz
                    if p in candidate and p not in seen:seen.add(p);q.append(p)
            candidate&=seen
            if not candidate:continue
            for x,z in candidate:
                changes[x,104,z]=word(tile,indoor=True)
                for y in range(105,110):changes[x,y,z]=AIR_WORD
                changes[x,110,z]=word(tile,indoor=True)
            planned.update(candidate);added={(x,105,z)for x,z in candidate};new.update(added)
            galleries.append(dict(existing_link=key,joined_room_ids=[a,b],added_floor=sorted(added),
                treatment='overlapping root/tidal hollows'if name in NATURAL else'excavated browsing gallery'if name in RUINS else'service gallery shoulders'))
        for x,y,z in new:
            for side in(0,1):
                for dy,dz in _VIEW_RAY:
                    p=x+side,y+dy,z+dz
                    if any(lo<=p[1]<=hi for lo,hi in protected.get((p[0],p[2]),())):continue
                    old=changes.get(p,w.voxel(*p))
                    if old&255 not in _NONCOLLIDING and old&0x300!=0x300:changes[p]=old|0x300
        receipts.append(dict(region=name,galleries=galleries,added_floor_cells=len(new)))
        new_by_region[name]=new
    previous={p:w.blocks.get(p)for p in changes}
    try:
        w.blocks.update(changes)
        for new in new_by_region.values():
            for p in new:
                if not w.is_walkable(p)or not source_view_clear(w,p):raise ValueError('Unusable dungeon gallery '+str(p))
    except Exception:
        for p,v in previous.items():
            if v is None:w.blocks.pop(p,None)
            else:w.blocks[p]=v
        raise
    for e in w.dungeon_expeditions['expeditions']:
        new=new_by_region[e['region']]
        e['walkable_floor']=sorted(set(map(tuple,e['walkable_floor']))|new)
        e['carve_column_spans']=sorted(set(map(tuple,e['carve_column_spans']))|{(x,z,104,110)for x,y,z in new})
        e['flow_added_floor']=sorted(new)
        w.underground_walk.update(new)
    result=dict(author='By RetchERezzed',regions=receipts,added_floor_cells=sum(len(v)for v in new_by_region.values()),
        changed_voxels=len(changes),new_graph_edges=0,entity_changes=0,old_walk_columns_changed=0,
        policy='Existing links become continuous irregular galleries; old floors, ceilings, routes, stairs, lamps and content retained.',
        native_live_verified=False,edits=[dict(point=p,value=v)for p,v in sorted(changes.items())])
    w.dungeon_flow=result
    return result
