#!/usr/bin/env python3
"""Authored outdoor discoveries and walkable return loops. By RetchERezzed.

This final geometry stage preserves existing explicit voxels, carved air, trees,
ramps, actor anchors and roads. Its report describes geometry, never live pacing.
"""
from __future__ import annotations

import heapq
import math
from collections import deque

# X,Z are hand-authored anchors. Each motif has its own silhouette below.
DISCOVERIES = (
    ('Thornwake','Rootfall Grove',(290,226),'fallen-root amphitheatre'),
    ('Thornwake','Alderbank Rest',(242,230),'stepped stream-bank shelves'),
    ('Thornwake','The Quiet Seedbed',(325,399),'open seedbed and crescent stones'),
    ('Glasswind','Tarnwatch Shelf',(535,124),'tarn-facing split escarpment'),
    ('Glasswind','The Wind Saddle',(508,146),'low saddle between unequal ridges'),
    ('Glasswind','Kitegrass Meadow',(670,180),'wide meadow and three wind teeth'),
    ('Astravale','Mooncatch Pool',(765,218),'crescent crater pool'),
    ('Astravale','The Broken Meridian',(932,296),'broken observatory meridian wall'),
    ('Astravale','Dreamglass Shore',(722,401),'terraced reflecting hollow'),
    ('Bellsunder','Bellwater Shelves',(866,665),'paired river-bank stone shelves'),
    ('Bellsunder','The Echo Bluff',(754,530),'curving echo cliff and open court'),
    ('Bellsunder','Pilgrims Rest',(777,680),'roofless wayside bell shelter'),
    ('Sunchasm','Caravan Shade',(727,750),'staggered sandstone fins'),
    ('Sunchasm','The Dry Wash',(708,807),'sinuous gravel wash'),
    ('Sunchasm','Ribshadow Hollow',(833,876),'weathered fossil ribs and lee hollow'),
    ('Emberfall','The Cooling Steps',(431,788),'black basalt cooling terraces'),
    ('Emberfall','Ashglass Shelf',(608,858),'broken lava lip and ash fan'),
    ('Emberfall','Cinder Coast Overlook',(545,965),'coast-facing basalt prow'),
    ('Gloamfen','Willowbank Seat',(190,773),'willow-bank raised dry crescent'),
    ('Gloamfen','Reedmirror Hollow',(323,882),'reed-edged shallow mirror pool'),
    ('Gloamfen','The Empty Ferry',(286,700),'abandoned grounded ferry ribs'),
    ('Duskwater','Shellwind Terrace',(88,454),'shell-colored coastal terraces'),
    ('Duskwater','The Reed Rise',(219,642),'dry reed ridge above tidal flats'),
    ('Duskwater','Old Netters Court',(300,575),'low net-drying walls and tide pool'),
)

# Reuse actual outdoor anchors so the new trails connect content already present.
EXISTING_STOPS = {
    'Thornwake':('field3','field2'), 'Glasswind':('field2','field3'),
    'Astravale':('field3','field2'), 'Bellsunder':('field3','field2'),
    'Sunchasm':('field3','field2'), 'Emberfall':('field3','field2'),
    'Gloamfen':('field3','field2'), 'Duskwater':('field3','field2'),
}

# Native CVoxel collision registry: plants, liquids and effects do not obstruct
# the fixture's rays. No indoor cutaway is assumed for an outdoor trail.
_NONCOLLIDING = frozenset((0,5,15,37,40,42,43,44,45,46,48,61,64,65,73,76,77,79,
    *range(80,102),121,133,140,141,142,147,149,177,179,181,183,185,186,187,
    191,192,196,197,205,206,207,209,210,211,212,246,247,248,249,253))
_VIEW_RAY = tuple(dict.fromkeys((math.floor(.75+n/4*math.tan(math.radians(56))),
                                math.floor(.5+n/4)) for n in range(1,49)))


def outdoor_step_allowed(world, a, b):
    """Same cardinal/ramp rule as the authored world's collision witness."""
    ax,ay,az=a;bx,by,bz=b
    dx,dz=bx-ax,bz-az;dy=by-ay
    if abs(dx)+abs(dz)!=1 or abs(dy)>1:
        return False
    if not world.is_walkable(a) or not world.is_walkable(b):
        return False
    if dy:
        lower=b if dy<0 else a
        if lower not in world.ramps:
            return False
        face=(world.voxel(*lower)>>12)&3
        if ((0,-1),(1,0),(0,1),(-1,0))[face]!=((-dx,-dz) if dy<0 else (dx,dz)):
            return False
    return True


def _points(value):
    if isinstance(value,dict):
        for item in value.values():
            yield from _points(item)
    elif isinstance(value,(list,tuple)):
        if len(value)==3 and all(isinstance(n,int) for n in value):
            yield tuple(value)
        else:
            for item in value:
                yield from _points(item)


class _OutdoorBuilder:
    def __init__(self,world):
        from seamless_world import FLOOR,word
        self.w=world;self.floor=FLOOR;self.word=word
        self.original_blocks=dict(world.blocks)
        self.original_ramps={p:world.voxel(*p) for p in world.ramps}
        self.original_routes={p:world.surface[p] for p in world.routes}
        self.original_trees=list(world.trees)
        self.block_columns={(x,z) for x,y,z in world.blocks}
        self.protected=set(self.block_columns)|set(world.routes)
        for x,y,z in world.ramps:
            for dx,dz in ((0,0),(1,0),(-1,0),(0,1),(0,-1)):
                self.protected.add((x+dx,z+dz))
        anchors=[]
        for key in ('poi','quest_points','site_points','harbors','castle','fall_cave','gaia_design'):
            anchors.extend(_points(getattr(world,key,{})))
        self.anchor_words={p:(world.voxel(p[0],p[1]-1,p[2]),world.voxel(*p),world.voxel(p[0],p[1]+1,p[2])) for p in anchors if 0<=p[0]<world.size and 0<=p[2]<world.size}
        for x,y,z in self.anchor_words:
            for dx in range(-7,8):
                for dz in range(-7,8):self.protected.add((x+dx,z+dz))
        for house in world.buildings:
            xmin,zmin,xmax,zmax=house['bounds']
            for x in range(xmin-3,xmax+4):
                for z in range(zmin-3,zmax+4):self.protected.add((x,z))
        self.changed=set();self.new_blocks=set();self.paint=set();self.nodes=[]

    def mutable(self,x,z):
        return (0<=x<self.w.size and 0<=z<self.w.size and (x,z) not in self.protected
                and self.w.surface[x,z][1]!=246)

    def anchor(self,region,center):
        cx,cz=center
        offsets=sorted((dx*dx+dz*dz,dx,dz) for dx in range(-32,33) for dz in range(-32,33))
        for _,dx,dz in offsets:
                x,z=cx+dx,cz+dz
                if not(4<x<self.w.size-5 and 4<z<self.w.size-5):continue
                if self.w.region_at(x,z)!=region:continue
                y,t=self.w.surface[x,z]
                if t==246:continue
                if not all(self.mutable(x+u,z+v) and self.w.surface[x+u,z+v][0]==y and self.w.is_walkable((x+u,y+1,z+v)) for u in range(-3,4) for v in range(-3,5)):
                    continue
                if any((x+u,z+v) in self.block_columns for u in range(-4,5) for v in range(0,11)):
                    continue
                # Leave the complete south foreground and reward space unobstructed.
                for u in range(-5,6):
                    for v in range(-4,12):self.protected.add((x+u,z+v))
                return x,y+1,z
        raise ValueError('No safe outdoor discovery anchor: '+str((region,center)))

    def paint_ground(self,x,z,tile):
        if not self.mutable(x,z):return
        y,old=self.w.surface[x,z]
        if old!=tile:
            self.w.surface[x,z]=(y,tile);self.changed.add((x,z));self.paint.add((x,z))

    def raise_ground(self,x,z,height,tile):
        if not self.mutable(x,z):return
        old,oldtile=self.w.surface[x,z]
        height=max(old,height)
        if (height,tile)!=(old,oldtile):
            self.w.surface[x,z]=(height,tile);self.changed.add((x,z))

    def stone(self,x,z,height,tile=122):
        if not self.mutable(x,z):return
        ground=self.w.surface[x,z][0]
        for y in range(ground+1,ground+height+1):
            p=x,y,z
            if p in self.w.blocks:raise ValueError('Outdoor feature collides with existing voxel: '+str(p))
            self.w.blocks[p]=self.word(tile);self.new_blocks.add(p)
        self.protected.add((x,z));self.changed.add((x,z))

    def hill(self,cx,cz,rx,rz,height,tile):
        for x in range(cx-rx,cx+rx+1):
            for z in range(cz-rz,cz+rz+1):
                distance=math.sqrt(((x-cx)/rx)**2+((z-cz)/rz)**2)
                if distance<1:self.raise_ground(x,z,self.floor+max(0,int((1-distance)*height)),tile)

    def pool(self,cx,cz,rx,rz,tile):
        # Gentle gravel margin; all discoveries keep dry southern approaches.
        for x in range(cx-rx-2,cx+rx+3):
            for z in range(cz-rz-2,cz+rz+3):
                if not self.mutable(x,z):continue
                distance=math.sqrt(((x-cx)/rx)**2+((z-cz)/rz)**2)
                if distance<.65:
                    self.w.surface[x,z]=(self.floor-2,246);self.w.shore.add((x,z));self.changed.add((x,z))
                elif distance<1:
                    self.w.surface[x,z]=(self.floor-1,tile);self.w.shore.add((x,z));self.changed.add((x,z))
                elif distance<1.2:self.paint_ground(x,z,tile)

    def feature(self,index,region,name,center,motif):
        point=self.anchor(region,center);x,y,z=point;before=set(self.changed)
        # An irregular, open natural ground apron, not a walled encounter room.
        for dx in range(-18,19):
            for dz in range(-18,14):
                if (dx/19)**2+(dz/17)**2<1 and (dx*3+dz*7)%11<8:
                    self.paint_ground(x+dx,z+dz,21 if region not in ('Sunchasm','Emberfall','Astravale') else {'Sunchasm':2,'Emberfall':36,'Astravale':28}[region])
        if index==0: # Fallen-root amphitheatre, broken fan facing its open floor.
            for dx in range(-15,16):
                zz=z-11-round(3*math.sin(dx/9));self.stone(x+dx,zz,2+int(abs(dx)>9),49)
            self.hill(x-16,z-11,10,8,3,20)
        elif index==1:
            self.hill(x-14,z-10,15,11,4,20);self.hill(x+13,z-14,10,7,2,21)
        elif index==2:
            for dx in range(-14,15):
                self.paint_ground(x+dx,z-9+abs(dx)//4,17)
                if dx in (-14,-9,8,13):self.stone(x+dx,z-9+abs(dx)//4,2,122)
        elif index==3:
            self.hill(x-12,z-12,16,8,4,24);self.hill(x+14,z-12,9,11,3,19)
        elif index==4:
            self.hill(x-16,z-9,10,17,3,24);self.hill(x+15,z-14,9,12,5,19)
        elif index==5:
            for dx,dz,h in ((-15,-12,7),(3,-17,4),(15,-8,6)):
                for u in (-1,0,1):self.stone(x+dx+u,z+dz,h-abs(u),24)
        elif index==6:
            self.pool(x-10,z-14,12,9,28);self.hill(x+12,z-14,9,13,4,68)
        elif index==7:
            for dx in range(-17,18):
                if dx in (-7,-6,8,9):continue
                self.stone(x+dx,z-13,2+(dx+17)//8,108)
            for dz in range(-16,-5):self.stone(x-17,z+dz,3,108)
        elif index==8:
            self.pool(x+10,z-15,13,7,28);self.hill(x-15,z-10,10,12,3,68)
        elif index==9:
            self.hill(x-15,z-14,11,12,3,218);self.hill(x+16,z-11,12,8,2,21)
        elif index==10:
            for dx in range(-18,19):
                zz=z-11-round(5*math.cos(dx/12));self.stone(x+dx,zz,2+max(0,4-abs(dx)//4),218)
        elif index==11:
            for dx,dz,h in ((-12,-12,5),(12,-12,5),(-12,-6,2),(12,-6,2)):
                for u in (-1,0,1):self.stone(x+dx+u,z+dz,h,104)
            for dx in range(-12,13):self.stone(x+dx,z-14,2 if dx%5 else 3,104)
        elif index==12:
            for dx,dz,length in ((-14,-15,12),(0,-18,9),(13,-12,15)):
                for t in range(length):self.stone(x+dx,z+dz+t//3,2+t//4,126)
        elif index==13:
            for dx in range(-20,21):
                zz=z-10+round(3*math.sin(dx/7))
                for dz in range(-3,4):self.paint_ground(x+dx,zz+dz,21 if abs(dz)<2 else 2)
            self.hill(x+16,z-17,10,7,3,126)
        elif index==14:
            for dx in (-15,-8,8,15):
                for dz in range(-16,-6):self.stone(x+dx,z+dz,max(1,5-abs(dz+11)//2),126)
        elif index==15:
            self.hill(x-13,z-11,17,13,4,34)
            for dx in range(-15,13,4):self.stone(x+dx,z-16,2+(dx+15)//9,34)
        elif index==16:
            for dx in range(-18,19):
                self.stone(x+dx,z-14+round(2*math.sin(dx/5)),1+((dx+20)//7)%4,34)
            self.hill(x+13,z-9,13,8,3,36)
        elif index==17:
            self.hill(x-5,z-16,21,10,4,34)
            for dx in range(-11,12):self.stone(x+dx,z-19+abs(dx)//3,2,34)
        elif index==18:
            self.hill(x-14,z-9,15,12,3,20)
            for dx in range(-13,1):self.stone(x+dx,z-13+abs(dx+6)//3,1,49)
        elif index==19:
            self.pool(x+9,z-14,13,10,21)
            for dx in (-17,-12,13,18):self.stone(x+dx,z-12,2,82)
        elif index==20:
            for dx in range(-14,15):
                zz=z-12+abs(dx)//4;self.stone(x+dx,zz,1,49)
                if dx%5==0:self.stone(x+dx,zz-1,3,49)
        elif index==21:
            self.hill(x-11,z-11,18,12,4,2);self.hill(x+14,z-15,10,8,2,21)
        elif index==22:
            self.hill(x-13,z-10,14,14,3,20)
            for dz in range(-16,-5):self.stone(x+14,z+dz,1+(dz%3==0),56)
        elif index==23:
            for dx in range(-17,18):
                if dx%9 not in (2,3):self.stone(x+dx,z-15,2,102)
            self.pool(x+13,z-9,7,6,2)
        reward=(x-2,y,z+2)
        self.nodes.append({'id':index,'region':region,'name':name,'motif':motif,'requested_xz':center,
                           'point':point,'reward_point':reward,'reward_policy':'one relocated existing visible gear or supply cache; event layer owns contents',
                           'existing_cache_entity_id':110000+(index//3)*10+index%3,
                           'quiet_radius_tiles':12,
                           'changed_cells':len(self.changed-before),'south_foreground_clear':all(self.w.is_walkable((x+dx,y,z+dz)) for dx in range(-3,4) for dz in range(0,5)),
                           'view_direction':'Open southern foreground; silhouette north and to either side',
                           'discovery_type':'outdoor landscape; no quest, boss, chart or movement unlock'})

    def add_steps(self):
        candidates=set(self.changed)
        for x,z in self.changed:
            candidates.update((x+dx,z+dz) for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)))
        for x,z in sorted(candidates):
            if not(0<=x<self.w.size and 0<=z<self.w.size):continue
            h,t=self.w.surface[x,z]
            if t==246 or (x,h+1,z) in self.w.blocks:continue
            for dx,dz,face in ((0,-1,0),(1,0,1),(0,1,2),(-1,0,3)):
                other=self.w.surface.get((x+dx,z+dz))
                if other and other[1]!=246 and other[0]==h+1:
                    p=x,h+1,z
                    self.w.blocks[p]=self.word(217,face);self.w.ramps.add(p);self.new_blocks.add(p);break

    def graph(self):
        self.ground={}
        for (x,z),(h,t) in self.w.surface.items():
            p=x,h+1,z
            if t!=246 and (x,z) not in self.w.building_footprint and self.w.is_walkable(p):self.ground[x,z]=p
        self.clearance_cache={}
        self.view_cache={}

    def clear_view(self,p):
        """Keep one of the three default +Z camera rays open at every step."""
        if p not in self.view_cache:
            x,y,z=p
            # At integer tile centers the -.5 and zero rays share column x;
            # the +.5 ray uses x+1. This is the same three-ray native test.
            self.view_cache[p]=any(all(self.w.voxel(x+side,y+dy,z+dz)&255 in _NONCOLLIDING
                                      for dy,dz in _VIEW_RAY) for side in (0,1))
        return self.view_cache[p]

    def wide_square(self,p):
        """A fully connected5x5turn floor, allowing native graded ramps."""
        if p in self.clearance_cache:return self.clearance_cache[p]
        x,y,z=p
        square={self.ground.get((x+dx,z+dz)) for dx in range(-2,3) for dz in range(-2,3)}
        if None in square:
            self.clearance_cache[p]=False;return False
        if all(q[1]==y for q in square):
            self.clearance_cache[p]=True;return True
        seen={p};queue=deque([p])
        while queue:
            q=queue.popleft()
            for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
                n=self.ground.get((q[0]+dx,q[2]+dz))
                if n in square and n not in seen and outdoor_step_allowed(self.w,q,n):
                    seen.add(n);queue.append(n)
        valid=len(seen)==25
        self.clearance_cache[p]=valid
        return valid

    def wide_step(self,a,b):
        dx,dz=b[0]-a[0],b[2]-a[2]
        for offset in (-1,0,1):
            aa=self.ground.get((a[0]-dz*offset,a[2]+dx*offset))
            bb=self.ground.get((b[0]-dz*offset,b[2]+dx*offset))
            if (aa is None or bb is None or abs(aa[1]-a[1])>1 or abs(bb[1]-b[1])>1
                    or not outdoor_step_allowed(self.w,aa,bb)):return False
        return True

    def path(self,start,goal,forbidden=(),limit=100000):
        start=tuple(start);goal=tuple(goal);forbidden=set(forbidden)-{start,goal}
        if not self.wide_square(start) or not self.wide_square(goal):
            raise ValueError('Outdoor trail endpoint needs5x5clearance: '+str((start,goal)))
        if not self.clear_view(start) or not self.clear_view(goal):
            raise ValueError('Outdoor trail endpoint is hidden from default camera: '+str((start,goal)))
        first=(start,-1)
        previous={first:None};cost={first:0};queue=[((abs(start[0]-goal[0])+abs(start[2]-goal[2]))*10,0,first)]
        while queue:
            _,g,state=heapq.heappop(queue)
            if g!=cost[state]:continue
            p,direction=state
            if p==goal:
                result=[]
                while state is not None:result.append(state[0]);state=previous[state]
                return list(reversed(result))
            x,y,z=p
            if len(previous)>limit:
                raise ValueError('Outdoor trail search exceeded local budget: '+str((start,goal,len(forbidden))))
            for next_direction,(dx,dz) in enumerate(((0,1),(1,0),(0,-1),(-1,0))):
                q=self.ground.get((x+dx,z+dz))
                if q is None or q in forbidden or not self.clear_view(q) or not self.wide_step(p,q):continue
                if direction!=-1 and next_direction!=direction and not self.wide_square(p):continue
                ng=g+10+(2 if abs(q[1]-y) else 0)
                next_state=q,next_direction
                if ng>=cost.get(next_state,10**20):continue
                cost[next_state]=ng;previous[next_state]=state
                h=(abs(q[0]-goal[0])+abs(q[2]-goal[2]))*10
                heapq.heappush(queue,(ng+h,ng,next_state))
        raise ValueError('No disjoint outdoor trail: '+str((start,goal,len(forbidden))))

    def trail_paint(self,path):
        for x,y,z in path:
            for dx in range(-2,3):
              for dz in range(-2,3):
                xx,zz=x+dx,z+dz
                if (xx,zz) in self.ground and self.mutable(xx,zz):
                    self.paint_ground(xx,zz,21)
            self.w.routes.add((x,z))

    def circuit(self,start,destinations,required):
        # Greedy legs may enclose a later visible mountain pass. Retry the same
        # stops in reverse order before rejecting it; neither attempt changes
        # geometry or relaxes width, turn, camera or disjointness requirements.
        # A synthetic polar bend can also overconstrain the circuit around an
        # intact forest. At most one such bend may be omitted; every discovery
        # and existing named stop remains mandatory in every attempt.
        optional=[p for p in destinations if p not in required]
        attempts=[(omitted,reverse) for omitted in [None,*optional] for reverse in (False,True)]
        for attempt,(omitted,reverse) in enumerate(attempts):
            order=[p for p in destinations if p!=omitted]
            if reverse:order.reverse()
            loop=[start];segments=[];reserved=set(order)
            try:
                for target in order+[start]:
                    forbidden=set(loop[:-1])
                    for px,py,pz in loop[:-1]:
                        for dx in range(-3,4):
                            for dz in range(-3,4):
                                q=self.ground.get((px+dx,pz+dz))
                                if q is not None and min(abs(q[0]-loop[-1][0])+abs(q[2]-loop[-1][2]),
                                                         abs(q[0]-target[0])+abs(q[2]-target[2]))>5:
                                    forbidden.add(q)
                    forbidden.update(reserved-{target})
                    segment=self.path(loop[-1],target,forbidden)
                    loop.extend(segment[1:]);segments.append({'from':segment[0],'to':segment[-1],'tiles':len(segment)-1})
                    reserved.discard(target)
                return loop,segments,reverse,omitted
            except ValueError:
                if attempt==len(attempts)-1:raise

    def loops(self):
        reports={}
        for region,points in self.w.poi.items():
            nodes=[n for n in self.nodes if n['region']==region]
            start=tuple(points['town'])
            # Visit all discoveries, stitching the two existing named landmarks.
            destinations=[tuple(n['point']) for n in nodes]
            existing=[tuple(points[key]) for key in EXISTING_STOPS[region]]
            if region=='Bellsunder':
                # The east-bank Last Chorus trail and the straight x877road
                # share one thin river crossing. Keep the optional outdoor
                # circuit on the broad western valley and reuse its bell tower.
                tower=next(site['entrance'] for site in self.w.extra_sites if site['region']==region)
                existing[1]=(tower[0],tower[1],tower[2]+8)
            if region=='Duskwater':
                # Weeping Wreck sits at the foot of a curved three-block ridge.
                # Its existing access is a spur; use the established northern
                # forest-pass road to cross the ridge with independent lanes.
                existing[1]=(280,self.floor+1,428)
            # Order the five stops around the town; concave geography stays free.
            destinations+=existing
            required=set(destinations)
            destinations.sort(key=lambda p:math.atan2(p[2]-start[2],p[0]-start[0]))
            shaped=[]
            for index,target in enumerate(destinations):
                if index:
                    previous=destinations[index-1]
                    angle_a=math.atan2(previous[2]-start[2],previous[0]-start[0])
                    angle_b=math.atan2(target[2]-start[2],target[0]-start[0])
                    gap=angle_b-angle_a
                    # Shape long cross-country legs around the inhabited center,
                    # rather than allowing a Manhattan shortcut to enclose town.
                    turns=max(1,math.ceil(gap/.7))
                    for turn in range(1,turns):
                        fraction=turn/turns;angle=angle_a+gap*fraction
                        radius=(math.hypot(previous[0]-start[0],previous[2]-start[2])*(1-fraction)+
                                math.hypot(target[0]-start[0],target[2]-start[2])*fraction)
                        cx=round(start[0]+math.cos(angle)*radius)
                        cz=round(start[2]+math.sin(angle)*radius)
                        if region=='Bellsunder' and cz>540:cx=min(cx,850)
                        bend=None
                        offsets=sorted((dx*dx+dz*dz,dx,dz) for dx in range(-35,36) for dz in range(-35,36))
                        for _,dx,dz in offsets:
                            q=self.ground.get((cx+dx,cz+dz))
                            if q is not None and q not in destinations and self.w.region_at(q[0],q[2])==region and self.wide_square(q) and self.clear_view(q):
                                bend=q;break
                        if bend is None:raise ValueError('No broad terrain bend: '+str((region,cx,cz)))
                        shaped.append(bend)
                shaped.append(target)
            destinations=shaped
            loop,segments,reversed_stops,omitted_bend=self.circuit(start,destinations,required)
            # Each point appears once, so every discovery has genuinely different
            # approach and departure edges. A direct town cut provides a short return.
            if len(set(loop[:-1]))!=len(loop)-1:raise ValueError('Outdoor trail retraces itself: '+region)
            farthest=max((tuple(n['point']) for n in nodes),key=lambda p:abs(p[0]-start[0])+abs(p[2]-start[2]))
            shortcut=self.path(farthest,start)
            self.trail_paint(loop);self.trail_paint(shortcut)
            width_failures=0;turn_failures=0;turns_checked=0
            for route in (loop,shortcut):
                width_failures+=sum(not self.wide_step(a,b) for a,b in zip(route,route[1:]))
                for before,current,after in zip(route,route[1:],route[2:]):
                    if (current[0]-before[0],current[2]-before[2])!=(after[0]-current[0],after[2]-current[2]):
                        turns_checked+=1;turn_failures+=not self.wide_square(current)
            if width_failures or turn_failures:raise ValueError('Outdoor width audit failed: '+region)
            reports[region]={'loop':loop,'loop_tiles':len(loop)-1,'segments':segments,'shortcut':shortcut,
                             'reversed_stops_for_clear_camera':reversed_stops,
                             'omitted_synthetic_bend_for_clear_camera':omitted_bend,
                             'shortcut_tiles':len(shortcut)-1,'existing_stops':existing,
                             'minimum_primary_trail_width':3,'turn_junction_clear_floor':5,
                             'width_audit':{'steps_checked':len(loop)-1+len(shortcut)-1,
                                            'turns_checked':turns_checked,'three_lane_failures':width_failures,
                                            'five_by_five_clearance_failures':turn_failures},
                             'pacing_status':'Distance only; native walking and Quintar timing must be measured in game.',
                             'encounter_direction':'Keep discovery floors, return cuts and outlooks quiet; reuse existing roadside wildlife.'}
        return reports

    def preservation(self):
        changed_blocks=sum(self.w.blocks.get(p)!=v for p,v in self.original_blocks.items())
        changed_ramps=sum(self.w.voxel(*p)!=v or p not in self.w.ramps for p,v in self.original_ramps.items())
        changed_routes=sum(self.w.surface[p]!=v for p,v in self.original_routes.items())
        changed_anchors=sum((self.w.voxel(p[0],p[1]-1,p[2]),self.w.voxel(*p),self.w.voxel(p[0],p[1]+1,p[2]))!=words for p,words in self.anchor_words.items())
        report={'changed_existing_block_count':changed_blocks,'changed_existing_ramp_count':changed_ramps,
                'changed_original_route_support_count':changed_routes,'changed_actor_anchor_count':changed_anchors,
                'removed_tree_count':len(self.original_trees)-len(self.w.trees),
                'original_explicit_blocks':len(self.original_blocks),'original_ramps':len(self.original_ramps),
                'original_tree_count':len(self.original_trees),'protected_actor_anchors':len(self.anchor_words)}
        if any(report[k] for k in ('changed_existing_block_count','changed_existing_ramp_count','changed_original_route_support_count','changed_actor_anchor_count','removed_tree_count')):
            raise ValueError('Outdoor preservation failed: '+str(report))
        return report


def build_outdoor_exploration(world):
    """Add24hand-authored outdoor places, real walking loops and reward metadata.

    Call once after all existing geometry/anchors and before entities or export.
    The stage is idempotent so isolated test and native builders share one API.
    """
    existing=getattr(world,'outdoor_exploration',None)
    if existing is not None:return existing
    builder=_OutdoorBuilder(world)
    for index,(region,name,center,motif) in enumerate(DISCOVERIES):
        builder.feature(index,region,name,center,motif)
    builder.add_steps();builder.graph()
    reports=builder.loops()
    report={'author':'By RetchERezzed','status':'Authored native geometry; live camera/controller/pacing verification pending',
            'discoveries':builder.nodes,'regions':reports,'preservation':builder.preservation(),
            'added_explicit_voxels':len(builder.new_blocks),'changed_ground_cells':len(builder.changed),
            'new_bosses':0,'new_quests':0,'new_progression_gates':0,'native_live_pacing_verified':False,
            'source':'prototype_v010/tools/outdoor_exploration.py','map_policy':'Always available; no chart finds',
            'movement_policy':'All required routes walkable; no jumping, flight, seal or Quintar color gate'}
    world.outdoor_exploration=report
    return report
