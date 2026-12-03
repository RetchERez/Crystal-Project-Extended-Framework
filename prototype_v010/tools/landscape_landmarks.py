"""Supported three-dimensional natural routes. By RetchERezzed.

Runs after outdoor exploration and optional courses, before small planting.
All additions avoid existing explicit voxels and protected camera corridors.
"""
from __future__ import annotations
import math
from array import array
from collections import deque

# Verified native noncolliding scenery only; trees and their crowns are solid.
_CLEARABLE=frozenset((0,37))


def _points(value):
 if isinstance(value,dict):
  for v in value.values():yield from _points(v)
 elif isinstance(value,(tuple,list)):
  if len(value)==3 and all(isinstance(n,int) for n in value):yield tuple(value)
  else:
   for v in value:yield from _points(v)


def _step(world,a,b):
 from outdoor_exploration import outdoor_step_allowed
 return outdoor_step_allowed(world,a,b) and (world.voxel(b[0],b[1]-1,b[2])&255) not in (0,246,249)


class _Landscape:
 def __init__(self,world):
  from seamless_world import FLOOR,word,AIR_WORD
  self.w=world;self.floor=FLOOR;self.word=word;self.air=AIR_WORD
  self.original_blocks=dict(world.blocks);self.original_surface=dict(world.surface)
  self.original_ramps={p:world.voxel(*p) for p in world.ramps};self.original_routes={p:world.surface[p] for p in world.routes}
  self.original_trees=list(world.trees);self.changed=set();self.columns={};self.new_voxels={};self.features=[]
  self.displaced=[];self.original_columns={}
  for p,value in world.blocks.items():self.original_columns.setdefault((p[0],p[2]),[]).append((p,value))
  self.protected={(x,z) for (x,y,z),value in world.blocks.items() if value&255 not in _CLEARABLE}
  def reserve(x,z,r):self.protected.update((x+dx,z+dz) for dx in range(-r,r+1) for dz in range(-r,r+1))
  for x,y,z in world.ramps:reserve(x,z,2)
  for x,z in world.routes:reserve(x,z,2)
  for house in world.buildings:
   x0,z0,x1,z1=house['bounds']
   self.protected.update((x,z) for x in range(x0-3,x1+4) for z in range(z0-3,z1+4))
  anchors=[]
  for key in ('poi','quest_points','site_points','harbors','castle','fall_cave','gaia_design'):
   anchors.extend(_points(getattr(world,key,{})))
  for place in getattr(world,'outdoor_exploration',{}).get('discoveries',[]):
   anchors.extend(tuple(place[key]) for key in ('point','reward_point'))
  self.anchor_words={p:(world.voxel(p[0],p[1]-1,p[2]),world.voxel(*p),world.voxel(p[0],p[1]+1,p[2])) for p in anchors if 0<=p[0]<world.size and 0<=p[2]<world.size}
  for x,y,z in self.anchor_words:reserve(x,z,7)
  # Protect whole foreground columns, stronger than a height-only collision test.
  from outdoor_exploration import _VIEW_RAY
  camera_points=list(self.anchor_words)
  for data in getattr(world,'outdoor_exploration',{}).get('regions',{}).values():
   for key in ('loop','shortcut'):
    for p in data[key]:camera_points.append(tuple(p));reserve(p[0],p[2],2)
  for x,y,z in camera_points:
   for _,dz in _VIEW_RAY:
    for side in (0,1):self.protected.add((x+side,z+dz))
  for course in getattr(world,'jump_sections',{}).get('courses',[]):
   x0,z0,x1,z1=course['bounds_xz']
   self.protected.update((x,z) for x in range(x0-4,x1+5) for z in range(z0-4,z1+5))

 def find(self,width,depth,preferences,maximum_distance=180):
  size=self.w.size;stride=size+1;prefix=array('I',[0])*(stride*stride)
  for z in range(size):
   total=0;base=(z+1)*stride;above=z*stride
   for x in range(size):
    h,t=self.w.surface[x,z];total+=((x,z) in self.protected or h!=self.floor or t in (246,249))
    prefix[base+x+1]=prefix[above+x+1]+total
  candidates=[]
  for x0 in range(4,size-width-3,2):
   for z0 in range(4,size-depth-3,2):
    x1=x0+width;z1=z0+depth
    if prefix[z1*stride+x1]-prefix[z0*stride+x1]-prefix[z1*stride+x0]+prefix[z0*stride+x0]:continue
    cx=x0+width//2;cz=z0+depth//2;region=self.w.region_at(cx,cz)
    for rank,(realm,x,z) in enumerate(preferences):
     distance=(cx-x)**2+(cz-z)**2
     if region==realm and distance<=maximum_distance**2:
      candidates.append((rank*maximum_distance**2+distance,x0,z0,x1-1,z1-1));break
  if not candidates:return None
  _,x0,z0,x1,z1=min(candidates)
  self.protected.update((x,z) for x in range(x0-3,x1+4) for z in range(z0-3,z1+4))
  return x0,z0,x1,z1

 def block(self,x,y,z,tile,indoor=False,facing=0):
  p=x,y,z
  if p in self.original_blocks and self.original_blocks[p]&255 not in _CLEARABLE:raise ValueError('Landscape tried to overwrite protected voxel: '+str(p))
  value=self.word(tile,facing,indoor);self.w.blocks[p]=value;self.new_voxels[p]=value;self.columns.setdefault((x,z),set()).add(p)

 def ground(self,x,z,height,tile=21):
  for p,value in self.original_columns.pop((x,z),[]):
   if value&255 not in _CLEARABLE:raise ValueError('Landscape touched an existing solid column: '+str(p))
   self.w.blocks.pop(p,None)
   if value&255:self.displaced.append({'point':p,'tile':value&255,'old_word':value,
    'material_flags':{'Name':'Rocks A','Collides':False,'CollidesSubUnit':False,'OccludesGeometry':False,'HasAlphaPixels':True,'IsLiquid':False,'IsWater':False}})
  for p in self.columns.get((x,z),()):self.w.blocks.pop(p,None);self.new_voxels.pop(p,None)
  self.columns[x,z]=set();self.w.surface[x,z]=(height,tile);self.changed.add((x,z))
  for y in range(height+1,148):self.block(x,y,z,0)

 def line(self,coordinates):
  from seamless_world import line
  result=[]
  for a,b in zip(coordinates,coordinates[1:]):
   for x,z in line(a,b):
    p=x,self.w.surface[x,z][0]+1,z
    if not result or result[-1]!=p:result.append(p)
  return result

 def ramps(self):
  candidates=set(self.changed)
  for x,z in self.changed:candidates.update((x+dx,z+dz) for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)))
  for x,z in sorted(candidates):
   if (x,z) not in self.w.surface:continue
   h,t=self.w.surface[x,z];p=x,h+1,z
   if t in (246,249) or p in self.original_blocks or self.w.voxel(*p)&255:continue
   for dx,dz,facing in ((0,-1,0),(1,0,1),(0,1,2),(-1,0,3)):
    other=self.w.surface.get((x+dx,z+dz))
    if other and other[1] not in (246,249) and other[0]==h+1:
     self.block(x,h+1,z,217,facing=facing);self.w.ramps.add(p);break

 def log_waterfall(self,bounds):
  x0,z0,x1,z1=bounds
  def ground(x,z,h,t=21):self.ground(x0+x,z0+z,h,t)
  def block(x,y,z,t,indoor=False):self.block(x0+x,y,z0+z,t,indoor)
  # A broad dry lower gully, distinct from the waterfall's shallow basin.
  for x in range(12,37):
   for z in range(17,40):ground(x,z,128)
  for x in range(49):
   h=132 if x<6 or x>42 else 131 if x<8 or x>40 else 130 if x<10 or x>38 else 129 if x<12 or x>36 else 128
   for z in range(33,40):ground(x,z,h)
  # Upper banks and5wide gently stepped approaches. Five-by-five landings
  # have room to stop before entering or leaving the fallen trunk.
  for x in range(6,43):
   distance=min(x,48-x);h=132+min(3,1+(distance-6)//3)
   if 15<=x<=33:continue
   for z in range(22,29):ground(x,z,h,20)
  for x in list(range(10,15))+list(range(34,39)):
   for z in range(20,31):ground(x,z,135,20)
  bark=[]
  for x in range(15,34):
   for z in range(23,28):
    ground(x,z,135,49)
    block(x,128,z,21)
    for y in range(129,134):block(x,y,z,0)
    for y in range(134,136):block(x,y,z,49,True);bark.append((x0+x,y,z0+z))
    if 24<=z<=26:block(x,133,z,49,True);bark.append((x0+x,133,z0+z))
    self.w.underground_walk.add((x0+x,129,z0+z))
  # Native liquid source, connected vertical falling sheet and shallow pool.
  for x in range(18,31):
   for z in range(1,10):ground(x,z,140,9)
  water=[]
  for x in range(20,29):
   for z in range(4,9):ground(x,z,139,246);water.append((x0+x,139,z0+z))
  for x in range(20,29):
   for z in range(9,17):ground(x,z,127,246);block(x,126,z,21);water.append((x0+x,127,z0+z))
  for x in range(23,26):
   ground(x,9,139,246);block(x,126,9,21)
   for y in range(127,140):block(x,y,9,246);water.append((x0+x,y,z0+9))
  # A five-wide dry shore climbs out of the shallow basin without swimming
  # or a jump. The wet floor and the first dry floor are both at126.
  for x in range(26,44):
   h=126 if x<32 else 127 if x<36 else 128
   for z in range(9,17):ground(x,z,h)
  water=[p for p in water if not (26<=p[0]-x0<=43 and 9<=p[2]-z0<=16)]
  # A real supported chamber beneath the source pool, behind the liquid
  # curtain. Its dry side opening gives every mount and an on-foot party
  # an ordinary walking entrance; no swim or hidden jump is required.
  for x in range(20,31):
   for z in range(2,9):
    block(x,128,z,21)
    for y in range(129,134):block(x,y,z,0)
    block(x,134,z,9,True)
    self.w.underground_walk.add((x0+x,129,z0+z))
  for x in range(31,49):
   for z in range(4,9):ground(x,z,128)
  for x in range(43,49):
   for z in range(9,22):ground(x,z,128+min(4,max(0,(z-13)//2)))
  shore=self.line([(x0+26,z0+12),(x0+45,z0+12)])
  # The stone lintel/sidewall belongs to the supported hillside. Flagging
  # those real rock cells lets native own-column cutaway reveal the room.
  for x in range(18,31):
   for z in range(1,10):
    for y in range(129,139):
     if self.w.voxel(x0+x,y,z0+z)&255==9:block(x,y,z,9,True)
  secret_path=self.line([(x0+45,z0+25),(x0+45,z0+6),(x0+31,z0+6)])
  secret_path.extend((x0+x,129,z0+6) for x in range(30,23,-1))
  high=self.line([(x0+2,z0+25),(x0+46,z0+25)])
  low=self.line([(x0+2,z0+25),(x0+2,z0+36),(x0+46,z0+36),(x0+46,z0+25)])
  # The complete dry landing below the log reaches the lower return directly.
  recovery=[(x0+24,129,z0+z) for z in range(25,37)]
  for x in range(15,34):
   for z in range(23,28):self.w.underground_walk.add((x0+x,129,z0+z))
  feature=dict(kind='log_waterfall',name='Alderfall Log Crossing',bounds_xz=bounds,
   region=self.w.region_at(x0+24,z0+25),anchor=(x0+24,136,z0+25),viewpoint=(x0+24,129,z0+36),
   paths={'log_crossing':high,'lower_walking_alternative':low,'dry_fall_recovery':recovery,
          'basin_walking_exit':shore,'secret_dry_approach':secret_path},
   secret_chamber={'bounds_xz':(x0+20,z0+2,x0+28,z0+8),'floor_y':128,
                   'clear_width':9,'clear_depth':7,'clear_height':5,'door_width':5,
                   'reward_entity_id':110013,'reward_point':(x0+24,129,z0+6),
                   'approach_cue':'Visible dry side alcove beside the falling water; continuous pale shore and stone lintel.',
                   'native_water_curtain_preserved':True,'dry_side_entry':True},
   waterfall={'source':(x0+24,139,z0+6),'base':(x0+24,127,z0+12),'drop_tiles':12,'water_voxels':sorted(set(water)),
              'material_id':246,'material_name':'Water Sea','native_is_water':True,'native_is_liquid':True},
   log={'material_id':49,'material_name':'Trunk','walkable_width':5,'bark_voxels':bark,
        'supported_ends':[(x0+14,135,z0+25),(x0+34,135,z0+25)],'under_log_floor_y':128,'under_log_headroom':4,
        'ceiling_cutaway_flagged':True},
   minimum_path_width=5,new_required_jumps=0,new_quests=0,new_rewards=0,new_bosses=0,
   note='Bark span before a real liquid waterfall. A lower dry loop rejoins both banks; log falls land on the connected dry gully floor.')
  self.features.append(feature)

 def rock_arch(self,bounds):
  x0,z0,x1,z1=bounds
  for z in range(6,23):
   h=132-min(4,1+(min(z,28-z)-6)//2)
   for x in range(12,19):self.ground(x0+z,z0+x,h,24)
  pillars=[];roof=[]
  for x in list(range(7,11))+list(range(20,24)):
   for z in range(10,15):
    self.ground(x0+z,z0+x,132,24)
    for y in range(133,138):self.block(x0+z,y,z0+x,24,True);pillars.append((x0+z,y,z0+x))
  for x in range(7,24):
   for z in range(10,15):
    for y in range(137,139):self.block(x0+z,y,z0+x,24,True);roof.append((x0+z,y,z0+x))
  low=self.line([(x0+2,z0+15),(x0+26,z0+15)])
  bypass=self.line([(x0+2,z0+15),(x0+2,z0+26),(x0+26,z0+26),(x0+26,z0+15)])
  self.features.append(dict(kind='rock_arch',name='The Splitstone Arch',bounds_xz=bounds,
   region=self.w.region_at(x0+12,z0+15),anchor=(x0+12,129,z0+15),
   paths={'gully_under_arch':low,'upper_bank_bypass':bypass},minimum_path_width=5,
   roof_voxels=roof,pillar_voxels=pillars,ceiling_cutaway_flagged=True,
   new_required_jumps=0,new_quests=0,new_rewards=0,new_bosses=0))

 def audit_paths(self):
  checks=0;turns=0
  for feature in self.features:
   for name,path in feature['paths'].items():
    for a,b in zip(path,path[1:]):
     dx,dz=b[0]-a[0],b[2]-a[2]
     for offset in range(-2,3):
      aa=a[0]-dz*offset,a[1],a[2]+dx*offset;bb=b[0]-dz*offset,b[1],b[2]+dx*offset
      if not _step(self.w,aa,bb):raise ValueError('Landscape5wide no-jump lane failed: '+str((feature['name'],name,aa,bb)))
     checks+=1
    for a,b,c in zip(path,path[1:],path[2:]):
     if (b[0]-a[0],b[2]-a[2])!=(c[0]-b[0],c[2]-b[2]):
      positions={(b[0]+dx,self.w.surface[b[0]+dx,b[2]+dz][0]+1,b[2]+dz) for dx in range(-2,3) for dz in range(-2,3)}
      seen={b};queue=deque([b])
      while queue:
       p=queue.popleft()
       for q in positions-seen:
        if _step(self.w,p,q):seen.add(q);queue.append(q)
      if len(seen)!=25:raise ValueError('Landscape5x5turn is disconnected: '+str((name,b)))
      turns+=1
  return dict(five_lane_steps_checked=checks,roomy_turns_checked=turns,no_jump_failures=0,width_failures=0)

 def report(self):
  self.ramps();path_audit=self.audit_paths()
  from outdoor_exploration import _NONCOLLIDING,_VIEW_RAY
  view_points=0;cutaway_points=0
  for feature in self.features:
   for path in feature['paths'].values():
    for x,y,z in path:
     own_roof=any((self.w.voxel(x,yy,z)&0x300)==0x300 and self.w.voxel(x,yy,z)&255 not in _NONCOLLIDING for yy in range(y+1,min(256,y+32)))
     clear=any(all((value:=self.w.voxel(x+side,y+dy,z+dz))&255 in _NONCOLLIDING or own_roof and value&0x300==0x300 for dy,dz in _VIEW_RAY) for side in (0,1))
     if not clear:raise ValueError('Landscape route is hidden before own-column cutaway: '+str((feature['name'],x,y,z)))
     view_points+=1;cutaway_points+=own_roof
  preserved=dict(existing_solid_voxels_changed=sum(self.w.blocks.get(p)!=v for p,v in self.original_blocks.items() if v&255 not in _CLEARABLE),
   existing_ramps_changed=sum(p not in self.w.ramps or self.w.voxel(*p)!=v for p,v in self.original_ramps.items()),
   existing_route_surfaces_changed=sum(self.w.surface[p]!=v for p,v in self.original_routes.items()),
   actor_anchors_changed=sum((self.w.voxel(p[0],p[1]-1,p[2]),self.w.voxel(*p),self.w.voxel(p[0],p[1]+1,p[2]))!=v for p,v in self.anchor_words.items()),
   trees_removed=len(self.original_trees)-len(self.w.trees))
  if any(preserved.values()):raise ValueError('Landscape preservation failed: '+str(preserved))
  land=[h for p,(h,t) in self.w.surface.items() if t not in (246,249) and p not in self.w.building_footprint]
  ratio=sum(h!=self.floor for h in land)/len(land)
  if ratio>.25:raise ValueError('Outdoor elevation exceeds25percent: '+str(ratio))
  for feature in self.features:
   x0,z0,x1,z1=feature['bounds_xz']
   feature['new_solid_and_liquid_voxels']=[(*p,value) for p,value in self.new_voxels.items() if value&255 and x0<=p[0]<=x1 and z0<=p[2]<=z1]
   feature['explicit_word_witnesses']=[(*p,value) for p,value in self.new_voxels.items() if x0<=p[0]<=x1 and z0<=p[2]<=z1]
   feature['surface_columns']=[(x,self.w.surface[x,z][0],z,self.w.surface[x,z][1]) for x,z in sorted(self.changed) if x0<=x<=x1 and z0<=z<=z1]
  for row in self.displaced:row['new_word']=self.w.voxel(*row['point'])
  return dict(author='By RetchERezzed',features=self.features,preservation=preserved,path_audit=path_audit,
   displaced_noncolliding_scenery=self.displaced,
   new_route_visibility={'points_checked':view_points,'points_with_real_own_column_roof':cutaway_points,'blocked_points':0,
    'scope':'Source camera rays with real own-column supported ceiling flags; final native group/cutaway proof remains required.'},
   outdoor_elevation_ratio=ratio,outdoor_elevation_maximum=.25,new_required_jumps=0,new_jump_sections=0,
   new_quests=0,new_rewards=0,new_encounters=0,new_bosses=0,
   native_live_verified=False,native_water_material=246,native_bark_material=49,
   limits='Source geometry and native material/cutaway flags; actual native waterfall rendering, camera cutaway and controller feel remain unverified.')


def build_landscape_landmarks(world):
 previous=getattr(world,'landscape_landmarks',None)
 if previous is not None:return previous
 builder=_Landscape(world)
 preferences=[('Thornwake',242,230),('Thornwake',290,227),('Glasswind',509,147),('Glasswind',670,180),('Emberfall',431,788)]
 bounds=builder.find(49,45,preferences)
 if bounds is None:raise ValueError('No protected49x45flat footprint for the log/waterfall landscape')
 builder.log_waterfall(bounds)
 arch=builder.find(31,29,[('Glasswind',670,180),('Glasswind',509,147),('Emberfall',612,845),('Astravale',932,296)],120)
 if arch is not None:builder.rock_arch(arch)
 result=builder.report();world.landscape_landmarks=result
 return result
