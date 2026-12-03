"""Four annotated optional natural hops. By RetchERezzed.

The route budget is7of35authored routes, not20percentofworld area or playtime.
Main progression and discovery access remain walking routes. Canon is static;
source drift fails validation instead of silently moving a gap.
"""
from __future__ import annotations
import json
from pathlib import Path

CANON=Path(__file__).resolve().parents[2]/'canon'/'NATURAL_HOPS.json'


def columns(rect):
 a,b,c,d=rect
 return {(x,z) for x in range(a,c+1) for z in range(b,d+1)}


def declared_jump_edge(world,region,route_kind,end_index):
 """Only the3edges crossing an exact annotated2tile gap may be nonwalking."""
 for span in getattr(world,'natural_hops',{}).get('route_annotations',{}).get(region+':'+route_kind,[]):
  if span['takeoff_index']<end_index<=span['landing_index']:return span
 return None


def _view_clear(world,p):
 from outdoor_exploration import _NONCOLLIDING,_VIEW_RAY
 x,y,z=p
 return any(all(world.voxel(x+side,y+dy,z+dz)&255 in _NONCOLLIDING for dy,dz in _VIEW_RAY) for side in (0,1))


def _protected(world):
 from outdoor_exploration import _points
 if not hasattr(world,'base_routes'):raise ValueError('Capture base_routes before outdoor authoring; never infer main roads by subtraction')
 protected=set()
 def reserve(x,z,r):protected.update((x+dx,z+dz) for dx in range(-r,r+1) for dz in range(-r,r+1))
 for x,z in world.base_routes:reserve(x,z,2)
 for key in ('poi','quest_points','site_points','harbors','castle','fall_cave','gaia_design'):
  for x,y,z in _points(getattr(world,key,{})):reserve(x,z,7)
 for place in world.outdoor_exploration['discoveries']:
  for key in ('point','reward_point'):x,y,z=place[key];reserve(x,z,10)
 for feature in [*world.jump_sections['courses'],*world.landscape_landmarks['features'],*world.world_secrets['secrets']]:
  a,b,c,d=feature['bounds_xz'];protected.update((x,z) for x in range(a-5,c+6) for z in range(b-5,d+6))
 return protected


def _validate(world,spec):
 if spec['version']!=1 or len(spec['hops'])!=4 or spec['void_voxel_id']!=249:raise ValueError('Exactly4natural single-hop areas and native void249 are required')
 if len({h['id'] for h in spec['hops']})!=4 or len({h['region'] for h in spec['hops']})!=4:raise ValueError('One natural hop per selected loop, with unique IDs')
 protected=_protected(world);all_pits=set();prepared=[]
 base_anchors=set(world.building_footprint)
 for hop in spec['hops']:
  if (hop['floor_y'],hop['plane_y'],hop['recovery_y'])!=(132,130,130) or hop['route_kind']!='loop':raise ValueError('Unsupported natural-hop geometry contract')
  path=world.outdoor_exploration['regions'][hop['region']]['loop'];i,j=hop['loop_gap_indices']
  if j!=i+1 or list(path[i-1])!=hop['takeoff'] or list(path[j+1])!=hop['landing']:raise ValueError('Natural hop no longer matches its authored loop indices: '+hop['name'])
  dx,dz=hop['direction'];x,y,z=path[i]
  if abs(dx)+abs(dz)!=1 or y!=133 or any(tuple(path[i+t])!=(x+dx*t,133,z+dz*t) for t in range(-7,9)):raise ValueError('Natural hop needs a long straight, flat approach: '+hop['name'])
  expected={(x+dx*t-dz*s,z+dz*t+dx*s) for t in (0,1) for s in range(-4,5)}
  pit=columns(hop['gap_rect']);bounds=columns(hop['bounds_xz'])
  if pit!=expected or len(pit)!=18 or not pit<=bounds or pit&all_pits:raise ValueError('Natural gap must be exactly2long by9wide')
  if bounds&protected or bounds&base_anchors:raise ValueError('Natural hop intersects protected progression, actors or landmarks: '+hop['name'])
  banks=hop['platform_rectangles']
  if len(banks)!=2:raise ValueError('Two broad banks are required')
  for a,b,c,d in banks:
   if c-a+1<7 or d-b+1<7:raise ValueError('Natural hop bank needs at least7x7tiles')
   if columns((a,b,c,d))&pit:raise ValueError('Bank overlaps its ravine')
  for a,b in bounds:
   height,tile=world.surface[a,b]
   if height!=132 or tile in (246,249) or any(world.voxel(a,h,b)&255 for h in (133,134,135)):raise ValueError('Natural hop requires existing dry level ground and3high headroom: '+str((a,b)))
   if not _view_clear(world,(a,133,b)):raise ValueError('Natural hop bank/approach is hidden from the default camera')
  for p,value in world.blocks.items():
   if (p[0],p[2]) in pit and 96<=p[1]<=132 and value&255:raise ValueError('Natural hop would carve an existing authored solid: '+str(p))
  if any((a,c) in pit for a,b,c in world.ramps):raise ValueError('Natural hop would change an existing native ramp')
  # No shortcut, other loop, or distant leg of this loop can be cut silently.
  for region,row in world.outdoor_exploration['regions'].items():
   for kind in ('loop','shortcut'):
    for index,(a,b,c) in enumerate(row[kind]):
     if region==hop['region'] and kind=='loop' and index in (i,j):continue
     if (a,c) in pit:raise ValueError('Natural hop intersects an undeclared route: '+str((region,kind,index)))
  all_pits.update(pit);prepared.append((hop,pit))
 return prepared,all_pits


def build_natural_hops(world):
 previous=getattr(world,'natural_hops',None)
 if previous is not None:return previous
 from seamless_world import word,AIR_WORD
 spec=json.loads(CANON.read_text(encoding='utf8'));prepared,all_pits=_validate(world,spec)
 original_blocks=dict(world.blocks);original_ramps={p:world.voxel(*p) for p in world.ramps}
 original_surface=dict(world.surface);original_trees=json.dumps(world.trees,sort_keys=True)
 reward_words={tuple(d[k]):tuple(world.voxel(d[k][0],d[k][1]+dy,d[k][2]) for dy in (-1,0,1)) for d in world.outdoor_exploration['discoveries'] for k in ('point','reward_point')}
 annotations={};hops=[]
 for original,pit in prepared:
  hop=dict(original);i,j=hop['loop_gap_indices'];row=world.outdoor_exploration['regions'][hop['region']]
  for x,z in pit:
   for y in range(96,133):world.blocks[x,y,z]=word(249) if y==130 else AIR_WORD
   world.surface[x,z]=(130,249)
  span=dict(hop_id=hop['id'],route_kind='loop',takeoff_index=i-1,landing_index=j+1,
            gap_indices=[i,j],takeoff=hop['takeoff'],landing=hop['landing'],gap_rect=hop['gap_rect'])
  annotations[hop['region']+':loop']=[span]
  row.update(requires_jump=True,walkable_without_jumps=False,jump_spans=[span],
             source_stage_width_audit=dict(row['width_audit']),
             traversal=[dict(kind='walk',from_index=0,to_index=i-1),
                        dict(kind='jump',hop_id=hop['id'],from_index=i-1,to_index=j+1,gap_indices=[i,j]),
                        dict(kind='walk',from_index=j+1,to_index=len(row['loop'])-1)])
  row['width_audit']={**row['width_audit'],'scope':'Original source-stage walking proof; final route contains the exact declared natural hop. All other edges retain walking clearance.','intentional_jump_edges':3,'walking_only':False}
  hop.update(pit_columns=sorted(pit),gap_width_tiles=2,minimum_bank_dimensions=[7,7],
             source_view_clear=True,banks_reuse_existing_ground=True,annotation=span)
  hops.append(hop)
 preservation=dict(existing_authored_solids_changed=sum(world.blocks.get(p)!=v for p,v in original_blocks.items() if v&255),
  existing_ramps_changed=sum(p not in world.ramps or world.voxel(*p)!=v for p,v in original_ramps.items()),
  main_road_surfaces_changed=sum(world.surface[p]!=original_surface[p] for p in world.base_routes),
  surfaces_changed_outside_exact_gaps=sum(world.surface[p]!=v for p,v in original_surface.items() if p not in all_pits),
  discovery_anchor_words_changed=sum(tuple(world.voxel(p[0],p[1]+dy,p[2]) for dy in (-1,0,1))!=v for p,v in reward_words.items()),
  trees_changed=int(json.dumps(world.trees,sort_keys=True)!=original_trees))
 if any(preservation.values()):raise ValueError('Natural hops changed protected world content: '+str(preservation))
 land=[h for p,(h,t) in world.surface.items() if t!=246 and p not in world.building_footprint]
 relief=sum(h!=132 for h in land)/len(land)
 if relief>.25:raise ValueError('Natural hops exceed25percent outdoor elevation')
 result=dict(author=spec['author'],version=1,hops=hops,route_annotations=annotations,
             affected_route_ids=sorted(annotations),route_budget=spec['route_budget'],void_voxel_id=249,
             pit_columns=len(all_pits),preservation=preservation,outdoor_elevation_ratio=relief,
             new_optional_loop_hops=4,new_formal_jump_courses=0,main_progression_jumps_required=0,
             new_bosses=0,new_quests=0,new_rewards=0,new_encounters=0,native_live_verified=False,
             recovery=dict(plane_y=130,recovery_y=130,damage_percent=8,policy='Native backend records the actual takeoff bank; a miss restores that bank once with a nonlethal8percent penalty.'),
             limits='20percent is7of35authored routes, not tile area, jump-input frequency or playtime. Static geometry/annotations require final native motion/recovery/camera validation.')
 world.natural_hops=result
 world.outdoor_exploration['traversal_revision']='Four optional loops contain one explicitly annotated natural hop each; all return shortcuts and main progression remain walking routes.'
 return result
