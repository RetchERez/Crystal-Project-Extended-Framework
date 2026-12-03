"""Broad, looped regional expeditions. Geometry only; campaign owns existing loot/bosses."""
from __future__ import annotations
from collections import deque
import hashlib,json
from pathlib import Path

def room_perimeter_contains(shape,dx,dz,rx,rz,corex,corez):
 """Regional wall profiles may trim only the optional outer two cells."""
 if abs(dx)<=corex and abs(dz)<=corez:return True
 qx=abs(dx)>corex;qz=abs(dz)>corez
 if shape=='rectangular':return True
 if shape=='chamfered':return abs(dx)+abs(dz)<=rx+rz-2
 if shape=='cross_bays':return not(qx and qz)
 if shape=='root_bays':return(not qx or abs(dz)<=3 or abs(dz)>=corez-2)and(not qz or abs(dx)<=3 or abs(dx)>=corex-2)
 if shape=='long_bays':return not qz or abs(dx)<=corex-3
 if shape=='cloister_bays':return(not qx or abs(dz)<=corez-3)and(not qz or abs(dx)<=corex-3)
 if shape=='arched_bays':return abs(dx)/rx+abs(dz)/rz<=1.75
 if shape=='crypt_bays':return not(qx and abs(dz)>corez-2)and not(qz and abs(dx)>corex-2)
 if shape=='forge_bays':return(not qx or abs(dz)<=4)and(not qz or abs(dx)<=4)
 if shape=='hollow_bays':return dx*dx/(rx*rx)+dz*dz/(rz*rz)<=1.55
 if shape=='quay_bays':return not(qz and dz<0 and abs(dx)>corex-3)
 raise ValueError('Unknown regional room perimeter: '+shape)

def floor_inlay(pattern,dx,dz,room_id):
 """Flush native floor substitutions; never place collision in walking air."""
 x,z=abs(dx),abs(dz)
 if pattern=='branching_roots':return x<=1 or x==abs(dz)//2+2 and (dz+room_id)%3!=0
 if pattern=='paired_galleries':return z in(3,7)or x in(5,9)and z<=1
 if pattern=='cloister_rings':return max(x,z)in(5,8)and x>1 and z>1
 if pattern=='bell_arcs':return 24<dx*dx+2*dz*dz<36 or 72<dx*dx+2*dz*dz<88
 if pattern=='nested_diamonds':return x+z in(4,8,12)
 if pattern=='forge_cross':return x<=1 or z<=1 or x in(6,7)and z in(5,6)
 if pattern=='interlocking_roots':return 15<(dx-4)**2+dz*dz<27 or 15<(dx+4)**2+dz*dz<27
 if pattern=='quay_planks':return (dz+room_id)%4==0 and x>2 or x in(3,8)and z>=3
 raise ValueError('Unknown regional floor inlay: '+pattern)

def connected_floor(world,start,floor):
 from outdoor_exploration import outdoor_step_allowed
 allowed={tuple(p)for p in floor};start=tuple(start);seen={start};queue=deque([start])
 while queue:
  x,y,z=queue.popleft()
  for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
   for dy in (0,-1,1):
    q=x+dx,y+dy,z+dz
    if q in allowed and q not in seen and outdoor_step_allowed(world,(x,y,z),q):seen.add(q);queue.append(q)
 return seen


def plan_embedded_routes(design,rooms):
 """Choose orthogonal elbows without cutting unrelated rooms or joining nonedges."""
 from seamless_world import line
 choices=[]
 for a,b in design['edges']:
  ax,_,az=rooms[a]['center'];bx,_,bz=rooms[b]['center']
  options=[]
  for bend in ((bx,az),(ax,bz)):
   points=[(ax,az),bend,(bx,bz)]
   route=[]
   for p,q in zip(points,points[1:]):
    for x,z in line(p,q):
     if not route or route[-1]!=(x,z):route.append((x,z))
   if any(any(l-2<=x<=r+2 and t-2<=z<=d+2 for x,z in route)
          for i,room in enumerate(rooms) if i not in(a,b)
          for l,t,r,d in [room['bounds_xz']]):continue
   candidate=tuple(route)
   if candidate not in options:options.append(candidate)
  if not options:raise ValueError('No room-safe elbow: '+str((design['region'],a,b)))
  choices.append(((a,b),options))
 def compatible(edge,route,prior):
  for other,existing in prior:
   shared=set(edge)&set(other)
   allowed=[rooms[i]['bounds_xz'] for i in shared]
   occupied={(x+dx,z+dz) for x,z in existing for dx in range(-4,5) for dz in range(-4,5)}
   for x,z in route:
    if (x,z) in occupied and not any(l-3<=x<=r+3 and t-3<=z<=d+3 for l,t,r,d in allowed):
     return False
  return True
 def solve(index,prior):
  if index==len(choices):return prior
  edge,options=choices[index]
  for route in options:
   if compatible(edge,route,prior):
    result=solve(index+1,prior+[(edge,route)])
    if result is not None:return result
  return None
 result=solve(0,[])
 if result is None:raise ValueError('Embedded dungeon edges intersect: '+design['region'])
 return {tuple(edge):[(x,105,z) for x,z in route] for edge,route in result}


def build_dungeon_expeditions(world):
 previous=getattr(world,'dungeon_expeditions',None)
 if previous is not None:return previous
 from seamless_world import word,AIR_WORD,line,DUNGEON_FLOORS,DUNGEON_BIOMES,CENTERS
 from outdoor_exploration import outdoor_step_allowed,_NONCOLLIDING
 from world_secrets import source_view_clear
 from map_polish import REGION_LIGHTS
 canon=Path(__file__).resolve().parents[2]/'canon'
 spec=json.loads((canon/'DUNGEON_EXPEDITIONS.json').read_text(encoding='utf-8'))
 story_realms=list(json.loads((canon/'CAMPAIGN_V29.json').read_text(encoding='utf-8'))['realms'])
 recovery_areas=[r['bounds_xz']for filename,key in(('JUMP_SECTIONS.json','courses'),('NATURAL_HOPS.json','hops'))for r in json.loads((canon/filename).read_text(encoding='utf-8'))[key]]
 if len(spec['regions'])!=8 or spec['corridor_width']!=5 or spec['floor_y']!=104:raise ValueError('Unsupported expedition contract')
 original_blocks=dict(world.blocks);original_surface=dict(world.surface);original_ramps={p:world.voxel(*p)for p in world.ramps}
 original_poi={name:dict(value)for name,value in world.poi.items()};original_walk=set(world.underground_walk)
 old_anchor_words={tuple(p):(world.voxel(p[0],p[1]-1,p[2])&255,world.voxel(*p)&255,world.voxel(p[0],p[1]+1,p[2])&255)
  for row in original_poi.values()for key,p in row.items()if isinstance(p,(tuple,list))and len(p)==3 and all(isinstance(n,int)for n in p)}
 expeditions=[];flag_only=[];plans=[]
 for index,design in enumerate(spec['regions']):
  name=design['region'];ox,oz=design['origin_xz'];ux,uz=design['column_vector'];vx,vz=design['row_vector']
  centers=[tuple(p) for p in design.get('room_centers_xz',[(ox+(i%4)*ux+(i//4)*vx,oz+(i%4)*uz+(i//4)*vz)for i in range(12)])]
  if len(centers)!=12 or len(set(centers))!=12:raise ValueError('Expected twelve distinct room centers: '+name)
  rotate=ux==0;rooms=[]
  for i,entry in enumerate(design['rooms']):
   cx,cz=centers[i];rx=11+(i+index)%3;rz=9+(2*i+index)%3
   if rotate:rx,rz=rz,rx
   corex,corez=(9,11)if rotate else(11,9)
   rooms.append(dict(entry,center=(cx,105,cz),bounds_xz=(cx-rx,cz-rz,cx+rx,cz+rz),
    clear_bounds_xz=(cx-corex,cz-corez,cx+corex,cz+corez),clear_width=23,clear_depth=19,
    shape=design['shape_pattern'][i%len(design['shape_pattern'])],inlay_pattern=design['inlay_pattern'],rx=rx,rz=rz,core_x=corex,core_z=corez))
  bounds=(min(r['bounds_xz'][0]for r in rooms),min(r['bounds_xz'][1]for r in rooms),max(r['bounds_xz'][2]for r in rooms),max(r['bounds_xz'][3]for r in rooms))
  x0,z0,x1,z1=bounds
  if min(x0,z0)<2 or max(x1,z1)>world.size-3:raise ValueError('Expedition leaves finite world: '+name)
  overlap=[p for p in original_walk if p[1]<129 and x0<=p[0]<=x1 and z0<=p[2]<=z1]
  if overlap:raise ValueError('New expedition covers existing underground map projection: '+str((name,overlap[:3])))
  if any(104<=y<=110 and x0<=x<=x1 and z0<=z<=z1 for x,y,z in original_blocks):raise ValueError('New expedition hits existing deep authored voxel: '+name)
  design=dict(design,_embedded_routes=plan_embedded_routes(design,rooms))
  plans.append((index,name,design,rooms,centers,bounds))
 for i,left in enumerate(plans):
  a,b,c,d=left[-1]
  for right in plans[i+1:]:
   e,f,g,h=right[-1]
   if a-6<=g+6 and c+6>=e-6 and b-6<=h+6 and d+6>=f-6:raise ValueError('Padded dungeon footprints overlap: '+left[1]+'/'+right[1])
 for index,name,design,rooms,centers,room_bounds in plans:
  tile=DUNGEON_FLOORS[name];entry=tuple(original_poi[name]['outer_boss']);gx,_,gz=entry
  outward=-1 if index%2==0 else 1;direction=(outward,0)
  stair_start=(gx+36*outward,113,gz);stair_end=(gx+44*outward,105,gz)
  before_walk=set(world.underground_walk);paths={};room_floor=set()
  def path(points):
   result=[]
   for a,b in zip(points,points[1:]):
    if a[1]!=b[1]:raise ValueError('Use explicit native treads for height changes')
    for x,z in line((a[0],a[2]),(b[0],b[2])):
     p=x,a[1],z
     if not result or result[-1]!=p:result.append(p)
   return result
  def corridor(points,key):
   route=path(points)
   for a,b in zip(points,points[1:]):world._tunnel((a[0],a[2]),(b[0],b[2]),a[1]-1,width=2,tile=tile,ceiling=tile)
   paths[key]=route;return route
  for room in rooms:
   cx,_,cz=room['center'];rx,rz=room['rx'],room['rz'];corex,corez=room['core_x'],room['core_z']
   for dx in range(-rx,rx+1):
    for dz in range(-rz,rz+1):
     if not room_perimeter_contains(room['shape'],dx,dz,rx,rz,corex,corez):continue
     x,z=cx+dx,cz+dz
     # Material inlays distinguish uses without adding collision to a clearing.
     accent=floor_inlay(design['inlay_pattern'],dx,dz,room['id'])
     world.blocks[x,104,z]=word(design['inlay_material_id'] if accent else tile,indoor=True)
     for y in range(105,110):world.blocks[x,y,z]=AIR_WORD
     world.blocks[x,110,z]=word(tile,indoor=True)
     world.underground_walk.add((x,105,z));room_floor.add((x,105,z))
   room['native_lights']=[]
  for a,b in design['edges']:
   route=design['_embedded_routes'][a,b]
   turns=[route[0]]
   for j in range(1,len(route)-1):
    if (route[j][0]-route[j-1][0],route[j][2]-route[j-1][2])!=(route[j+1][0]-route[j][0],route[j+1][2]-route[j][2]):turns.append(route[j])
   turns.append(route[-1]);corridor(turns,f'room_{a}_{b}')
  upper=corridor([entry,stair_start],'upper_foyer_link')
  for side in (-1,0,1):world._site_stairs((stair_start[0],113,gz+side),direction,8)
  stair=[(stair_start[0]+outward*t,113-t,gz)for t in range(9)]
  paths['native_descent']=stair
  first=rooms[0]['center']
  if name in('Bellsunder','Sunchasm','Emberfall','Duskwater'):
   landing=(stair_end[0]+outward*4,105,stair_end[2])
   waypoints=[stair_end,landing,(landing[0],105,first[2]),first]
  else:waypoints=[stair_end,first]
  lower=corridor(waypoints,'lower_arrival_gallery')
  # A width-five landing carve overlaps the final two treads; restore the
  # native stair profile after both adjoining corridor ceilings are authored.
  for side in (-1,0,1):world._site_stairs((stair_start[0],113,gz+side),direction,8)
  # Choose supported wall fixtures after all passages exist; an arrival
  # gallery must never erase a lamp or inherit a new pier in its walking lane.
  lane={(x+dx,z+dz)for route in paths.values()for x,y,z in route for dx in range(-2,3)for dz in range(-2,3)}
  for room in rooms:
   cx,_,cz=room['center'];support=49 if name in('Thornwake','Gloamfen') else tile
   for sign in (-1,1):
    candidates=[(cx+sign*(room['core_x']+1),cz+sz*5)for sz in(-1,1)]
    available=[p for p in candidates if p not in lane]
    if not available:raise ValueError('No supported off-lane light position: '+str((name,room['id'])))
    px,pz=available[0]
    for y in range(104,110):world.blocks[px,y,pz]=word(support,indoor=True)
    world.blocks[px,108,pz]=word(REGION_LIGHTS[name],indoor=True)
    room['native_lights'].append(dict(point=(px,108,pz),tile_id=REGION_LIGHTS[name],native_light_source=True,
     support_point=(px,107,pz),support_tile_id=support,role='recessed supported wall-pier light'))
    world.underground_walk.discard((px,105,pz))
  # No tall unsupported void: every carved column retains its real ceiling,
  # and solid soil in native camera corridors receives matching cutaway flags.
  added=world.underground_walk-before_walk;added.update(upper);added.update(stair);added.update(lower)
  floor={p for p in added if world.is_walkable(p)}
  if any(any(x0<=x<=x1 and z0<=z<=z1 for x0,z0,x1,z1 in recovery_areas)for x,y,z in floor):
   raise ValueError('Deep expedition overlaps XZ-only surface jump recovery: '+name)
  columns={}
  for x,y,z in floor:
   for dz in range(14):
    for dx in (-1,0,1):
     if 0<=x+dx<world.size and 0<=z+dz<world.size:
      key=(x+dx,z+dz);columns[key]=max(columns.get(key,0),min(132,y+19))
  for (x,z),top in columns.items():
   for y in range(105,top):
    old=world.voxel(x,y,z)
    if old&255 not in _NONCOLLIDING and old&0x300!=0x300:
     new=old|0x300;world.blocks[x,y,z]=new
     if (x,y,z)in original_blocks:flag_only.append((x,y,z,old,new))
  boss=rooms[11]['center'];world.poi[name]['outer_boss']=boss
  cache_targets=[dict(existing_entity_id=110000+index*10+n,point=(rooms[r]['center'][0]+7,105,rooms[r]['center'][2]-5),room_id=r)
   for n,r in zip((4,5,6),spec['cache_room_indices'])]
  encounters=[dict(point=(rooms[r]['center'][0]+(-4 if r%2 else 4),105,rooms[r]['center'][2]+3),room_id=r,
   regional_troop_id=1900+story_realms.index(name)*10)
   for r in spec['encounter_room_indices']]
  probes={entry,boss,*[r['center']for r in rooms],*[tuple(c['point'])for c in cache_targets],*[tuple(e['point'])for e in encounters]}
  for route in paths.values():probes.update(route[::5]);probes.add(route[-1])
  for p in probes:
   if not source_view_clear(world,p):raise ValueError('Expedition default view is obstructed: '+str((name,p)))
  for key,route in paths.items():
   for a,b in zip(route,route[1:]):
    dx,dz=b[0]-a[0],b[2]-a[2]
    for side in range(-2,3):
     aa=a[0]-dz*side,a[1],a[2]+dx*side;bb=b[0]-dz*side,b[1],b[2]+dx*side
     if not outdoor_step_allowed(world,aa,bb)or not outdoor_step_allowed(world,bb,aa):raise ValueError('Expedition has a narrow or one-way step: '+str((name,key,aa,bb)))
  all_x=[p[0]for p in floor];all_z=[p[2]for p in floor]
  bounds=min(all_x),min(all_z),max(all_x),max(all_z)
  floor=sorted(floor)
  expedition=dict(region=name,floor_y=104,entry_point=entry,old_boss_point=entry,boss_point=boss,
   old_secondary_entrance=original_poi[name]['secondary_entrance'],rooms=rooms,edges=design['edges'],main_room_indices=design['main_room_indices'],
   network_identity=design['network_identity'],layout_version=design.get('layout_version',1),inlay_pattern=design['inlay_pattern'],inlay_material_id=design['inlay_material_id'],shape_pattern=design['shape_pattern'],
   room_bounds_xz=room_bounds,bounds_xz=bounds,paths=paths,minimum_passage_width=5,descent_tiles=8,
   encounters=encounters,cache_targets=cache_targets,walkable_floor=floor,visibility_probes=sorted(probes),biome_id=DUNGEON_BIOMES[name],
   height_override=dict(region=name,biome_id=DUNGEON_BIOMES[name],bounds_xz=bounds,min_foot_y=103,max_foot_y=115.75),
   carve_column_spans=[(x,z,y-1,y+5)for x,y,z in floor],
   camera_policy='Actual supported indoor ceilings/soil; original material IDs and surface heights retained.',
   content_policy='Eight ordinary regional encounter placements; three existing finite chests; existing regional main boss moves, no new boss/quest/gate.',
   native_live_verified=False)
  seen=connected_floor(world,entry,floor)
  if len(seen)!=len(floor):raise ValueError('Expedition has stranded room floor: '+str((name,len(floor)-len(seen))))
  expeditions.append(expedition)
 changed_geometry=[(p,v,world.blocks.get(p))for p,v in original_blocks.items()if world.blocks.get(p)!=v and (world.blocks.get(p,0)&~0x300)!=(v&~0x300)]
 preservation=dict(existing_authored_geometry_changed=len(changed_geometry),existing_surface_profile_changed=sum(world.surface[p]!=v for p,v in original_surface.items()),
  existing_ramps_changed=sum((world.voxel(*p)&~0x300)!=(v&~0x300) for p,v in original_ramps.items()),
  existing_actor_anchor_geometry_changed=sum(tuple(world.voxel(p[0],p[1]+dy,p[2])&255 for dy in(-1,0,1))!=v for p,v in old_anchor_words.items()),
  existing_secondary_anchor_changed=sum(any(world.poi[n][k]!=v for k,v in row.items()if k!='outer_boss')for n,row in original_poi.items()))
 if any(preservation.values()):raise ValueError('Expedition changed protected content: '+str((preservation,changed_geometry[:3])))
 report=dict(author='By RetchERezzed',expeditions=expeditions,preservation=preservation,
  existing_explicit_indoor_flag_only_changes=flag_only,carve_receipt=dict(original_explicit_material_changes=0,new_carved_floor_cells=sum(len(s['walkable_floor'])for s in expeditions),
   floor_and_ceiling_span_schema='Each x,z,floorY,ceilingY entry describes a supported carved column; stairs also use actual native112 tread voxels.',
   original_surface_sha256=hashlib.sha256(repr(sorted(original_surface.items())).encode()).hexdigest()),
  native_light_fixtures=192,new_ordinary_encounter_points=64,new_bosses=0,new_rewards=0,new_main_jumps=0,new_puzzles=0,
  source_geometry_verified=True,native_live_verified=False,
  integration='Run after existing world geometry, before final campaign placement. Apply explicit103..115.75 region biome/section overrides and chart new room floor; relocate boss and exact existing cache IDs, append64 ordinary sparks. No playtime certification.')
 world.dungeon_expeditions=report;return report
