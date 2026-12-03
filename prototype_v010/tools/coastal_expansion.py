"""Five optional coastal wildernesses beyond the preserved 1024-square core.

By RetchERezzed. Geometry and integration anchors only; no entities or rewards.
The native world writer remains the caller's responsibility. No game is run.
"""
from __future__ import annotations

import math
from collections import deque

BASE_SIZE = 1024
EXPANDED_SIZE = 1408
SEA_FLOOR = 118
LAND_FLOOR = 132
ISLANDS = (
    ('Gale Wreck', 'Glasswind', (1190, 180), (140, 110), 'x',
     ('The Grounded Keel', 'Windward Signal', 'Seven Sail Stones')),
    ('Lumen Shoals', 'Astravale', (1200, 570), (140, 115), 'x',
     ('The Fallen Meridian', 'Mooncatch Seats', 'Lumen Sounding Court')),
    ('Cinderwake Isle', 'Emberfall', (1190, 1190), (145, 125), 'z',
     ('The Cooling Quay', 'Three Silent Stacks', 'Ashwright Rest')),
    ('Saltglass Reach', 'Sunchasm', (650, 1200), (210, 120), 'z',
     ('The Salt Caravan', 'Glasswind Fins', 'The Last Shade')),
    ('Willow Sound', 'Gloamfen', (180, 1190), (130, 120), 'z',
     ('The Empty Ferry', 'Willowbank Seats', 'Reedwatch Circle')),
)


def _line(a, b):
    x, z = a
    yield x, z
    while (x, z) != b:
        if x != b[0]:
            x += 1 if b[0] > x else -1
        else:
            z += 1 if b[1] > z else -1
        yield x, z


def _shape(center, radii):
    """Authored bays and unequal lobes, bounded by the declared extent."""
    cx, cz = center
    rx, rz = radii
    region=next(row[1] for row in ISLANDS if row[2]==center)
    def ellipse(x,z,a,b,u,v):
        return ((x-a)/u)**2+((z-b)/v)**2<=1
    land = set()
    for x in range(cx-rx, cx+rx+1):
        for z in range(cz-rz, cz+rz+1):
            nx, nz = (x-cx)/rx, (z-cz)/rz
            angle=math.atan2(nz,nx)
            if region=='Glasswind':
                inside=(ellipse(nx,nz,-.08,.10,.90,.86) or ellipse(nx,nz,.52,-.40,.42,.56)) and not ellipse(nx,nz,-.85,-.35,.38,.40)
            elif region=='Astravale':
                inside=ellipse(nx,nz,0,0,.96,.96) and not ellipse(nx,nz,.96,-.12,.47,.50)
            elif region=='Gloamfen':
                inside=(ellipse(nx,nz,-.28,-.15,.72,.79) or ellipse(nx,nz,.35,.20,.64,.78)) and not ellipse(nx,nz,.43,-.95,.24,.40)
            elif region=='Sunchasm':
                edge=.87+.09*math.sin(3*angle)+.035*math.cos(5*angle)
                warped=nz+.16*math.sin(nx*2.4)
                inside=nx*nx+warped*warped <= edge*edge
            else:
                edge=.94+.045*math.sin(5*angle)+.012*math.sin(11*angle)+.003*math.cos(17*angle)
                inside=nx*nx+nz*nz <= edge*edge
            if inside:
                land.add((x, z))
    return land


def _circuit(center,radii,region):
    """Closed Catmull-Rom walking circuits, rasterized to cardinal cells."""
    cx,cz=center;rx,rz=radii
    scales={'Glasswind':(.40,.36),'Astravale':(.30,.42),'Emberfall':(.43,.40),'Sunchasm':(.57,.35),'Gloamfen':(.40,.37)}
    a,b=rx*scales[region][0],rz*scales[region][1]
    controls={
        'Glasswind':[(-.1,-.4),(.75,-.85),(1,0),(.65,.9),(0,1),(-.9,.7),(-1,0),(-.8,-.25)],
        'Astravale':[(0,-1),(.65,-.65),(-.05,0),(.65,.65),(0,1),(-1.3,.6),(-1.4,0),(-.9,-.8)],
        'Emberfall':[(0,-1),(.85,-.7),(1,0),(.8,.75),(0,1),(-.8,.85),(-1,0),(-.65,-.7)],
        'Sunchasm':[(0,-1),(.65,-.65),(1,.1),(.45,.45),(.1,1),(-.75,.7),(-1,-.1),(-.65,-.8)],
        'Gloamfen':[(0,-.22),(.55,-.25),(1,.1),(.8,.8),(0,.3),(-.7,.55),(-1,-.15),(-.75,-.7)],
    }[region]
    points=[(cx+u*a,cz+v*b) for u,v in controls]
    samples=[]
    for i in range(len(points)):
        p0,p1,p2,p3=[points[j%len(points)] for j in (i-1,i,i+1,i+2)]
        for step in range(65):
            t=step/64
            p=tuple(round(.5*((2*p1[k])+(-p0[k]+p2[k])*t+(2*p0[k]-5*p1[k]+4*p2[k]-p3[k])*t*t+(-p0[k]+3*p1[k]-3*p2[k]+p3[k])*t*t*t)) for k in (0,1))
            if not samples or samples[-1]!=p:samples.append(p)
    samples.append(samples[0])
    path=[samples[0]]
    for end in samples[1:]:
        path.extend(list(_line(path[-1],end))[1:])
    sites=[tuple(round(v) for v in points[i]) for i in (7,1,4)]
    # Rounded control points are guaranteed sampled at each segment start.
    return path,sites


def _shore_distances(land):
    """Cardinal distance guarantees adjacent natural terraces differ by <=1."""
    distance = {}
    queue = deque()
    for x, z in sorted(land):
        if any((x+dx,z+dz) not in land for dx,dz in ((1,0),(-1,0),(0,1),(0,-1))):
            distance[x,z] = 0
            queue.append((x,z))
    while queue:
        x,z = queue.popleft()
        level = distance[x,z]+1
        if level >= 13:
            continue
        for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
            p = x+dx,z+dz
            if p in land and p not in distance:
                distance[p] = level
                queue.append(p)
    return distance


def _point(world, p):
    return p[0], world.surface[p][0]+1, p[1]


def _paint_route(world, path, protected, tile):
    """Seven cells across, including corner squares; never raise a route."""
    for x,z in path:
        for dx in range(-3,4):
            for dz in range(-3,4):
                p = x+dx,z+dz
                height, old = world.surface[p]
                if old == 246:
                    raise ValueError('Coastal walking loop unexpectedly crosses sea: '+str(p))
                world.surface[p] = height, tile
                world.routes.add(p)
        for dx in range(-7,8):
            for dz in range(-15,8):
                protected.add((x+dx,z+dz))


def _landings(world, land, center, radii, axis, loop, protected):
    cx,cz = center
    result = []
    for sign in (-1,1):
        if axis == 'x':
            edge = (min if sign<0 else max)(x for x,z in land if z==cz)
            start = edge + sign*6,cz
            end = (min if sign<0 else max)((p for p in loop if p[1]==cz),key=lambda p:p[0])
        else:
            edge = (min if sign<0 else max)(z for x,z in land if x==cx)
            start = cx,edge+sign*6
            end = (min if sign<0 else max)((p for p in loop if p[0]==cx),key=lambda p:p[1])
        path = list(_line(start,end))
        for index,(x,z) in enumerate(path):
            # Six genuinely wide sea-level apron rows lead to two-cell-deep
            # treads. Their gentler slope clears the normal foreground ray.
            # Every side lane has the same tread height.
            tread_depth = 2 if axis=='z' else 1
            height = SEA_FLOOR if index<6 else min(LAND_FLOOR,119+(index-6)//tread_depth)
            for side in range(-3,4):
                p = (x,z+side) if axis=='x' else (x+side,z)
                world.surface[p] = height,119 if index<6 else 2 if height<LAND_FLOOR else 21
                land.add(p)
                world.routes.add(p)
            for dx in range(-7,8):
                for dz in range(-15,8):
                    protected.add((x+dx,z+dz))
        # Include an actual adjacent water cell in the reviewable receipt.
        sea = (start[0]+sign,start[1]) if axis=='x' else (start[0],start[1]+sign)
        if world.surface[sea][1] != 246:
            raise ValueError('Landing must face open sea: '+str(sea))
        result.append({'point':_point(world,start),'sea_point':(sea[0],119,sea[1]),
                       'width':7,'path':[_point(world,p) for p in path],
                       'approach':'Swim to a seven-wide floor-118 timber apron, then walk native stair treads to the inland loop.'})
    return result


def _steps(world, land, word):
    for x,z in sorted(land):
        height,_ = world.surface[x,z]
        for dx,dz,facing in ((0,-1,0),(1,0,1),(0,1,2),(-1,0,3)):
            if (x+dx,z+dz) in land and world.surface[x+dx,z+dz][0] == height+1:
                p = x,height+1,z
                world.blocks[p] = word(112,facing)
                world.ramps.add(p)
                break


def _route_steps(world, paths, word):
    """Orient every lane to the actual walking ascent, overriding ties at bends."""
    for path in paths:
        for a,b in zip(path,path[1:]):
            dx,dz = b[0]-a[0],b[2]-a[2]
            for side in range(-3,4):
                pa = a[0]-dz*side,a[2]+dx*side
                pb = b[0]-dz*side,b[2]+dx*side
                ha,hb = world.surface[pa][0],world.surface[pb][0]
                if abs(ha-hb)>1:
                    raise ValueError('Coastal route has a cliff: '+str((pa,pb,ha,hb)))
                if ha == hb:
                    continue
                lower,uphill = (pa,(dx,dz)) if ha<hb else (pb,(-dx,-dz))
                facing = {(0,-1):0,(1,0):1,(0,1):2,(-1,0):3}[uphill]
                p = lower[0],min(ha,hb)+1,lower[1]
                world.blocks[p] = word(112,facing)
                world.ramps.add(p)


def _landmark(world, region, index, point, word, protected):
    """Supported silhouettes sit behind clear discovery and walking space."""
    x,_,z = point
    made = [];plans=[]
    def column(xx,zz,tile,height):
        plans.append((xx,zz,tile,height))
    # The discovery point is south of its landmark, so normal foreground
    # sight rays remain unobstructed. Site three is deliberately low.
    rear = z-11
    if region == 'Glasswind':
        if index == 0:
            for dx in range(-8,9):
                column(x+dx,rear,119,1+(abs(dx)%4==0))
            for dx in (-7,-3,3,7):
                for dz in (-1,1):column(x+dx,rear+dz,119,3)
        elif index == 1:
            for dx in (-5,5):column(x+dx,rear,122,5)
            for dx in range(-5,6):column(x+dx,rear-2,119,1)
        else:
            for dx in (-9,-6,-3,0,3,6,9):column(x+dx,rear,122,1+(abs(dx)//3)%2)
    elif region == 'Astravale':
        for dx in range(-8,9):
            if index==0 or dx%3==0:
                column(x+dx,rear+(abs(dx)//3 if index==0 else 0),126,1+(index==0 and abs(dx)>5))
        if index==1:
            for dx in (-6,6):column(x+dx,rear-3,143,2)
        if index==2:
            for dx in range(-6,7):column(x+dx,rear-4,28,1)
    elif region == 'Emberfall':
        if index==1:
            for dx in (-7,0,7):
                for dz in (0,1):column(x+dx,rear+dz,28,4 if dx else 6)
        else:
            for dx in range(-8,9):
                if dx%3==0 or index==0:column(x+dx,rear,9,1+(index==0 and abs(dx)>5))
    elif region == 'Sunchasm':
        for dx in (-8,-4,0,4,8):
            column(x+dx,rear+(dx//4 if index==1 else 0),126 if index!=0 else 119,1+(index==1)*(abs(dx)//4+1))
        if index==0:
            for dx in range(-8,9):column(x+dx,rear-3,119,1)
    else:
        if index==0:
            for dx in range(-8,9):column(x+dx,rear,119,1)
            for dx in (-7,-3,3,7):column(x+dx,rear-1,119,2)
        elif index==1:
            for dx in (-7,-4,4,7):column(x+dx,rear,56,1)
            for dx in range(-6,7):column(x+dx,rear-3,119,1)
        else:
            for dx in (-8,-4,0,4,8):column(x+dx,rear,122,1)
    shift=next(((side,offset) for offset in range(0,33,2) for side in (0,-8,8,-16,16,-24,24)
                if all((xx+side,zz-offset) not in protected
                       and world.surface.get((xx+side,zz-offset),(0,0))[0]==LAND_FLOOR
                       and all((xx+side,LAND_FLOOR+dy,zz-offset) not in world.blocks for dy in range(1,height+1))
                       for xx,zz,tile,height in plans)),None)
    if shift is None:
        raise ValueError('No supported rear landmark clearing: '+str((region,index,point)))
    for xx,zz,tile,height in plans:
        xx+=shift[0];zz-=shift[1]
        for y in range(LAND_FLOOR+1,LAND_FLOOR+height+1):
            p=xx,y,zz;world.blocks[p]=word(tile);made.append(p)
    xs,ys,zs = zip(*made)
    return {'bounds_xyz':[min(xs),min(ys),min(zs),max(xs),max(ys),max(zs)],
            'voxel_count':len(made),'support':'Every prop column continues from its actual terrain floor; no floating beams, trunks or crowns.'}


def _scenery(world, land, region, protected, word):
    count = 0
    for x,z in sorted(land):
        height,tile = world.surface[x,z]
        if height != LAND_FLOOR or (x,z) in protected:
            continue
        # A single prop at the top of a converging shore ramp can strand an
        # otherwise connected downhill tread chain. Keep terrace exits open.
        if any(world.surface.get((x+dx,z+dz),(0,0))[0] != LAND_FLOOR
               for dx in range(-2,3) for dz in range(-2,3)):
            continue
        # Widely spaced low clusters; keep large sightlines and avoid both
        # landing channels and the full twelve-cell foreground ray.
        key=(x*73856093 ^ z*19349663) & 0xffff
        if key%193 != 0:
            continue
        p=x,height+1,z
        if p in world.blocks:
            continue
        material = 56 if region=='Gloamfen' else 37 if region in ('Glasswind','Emberfall','Sunchasm') else 82
        world.blocks[p] = word(material)
        count += 1
    return count


def expand_coast(world):
    """Expand a fully authored core in place, deterministically and idempotently."""
    previous = getattr(world,'coastal_expansion',None)
    if previous is not None:
        if previous.get('version')!=2:
            raise ValueError('Coastal design version2 requires a fresh unexpanded core; previous 1408 terrain is not migrated')
        return previous
    if len(world.regions) != BASE_SIZE**2 or len(world.surface) != BASE_SIZE**2:
        raise ValueError('Coastal expansion requires the complete, unexpanded 1024-square core')
    from seamless_world import CENTERS, STYLES, word
    names = tuple(CENTERS)
    old_regions = world.regions
    regions = bytearray(EXPANDED_SIZE**2)
    for x in range(BASE_SIZE):
        regions[x*EXPANDED_SIZE:x*EXPANDED_SIZE+BASE_SIZE] = old_regions[x*BASE_SIZE:(x+1)*BASE_SIZE]
    for x in range(EXPANDED_SIZE):
        for z in range(BASE_SIZE if x<BASE_SIZE else 0,EXPANDED_SIZE):
            world.surface[x,z] = SEA_FLOOR,246
            regions[x*EXPANDED_SIZE+z] = min(range(len(names)),key=lambda i:(x-CENTERS[names[i]][0])**2+(z-CENTERS[names[i]][1])**2)
    world.regions = regions
    world.size = EXPANDED_SIZE
    islands = []
    total_land = total_raised = 0
    for name,region,center,radii,axis,labels in ISLANDS:
        land = _shape(center,radii)
        if any(x<BASE_SIZE and z<BASE_SIZE for x,z in land):
            raise ValueError('Island intersects protected core: '+name)
        distances = _shore_distances(land)
        cx,cz = center
        primary,secondary = STYLES[region][:2]
        for x,z in sorted(land):
            distance = distances.get((x,z),13)
            height = min(LAND_FLOOR,119+distance)
            if region=='Emberfall':
                radius=math.hypot(x-cx,z-cz)
                if radius<29:
                    height += min(6,max(0,int((29-radius)/4)))
            tile=2 if height<LAND_FLOOR else secondary if math.sin(x/43)+math.cos(z/37)>1.15 else primary
            world.surface[x,z] = height,tile
            regions[x*EXPANDED_SIZE+z] = names.index(region)
            if distance<13:
                world.shore.add((x,z))
        loop,discovery_points = _circuit(center,radii,region)
        protected = set()
        _paint_route(world,loop,protected,21 if region not in ('Sunchasm','Emberfall') else 24)
        landings = _landings(world,land,center,radii,axis,loop,protected)
        for x,z in land:
            regions[x*EXPANDED_SIZE+z] = names.index(region)
        paths = [[_point(world,p) for p in loop],*[row['path'] for row in landings]]
        _steps(world,land,word)
        _route_steps(world,paths,word)
        discoveries = []
        for index,(label,p) in enumerate(zip(labels,discovery_points)):
            point = _point(world,p)
            sculpture = _landmark(world,region,index,point,word,protected)
            discoveries.append({'id':region.lower()+'_coast_'+str(index+1),
                                'label':label,'point':point,'landmark':sculpture,
                                'optional':True,'requires_jump':False})
        scenery = _scenery(world,land,region,protected,word)
        elevated = sum(world.surface[p][0]!=LAND_FLOOR for p in land)
        if elevated/len(land)>.25:
            raise ValueError('Island exceeds the quarter-area relief budget: '+name)
        xs,zs=zip(*land)
        islands.append({'name':name,'region':region,'biome_id':STYLES[region][5],
                        'zone_id':11 if center[1]<BASE_SIZE else 12,
                        'center_xz':center,'bounds_xz':[min(xs),min(zs),max(xs),max(zs)],
                        'dry_land_columns':len(land),'elevated_columns':elevated,
                        'elevation_ratio':elevated/len(land),'loop_width':7,
                        'loop':paths[0],'landings':landings,'discoveries':discoveries,
                        'encounter_anchors':[_point(world,loop[len(loop)*part//5]) for part in (1,2,4)],
                        'chest_anchors':[_point(world,(x+2,z)) for x,z in discovery_points],
                        'low_scenery_voxels':scenery})
        total_land += len(land)
        total_raised += elevated
    report = {'version':2,'author':'By RetchERezzed','base_size':BASE_SIZE,
              'world_size':EXPANDED_SIZE,'chart_columns':EXPANDED_SIZE**2,
              'new_columns':EXPANDED_SIZE**2-BASE_SIZE**2,
              'new_dry_land_columns':total_land,'new_elevated_columns':total_raised,
              'new_land_elevation_ratio':total_raised/total_land,
              'islands':islands,'preservation':{'changed_original_columns':0,
              'contract':'All writes are outside the original 0..1023 X/Z footprint; original blocks, ramps, routes, anchors and events are retained.'},
              'zone_extensions':[{'zone_id':11,'bounds_xz':[1024,0,1407,1023]},
                                 {'zone_id':12,'bounds_xz':[0,1024,1407,1407]}],
              'integration':'Optional existing ordinary sparks, finite caches and signs may use these anchors. This module adds no entities, rewards, bosses, story gates or balance changes.',
              'native_live_verified':False,'limits':'Deterministic source geometry and native material grammar only. Sea approach, rendering and controller behavior require later native gameplay review.'}
    world.coastal_expansion = report
    if hasattr(world,'_exterior_bounds'):
        world.exterior_chart_bounds = world._exterior_bounds()
    return report
